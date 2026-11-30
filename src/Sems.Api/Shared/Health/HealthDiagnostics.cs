using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Sems.Api.Shared.Health;

/// <summary>
/// Respuesta de /health/ready con la causa, no solo el veredicto.
/// </summary>
/// <remarks>
/// <para>El escritor por defecto de ASP.NET solo escribe "Healthy" o
/// "Unhealthy". Con produccion respondiendo 500 a todo, eso deja la causa en los
/// logs del proveedor, que no todo el equipo puede leer.</para>
///
/// <para>Se publica lo justo para distinguir las averias: la descripcion de la
/// comprobacion, que es texto nuestro; el tipo de la excepcion; y el codigo
/// SQLSTATE de PostgreSQL cuando lo hay. Ese codigo separa los casos que importan
/// (42P01, tabla inexistente: falta el esquema; 28P01, credenciales; 26000 o
/// 42P05, sentencias preparadas que el pooler no admite). El mensaje de la
/// excepcion no se publica: puede llevar el host o el usuario de la base, y este
/// endpoint es anonimo.</para>
/// </remarks>
public static class HealthDiagnostics
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        var cuerpo = new
        {
            Status = report.Status.ToString(),
            Checks = report.Entries.Select(e => new
            {
                Name = e.Key,
                Status = e.Value.Status.ToString(),
                e.Value.Description,
                Error = e.Value.Exception is null ? null : Describir(e.Value.Exception)
            })
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(cuerpo, Json));
    }

    /// <summary>Tipo de la excepcion mas interna y, si es de PostgreSQL, su SQLSTATE.</summary>
    public static string Describir(Exception error)
    {
        var interna = error;
        while (interna.InnerException is not null)
        {
            interna = interna.InnerException;
        }
        var estado = (interna as PostgresException)?.SqlState
                     ?? (error as PostgresException)?.SqlState;
        return estado is null
            ? interna.GetType().Name
            : $"{interna.GetType().Name} (SQLSTATE {estado})";
    }
}
