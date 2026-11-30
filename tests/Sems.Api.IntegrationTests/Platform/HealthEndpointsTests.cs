using System.Net.Http.Json;
using System.Net;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Platform;

/// <summary>
/// Comprobaciones de salud y documentacion de la API, con la base disponible.
/// </summary>
public class HealthEndpointsTests : IClassFixture<SemsApiFactory>
{
    private readonly HttpClient _client;

    public HealthEndpointsTests(SemsApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Health_WithoutToken_Returns200()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_DatabaseAvailable_Returns200()
    {
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/auth/login")]
    [InlineData("/api/v1/organizations")]
    [InlineData("/api/v1/device-management/devices")]
    [InlineData("/api/v1/energy/bill-estimate")]
    [InlineData("/api/v1/analytics/bill-predictions/forecast")]
    [InlineData("/api/v1/demand-rules")]
    [InlineData("/api/v1/subscription-plans")]
    [InlineData("/api/v1/webhooks/stripe")]
    public async Task SwaggerJson_Anonymous_Returns200DocumentingTheEndpointsOfEveryModule(string path)
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");

        var document = await response.ExpectAsync(HttpStatusCode.OK);
        Assert.True(document.GetProperty("paths").TryGetProperty(path, out _), $"{path} no esta documentado");
    }
}

/// <summary>
/// Comprobaciones de salud con la base de datos inaccesible.
/// </summary>
public class HealthEndpointsWithoutDatabaseTests : IClassFixture<UnavailableDatabaseSemsApiFactory>
{
    private readonly HttpClient _client;

    public HealthEndpointsWithoutDatabaseTests(UnavailableDatabaseSemsApiFactory factory) =>
        _client = factory.CreateClient();

    [Fact]
    public async Task Health_DatabaseUnavailable_StillReturns200()
    {
        // /health responde a "el proceso esta vivo": no debe provocar reinicios
        // en cadena por un corte de la base de datos.
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_DatabaseUnavailable_Returns503()
    {
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}

/// <summary>
/// Comprobaciones de salud con la base de datos accesible y sin esquema.
/// </summary>
/// <remarks>
/// Abrir una conexion no es poder atender una peticion. Antes esta era la
/// unica cosa que se comprobaba, y por eso produccion pudo pasar horas
/// respondiendo 200 en <c>/health/ready</c> mientras el registro, el inicio de
/// sesion y todo lo demas devolvian 500.
/// </remarks>
public class HealthEndpointsWithoutSchemaTests : IClassFixture<UnpreparedSchemaSemsApiFactory>
{
    private readonly HttpClient _client;

    public HealthEndpointsWithoutSchemaTests(UnpreparedSchemaSemsApiFactory factory) =>
        _client = factory.CreateClient();

    [Fact]
    public async Task HealthReady_SchemaMissing_Returns503()
    {
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Health_SchemaMissing_StillReturns200()
    {
        // Sigue siendo un problema de la base y no del proceso: reiniciar el
        // contenedor no crearia el esquema.
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_SchemaMissing_SaysWhichCheckFailedAndWhy()
    {
        var response = await _client.GetAsync("/health/ready");

        // Sin esto la respuesta era la palabra "Unhealthy" y la causa quedaba en
        // los logs del proveedor, que no todo el equipo puede leer.
        var cuerpo = await response.Content.ReadAsStringAsync();
        using var json = System.Text.Json.JsonDocument.Parse(cuerpo);
        var check = json.RootElement.GetProperty("checks").EnumerateArray().Single();
        Assert.Equal("database", check.GetProperty("name").GetString());
        Assert.Equal("Unhealthy", check.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(check.GetProperty("error").GetString()));

        // El mensaje de la excepcion no sale: el endpoint es anonimo y ese texto
        // puede llevar el host o el usuario de la base.
        Assert.DoesNotContain("no such table", cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("does not exist", cuerpo, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheEndpointsThatNeedTheSchema_FailWhileReadinessSaysSo()
    {
        // La prueba que ata las dos mitades: mientras un endpoint real falla,
        // /health/ready tiene que estar diciendolo. Que una cosa pase y la otra
        // no es precisamente el fallo que se esta cubriendo.
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login",
            new { emailAddress = "quien.sea@energix.test", password = "Cualquiera123!" });
        Assert.True(login.StatusCode >= HttpStatusCode.InternalServerError,
            $"el login respondio {(int)login.StatusCode} con la base sin esquema");

        var ready = await _client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }
}
