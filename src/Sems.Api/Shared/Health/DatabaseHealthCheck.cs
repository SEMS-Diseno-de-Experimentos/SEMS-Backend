using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Sems.Api.Shared.Persistence;

namespace Sems.Api.Shared.Health;

/// <summary>
/// Comprueba que la base de datos puede atender peticiones.
/// </summary>
/// <remarks>
/// <para>Va etiquetada como "ready" y se expone solo en /health/ready, no en
/// /health. La separacion importa: el proveedor de hosting usa /health para
/// decidir si el proceso sigue vivo, y reinicia el contenedor cuando falla. Si
/// ahi se mirara la base de datos, un corte de Supabase provocaria reinicios en
/// cadena que no arreglan nada, porque el problema no esta en este proceso.</para>
///
/// <para>Antes esta comprobacion solo abria una conexion. Abrir una conexion no
/// es poder atender una peticion: con el esquema sin migrar, o con un pooler
/// que acepta la conexion y rechaza las consultas, la conexion se abre, esto
/// respondia "Healthy" y a la vez cada endpoint devolvia 500. Por eso ahora
/// ejecuta una consulta contra una tabla del modelo: si el esquema no esta, o
/// si el motor no acepta consultas, se dice.</para>
/// </remarks>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly SemsDbContext _db;
    private readonly SchemaState _schema;

    public DatabaseHealthCheck(SemsDbContext db, SchemaState schema)
    {
        _db = db;
        _schema = schema;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        // Lo que fallo al arrancar se dice primero: es la causa, y el resto de
        // esta comprobacion solo vera el sintoma.
        if (_schema.PreparationError is { } error)
        {
            return HealthCheckResult.Unhealthy(
                $"El esquema no se pudo preparar al arrancar. {error}");
        }

        try
        {
            if (!await _db.Database.CanConnectAsync(cancellationToken))
            {
                return HealthCheckResult.Unhealthy("La base de datos no acepta conexiones");
            }

            // Una consulta de verdad contra una tabla de verdad. El nombre sale
            // del propio modelo de EF, no de una constante: asi sigue siendo
            // correcto cuando el modelo cambie, y esta comprobacion no tiene que
            // conocer ningun modulo. La consulta no devuelve filas a proposito:
            // lo que se mide es que el motor la acepte.
            var tabla = _db.Model.GetEntityTypes()
                .Select(tipo => tipo.GetTableName())
                .FirstOrDefault(nombre => !string.IsNullOrWhiteSpace(nombre));
            if (tabla is null)
            {
                return HealthCheckResult.Unhealthy("El modelo no declara ninguna tabla");
            }

            await _db.Database.ExecuteSqlRawAsync(
                $"SELECT 1 FROM \"{tabla}\" WHERE 1 = 0", cancellationToken);

            return HealthCheckResult.Healthy("La base de datos responde y acepta consultas");
        }
        catch (Exception ex)
        {
            // Incluye el caso en que no existe ni el historial de migraciones,
            // que es lo que ocurre con una base de datos vacia.
            return HealthCheckResult.Unhealthy("La base de datos no puede atender consultas", ex);
        }
    }
}
