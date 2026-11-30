using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;
using Sems.Api.Modules.Subscriptions.Infrastructure;
using Sems.Api.Shared.Events;
using Sems.Api.Shared.Persistence;

namespace Sems.Api.TestSupport;

/// <summary>
/// Bases de datos PostgreSQL de un solo uso para las pruebas.
/// </summary>
/// <remarks>
/// <para>La suite corre normalmente sobre SQLite en memoria, que es rapido y no
/// necesita nada instalado. Pero produccion es PostgreSQL, y hay diferencias que
/// SQLite no reproduce: la mas caras de descubrir tarde es que
/// <c>timestamptz</c> rechaza un <c>DateTime</c> cuyo Kind no sea Utc, cosa que
/// SQLite acepta sin quejarse. Una lectura con hora desplazada pasaba la suite
/// entera y devolvia 500 en produccion.</para>
///
/// <para>Con <c>SEMS_TEST_DATABASE_URL</c> apuntando a un PostgreSQL, la misma
/// suite se ejecuta contra el. Las migraciones se aplican una sola vez a una
/// base plantilla y cada fabrica copia esa plantilla, que es casi instantaneo:
/// migrar 34 tablas una vez por clase de prueba multiplicaria el tiempo por
/// veinticinco. De paso, correr las migraciones de verdad comprueba que estan
/// bien escritas, cosa que con SQLite no se mira nunca.</para>
/// </remarks>
public static class PostgresTestDatabase
{
    private const string Variable = "SEMS_TEST_DATABASE_URL";

    private static readonly object Candado = new();
    private static string? _plantilla;
    private static int _siguiente;

    /// <summary>La cadena de administracion, o nulo si la suite corre en SQLite.</summary>
    public static string? AdminConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { } v && !string.IsNullOrWhiteSpace(v)
            ? v
            : null;

    public static bool EnUso => AdminConnectionString is not null;

    /// <summary>
    /// Crea una base nueva y devuelve su cadena: copia de la plantilla migrada,
    /// o vacia cuando la prueba necesita una base sin esquema.
    /// </summary>
    /// <remarks>
    /// La base vacia existe para las pruebas de salud que reproducen una base
    /// accesible sin tablas. Antes toda fabrica copiaba la plantilla, de modo que
    /// en PostgreSQL esas pruebas nunca veian el esquema ausente y fallaban.
    /// </remarks>
    public static string CrearBase(bool conEsquema = true)
    {
        var admin = AdminConnectionString
                    ?? throw new InvalidOperationException($"{Variable} no esta definida");

        lock (Candado)
        {
            var nombre = $"sems_test_{Interlocked.Increment(ref _siguiente)}_{Guid.NewGuid():N}"[..40];
            if (!conEsquema)
            {
                Ejecutar(admin, $"CREATE DATABASE \"{nombre}\"");
                return CadenaPara(admin, nombre);
            }
            _plantilla ??= PrepararPlantilla(admin);
            Ejecutar(admin, $"CREATE DATABASE \"{nombre}\" TEMPLATE \"{_plantilla}\"");
            return CadenaPara(admin, nombre);
        }
    }

    /// <summary>Tira la base de una fabrica que ya termino.</summary>
    public static void TirarBase(string connectionString)
    {
        var admin = AdminConnectionString;
        if (admin is null)
        {
            return;
        }
        var nombre = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (string.IsNullOrWhiteSpace(nombre))
        {
            return;
        }
        try
        {
            NpgsqlConnection.ClearAllPools();
            Ejecutar(admin, $"DROP DATABASE IF EXISTS \"{nombre}\" WITH (FORCE)");
        }
        catch (Exception)
        {
            // Una base de prueba que sobrevive no rompe nada: el contenedor de
            // CI se tira al acabar. Fallar aqui si taparia el resultado real.
        }
    }

    /// <summary>
    /// Migra una base plantilla una sola vez y le carga los planes.
    /// </summary>
    /// <remarks>
    /// Los planes entran aqui para que cada copia ya los traiga: son los mismos
    /// que siembra produccion y ninguna prueba los modifica.
    /// </remarks>
    private static string PrepararPlantilla(string admin)
    {
        var nombre = $"sems_tpl_{Guid.NewGuid():N}"[..32];

        // La plantilla sobrevive a todas las fabricas del proceso, asi que se
        // tira al final. En CI el contenedor se destruye y da igual, pero en la
        // maquina de quien desarrolla se irian acumulando una por ejecucion.
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                NpgsqlConnection.ClearAllPools();
                Ejecutar(admin, $"DROP DATABASE IF EXISTS \"{nombre}\" WITH (FORCE)");
            }
            catch (Exception)
            {
                // Nada que hacer: el proceso ya se esta cerrando.
            }
        };

        Ejecutar(admin, $"DROP DATABASE IF EXISTS \"{nombre}\" WITH (FORCE)");
        Ejecutar(admin, $"CREATE DATABASE \"{nombre}\"");

        var cadena = CadenaPara(admin, nombre);
        var servicios = new ServiceCollection();
        servicios.AddLogging();
        // El sembrador lee configuracion; aqui no hay ninguna que leer, pero
        // sin el servicio registrado no se puede construir.
        servicios.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        servicios.AddSingleton<IDomainEventBus, DomainEventBus>();
        servicios.AddDbContext<SemsDbContext>(o => o.UseNpgsql(cadena));
        servicios.AddScoped<IPlanRepository, PlanRepository>();
        servicios.AddScoped<PlanSeeder>();

        using var proveedor = servicios.BuildServiceProvider();
        using var ambito = proveedor.CreateScope();
        ambito.ServiceProvider.GetRequiredService<SemsDbContext>().Database.Migrate();
        ambito.ServiceProvider.GetRequiredService<PlanSeeder>().SeedAsync()
            .GetAwaiter().GetResult();

        // Sin cerrar las conexiones, PostgreSQL se niega a usar la base como
        // plantilla: exige que nadie mas este conectado a ella.
        NpgsqlConnection.ClearAllPools();
        return nombre;
    }

    private static string CadenaPara(string admin, string baseDeDatos) =>
        new NpgsqlConnectionStringBuilder(admin) { Database = baseDeDatos }.ConnectionString;

    private static void Ejecutar(string cadena, string sql)
    {
        using var conexion = new NpgsqlConnection(cadena);
        conexion.Open();
        using var orden = conexion.CreateCommand();
        orden.CommandText = sql;
        orden.ExecuteNonQuery();
    }
}
