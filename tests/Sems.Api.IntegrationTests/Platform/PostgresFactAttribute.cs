using Sems.Api.TestSupport;
using Xunit;

namespace Sems.Api.IntegrationTests.Platform;

/// <summary>
/// Prueba que solo tiene sentido contra PostgreSQL.
/// </summary>
/// <remarks>
/// Las migraciones solo se ejecutan contra PostgreSQL (con SQLite el esquema
/// sale de EnsureCreated), asi que una prueba sobre lo que hace una migracion
/// con datos reales no puede correr en el trabajo de SQLite. Ahi queda como
/// omitida, a la vista, y la ejecuta el trabajo de PostgreSQL del CI.
/// </remarks>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (!PostgresTestDatabase.EnUso)
        {
            Skip = "Requiere SEMS_TEST_DATABASE_URL (se ejecuta en el trabajo de PostgreSQL del CI)";
        }
    }
}
