using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Services;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Alerts;

/// <summary>
/// Experimento de alertas de demanda de punta a punta: inscripcion con
/// consentimiento, episodios a partir de lecturas reales, apertura del aviso y
/// resultados para quien analiza.
/// </summary>
public class DemandExperimentEndpointsTests : IClassFixture<SemsApiFactory>
{
    private const string Base = "/api/v1/experiments/demand-alerts";
    private const string AlertSubject = "Consumption alert at your site";

    private readonly SemsApiFactory _factory;

    public DemandExperimentEndpointsTests(SemsApiFactory factory) => _factory = factory;

    /// <summary>Brazo fijo para que la prueba no dependa del azar.</summary>
    private sealed class BrazoFijo : IArmAssigner
    {
        public ExperimentArm Brazo { get; set; } = ExperimentArm.CONTROL;
        public ExperimentArm Assign(bool admiteVarianteB) => Brazo;
    }

    private async Task<(TestUser Manager, Guid SiteId)> LocalConReglaAsync()
    {
        var manager = await _factory.CreateUserAsync();
        var organization = await manager.Client.CreateOrganizationAsync(manager.UserId);
        var site = await manager.Client.CreateSiteAsync(organization.Id("organization_id"), "X-001", 120m);
        var siteId = site.Id("site_id");
        await (await manager.Client.PostDemandRuleAsync(siteId, manager.UserId, 120, 85))
            .ExpectAsync(HttpStatusCode.Created);
        return (manager, siteId);
    }

    private static Task<HttpResponseMessage> Inscribir(HttpClient client, Guid siteId, bool consent) =>
        client.PutJsonAsync($"{Base}/sites/{siteId}/enrollment", new { consent });

    // ----------------------------------------------------------- inscripcion

    [Fact]
    public async Task Enroll_WithoutConsent_Returns400()
    {
        var (manager, siteId) = await LocalConReglaAsync();

        var response = await Inscribir(manager.Client, siteId, consent: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Enroll_SomeoneElsesSite_Returns403()
    {
        var (_, siteId) = await LocalConReglaAsync();
        var otro = await _factory.CreateUserAsync();

        var response = await Inscribir(otro.Client, siteId, consent: true);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Enroll_ThenWithdraw_TheStatusFollows()
    {
        var (manager, siteId) = await LocalConReglaAsync();

        var inscrito = await (await Inscribir(manager.Client, siteId, consent: true)).ExpectAsync(HttpStatusCode.OK);
        Assert.True(inscrito.GetProperty("enrolled").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.Client.DeleteAsync($"{Base}/sites/{siteId}/enrollment")).StatusCode);
        var estado = await (await manager.Client.GetAsync($"{Base}/sites/{siteId}/enrollment"))
            .ExpectAsync(HttpStatusCode.OK);
        Assert.False(estado.GetProperty("enrolled").GetBoolean());
    }

    [Fact]
    public async Task Results_ForSomeoneWhoIsNotAnAnalyst_Returns403()
    {
        var user = await _factory.CreateUserAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.GetAsync($"{Base}/results")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.GetAsync($"{Base}/episodes.csv")).StatusCode);
        var acceso = await (await user.Client.GetAsync($"{Base}/access")).ExpectAsync(HttpStatusCode.OK);
        Assert.False(acceso.GetProperty("analyst").GetBoolean());
    }

    // ------------------------------------------------------------ el piloto

    [Fact]
    public async Task Pilot_ControlAndAlertEpisodes_AreMeasuredFromTheReadingsAndReachTheResults()
    {
        var (manager, siteId) = await LocalConReglaAsync();
        var brazo = new BrazoFijo();
        await using var app = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Experiments:AnalystEmails", manager.Email);
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IArmAssigner>();
                s.AddSingleton<IArmAssigner>(brazo);
            });
        });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", manager.Token);

        await (await Inscribir(client, siteId, consent: true)).ExpectAsync(HttpStatusCode.OK);
        var meter = await (await client.PostMeterAsync(manager.UserId, $"EXP-{Guid.NewGuid():N}", siteId))
            .ExpectAsync(HttpStatusCode.Created);
        var meterId = meter.Text("id");
        var t0 = DateTime.UtcNow.AddHours(-3);

        async Task Lectura(double kw, int minuto) =>
            await (await client.PostReadingAsync(manager.UserId, meterId, null, kw * 1000,
                timestamp: t0.AddMinutes(minuto))).ExpectAsync(HttpStatusCode.Created);

        // Episodio de control: cruza, no se avisa, baja a los 10 minutos.
        await Lectura(104, 0);
        await Lectura(95, 10);
        await Lectura(94, 11);

        // Episodio con aviso (texto A): cruza, se avisa, baja a los 5 minutos.
        brazo.Brazo = ExperimentArm.A;
        await Lectura(105, 40);
        await Lectura(90, 45);
        await Lectura(89, 46);

        var correo = Assert.Single(await _factory.Emails.WaitForAsync(manager.Email, AlertSubject));
        var episodio = System.Text.RegularExpressions.Regex.Match(correo.Body, @"alerts\?episode=([0-9a-f-]{36})")
            .Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(episodio));

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostJsonAsync($"{Base}/episodes/{episodio}/opened", new { channel = "email" })).StatusCode);

        var resultados = await (await client.GetAsync($"{Base}/results?from={t0.AddHours(-1):O}"))
            .ExpectAsync(HttpStatusCode.OK);
        var brazos = resultados.GetProperty("arms").EnumerateArray()
            .ToDictionary(a => a.Text("arm"), a => a);
        Assert.Equal(1, brazos["CONTROL"].GetProperty("episodes").GetInt32());
        Assert.Equal(1, brazos["CONTROL"].GetProperty("recovered_on_time").GetInt32());
        Assert.Equal(0, brazos["CONTROL"].GetProperty("alerts_sent").GetInt32());
        Assert.Equal(1, brazos["A"].GetProperty("episodes").GetInt32());
        Assert.Equal(1, brazos["A"].GetProperty("alerts_opened").GetInt32());
        Assert.Equal(17, resultados.GetProperty("comparisons")[0].GetProperty("required_per_group").GetInt32());

        var csv = await (await client.GetAsync($"{Base}/episodes.csv?from={t0.AddHours(-1):O}")).Content.ReadAsStringAsync();
        var filas = csv.Trim().Split('\n');
        Assert.Equal(3, filas.Length);
        Assert.Contains(filas, f => f.StartsWith(episodio) && f.Contains(",A,"));
    }

    // ------------------------------------------------------ eventos del cliente

    [Fact]
    public async Task ProductEvents_OnlyTheTrackingPlanEventsAndNoPersonalData()
    {
        var (manager, siteId) = await LocalConReglaAsync();

        var desconocido = await manager.Client.PostJsonAsync("/api/v1/product-events",
            new { name = "alert_sent", site_id = siteId });
        var conCorreo = await manager.Client.PostJsonAsync("/api/v1/product-events",
            new { name = "zone_breakdown_viewed", site_id = siteId, properties = new { email = "x@y.z" } });
        var valido = await manager.Client.PostJsonAsync("/api/v1/product-events",
            new { name = "zone_breakdown_viewed", site_id = siteId, properties = new { zone_count = 3, period_days = 30 } });

        Assert.Equal(HttpStatusCode.BadRequest, desconocido.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, conCorreo.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, valido.StatusCode);
    }

    [Fact]
    public async Task ProductEvents_AboutSomeoneElsesSite_Returns403()
    {
        var (_, siteId) = await LocalConReglaAsync();
        var otro = await _factory.CreateUserAsync();

        var response = await otro.Client.PostJsonAsync("/api/v1/product-events",
            new { name = "bill_estimate_viewed", site_id = siteId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
