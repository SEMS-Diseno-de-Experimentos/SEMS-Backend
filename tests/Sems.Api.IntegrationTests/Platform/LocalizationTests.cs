using System.Net;
using System.Net.Http.Headers;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Platform;

/// <summary>
/// La API responde en ingles por defecto y en espanol si el cliente lo pide.
/// </summary>
public class LocalizationTests : IClassFixture<SemsApiFactory>
{
    private readonly SemsApiFactory _factory;

    public LocalizationTests(SemsApiFactory factory) => _factory = factory;

    private HttpClient Cliente(string? idioma)
    {
        var client = _factory.CreateClient();
        if (idioma is not null)
        {
            client.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue(idioma));
        }
        return client;
    }

    private static Task<HttpResponseMessage> LoginFallido(HttpClient client) =>
        client.PostJsonAsync("/api/v1/auth/login",
            new { emailAddress = $"nadie-{Guid.NewGuid():N}@energix.test", password = "Clave-Mala-1" });

    [Fact]
    public async Task WithoutAcceptLanguage_AnswersInEnglish()
    {
        var response = await LoginFallido(Cliente(null));

        var body = await response.ExpectAsync(HttpStatusCode.Unauthorized);
        Assert.Equal("Invalid credentials", body.Text("message"));
        Assert.Contains("en-US", response.Content.Headers.ContentLanguage);
    }

    [Theory]
    [InlineData("es-419")]
    [InlineData("es-PE")]
    [InlineData("es")]
    public async Task InSpanish_TheMessageIsTranslatedButTheCodeIsNot(string idioma)
    {
        var body = await (await LoginFallido(Cliente(idioma))).ExpectAsync(HttpStatusCode.Unauthorized);

        Assert.Equal("Credenciales inválidas", body.Text("message"));
        Assert.Equal("UNAUTHORIZED", body.Text("code"));
    }

    [Fact]
    public async Task InSpanish_FormValidationErrorsAreTranslated()
    {
        var response = await Cliente("es-419").PostJsonAsync("/api/v1/auth/login", new { });

        var body = await response.ExpectAsync(HttpStatusCode.BadRequest);
        var errores = body.GetProperty("errors").EnumerateObject().SelectMany(e => e.Value.EnumerateArray())
            .Select(e => e.GetString()).ToList();
        Assert.Contains("es obligatorio", errores);
        Assert.Equal("Hay uno o más errores de validación.", body.Text("title"));
    }

    [Fact]
    public async Task UnsupportedLanguage_FallsBackToEnglish()
    {
        var body = await (await LoginFallido(Cliente("fr-FR"))).ExpectAsync(HttpStatusCode.Unauthorized);

        Assert.Equal("Invalid credentials", body.Text("message"));
    }
}
