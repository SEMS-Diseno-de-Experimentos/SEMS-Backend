using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sems.Api.Shared.Events;
using Sems.Api.Shared.Persistence;
using Sems.Api.TestSupport;
using Xunit;

namespace Sems.Api.IntegrationTests.Platform;

/// <summary>
/// Migraciones aplicadas sobre datos como los que ya tiene produccion.
/// </summary>
public class MigrationTests
{
    private const string AntesDeLasClavesForaneas = "20261004045108_AddUserGoals";

    [PostgresFact]
    public async Task ForeignKeys_NotificationLogOfAnEnergyAlert_DoNotBlockTheMigration()
    {
        // Produccion quedo en AddUserGoals con 42 registros de correo que apuntan
        // a alertas de consumo de energia, que no estan en al_alerts. La
        // migracion de claves foraneas fallaba con 23503 en cada arranque.
        var cadena = PostgresTestDatabase.CrearBase(conEsquema: false);
        try
        {
            await using var proveedor = Proveedor(cadena);
            await using (var ambito = proveedor.CreateAsyncScope())
            {
                var db = ambito.ServiceProvider.GetRequiredService<SemsDbContext>();
                await db.GetService<IMigrator>().MigrateAsync(AntesDeLasClavesForaneas);
            }

            var huerfano = Guid.NewGuid();
            await EjecutarAsync(cadena, $"""
                INSERT INTO "al_notification_logs" ("NotificationId", "AlertId", "Channel", "Recipient", "Status", "CreatedAt")
                VALUES ('{Guid.NewGuid()}', '{huerfano}', 'email', 'gerente@ejemplo.com', 'SENT', now());
                """);

            await using (var ambito = proveedor.CreateAsyncScope())
            {
                var db = ambito.ServiceProvider.GetRequiredService<SemsDbContext>();
                await db.Database.MigrateAsync();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            }

            // El registro sigue ahi, solo sin la alerta que no existe.
            Assert.Equal(1L, await EscalarAsync(cadena,
                """SELECT count(*) FROM "al_notification_logs" WHERE "Recipient" = 'gerente@ejemplo.com' AND "AlertId" IS NULL"""));
        }
        finally
        {
            PostgresTestDatabase.TirarBase(cadena);
        }
    }

    private static ServiceProvider Proveedor(string cadena)
    {
        var servicios = new ServiceCollection();
        servicios.AddLogging();
        servicios.AddSingleton<IDomainEventBus, DomainEventBus>();
        servicios.AddDbContext<SemsDbContext>(o => o.UseNpgsql(cadena));
        return servicios.BuildServiceProvider();
    }

    private static async Task EjecutarAsync(string cadena, string sql)
    {
        await using var conexion = new NpgsqlConnection(cadena);
        await conexion.OpenAsync();
        await using var orden = new NpgsqlCommand(sql, conexion);
        await orden.ExecuteNonQueryAsync();
    }

    private static async Task<long> EscalarAsync(string cadena, string sql)
    {
        await using var conexion = new NpgsqlConnection(cadena);
        await conexion.OpenAsync();
        await using var orden = new NpgsqlCommand(sql, conexion);
        return (long)(await orden.ExecuteScalarAsync())!;
    }
}
