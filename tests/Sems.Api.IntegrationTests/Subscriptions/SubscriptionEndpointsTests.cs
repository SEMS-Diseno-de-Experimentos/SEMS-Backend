using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Shared.Persistence;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Subscriptions;

/// <summary>
/// Planes y suscripciones. El contrato es asimetrico a proposito: peticion en
/// snake_case y respuesta en PascalCase.
/// </summary>
public class SubscriptionEndpointsTests : IClassFixture<SemsApiFactory>
{
    private readonly SemsApiFactory _factory;

    public SubscriptionEndpointsTests(SemsApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> PlanAsync(HttpClient client, string name)
    {
        var plans = await (await client.GetAsync("/api/v1/subscription-plans")).ExpectAsync(HttpStatusCode.OK);
        return plans.EnumerateArray().Single(p => p.Text("Name") == name);
    }

    private static string SitesLimit(JsonElement plan) => plan.GetProperty("PlanFeatures")
        .EnumerateArray().Single(f => f.Text("FeatureCode") == "SITES_LIMIT").Text("FeatureValue");

    [Fact]
    public async Task GetPlans_Authenticated_Returns200WithThreePlansAndSitesLimitInPascalCase()
    {
        var user = await _factory.CreateUserAsync();

        var plans = await (await user.Client.GetAsync("/api/v1/subscription-plans"))
            .ExpectAsync(HttpStatusCode.OK);

        Assert.Equal(new[] { "Básico", "Pro", "Enterprise" },
            plans.EnumerateArray().Select(p => p.Text("Name")));
        Assert.Equal(new[] { "1", "5", "ilimitado" }, plans.EnumerateArray().Select(SitesLimit));
        Assert.All(plans.EnumerateArray(), p =>
        {
            Assert.True(p.TryGetProperty("PlanID", out _));
            Assert.False(p.TryGetProperty("plan_id", out _));
        });
    }

    [Fact]
    public async Task GetPlans_EachPlanDescribesItself_WithoutNamingAPlanThatDoesNotExist()
    {
        // El plan Pro decia "Todo lo de Básica" y Enterprise "Todo lo de
        // Premium": un plan que el catalogo no vende. Quien compara planes para
        // decidir no puede saber que incluye un nombre inventado.
        var user = await _factory.CreateUserAsync();

        var plans = await (await user.Client.GetAsync("/api/v1/subscription-plans"))
            .ExpectAsync(HttpStatusCode.OK);

        var nombres = plans.EnumerateArray().Select(p => p.Text("Name")).ToList();
        var textos = plans.EnumerateArray()
            .SelectMany(p => p.GetProperty("PlanFeatures").EnumerateArray())
            .Select(f => f.Text("FeatureName"))
            .ToList();

        Assert.DoesNotContain(textos, t => t.Contains("Premium", StringComparison.OrdinalIgnoreCase));
        // Lo que un plan diga que incluye tiene que ser un plan del catalogo.
        foreach (var texto in textos.Where(t => t.StartsWith("Todo lo del plan ")))
        {
            Assert.Contains(texto["Todo lo del plan ".Length..], nombres);
        }
    }

    private static async Task<JsonElement> PruebaAsync(TestUser user) =>
        Assert.Single((await (await user.Client.GetAsync($"/api/v1/subscriptions/users/{user.UserId}"))
            .ExpectAsync(HttpStatusCode.OK)).EnumerateArray());

    [Fact]
    public async Task Create_PaidPlanWithoutPaying_Returns409()
    {
        // Antes creaba una suscripcion activa a Pro sin cobrar nada.
        var user = await _factory.CreateUserAsync();
        var pro = await PlanAsync(user.Client, "Pro");

        var response = await user.Client.PostJsonAsync("/api/v1/subscriptions",
            new { user_id = user.UserId.ToString(), plan_id = pro.Text("PlanID") });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_SecondTrial_Returns409()
    {
        var user = await _factory.CreateUserAsync();
        var basico = await PlanAsync(user.Client, "Básico");

        var response = await user.Client.PostJsonAsync("/api/v1/subscriptions",
            new { user_id = user.UserId.ToString(), plan_id = basico.Text("PlanID") });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_UnknownPlan_Returns404()
    {
        var user = await _factory.CreateUserAsync();

        var response = await user.Client.PostJsonAsync("/api/v1/subscriptions",
            new { user_id = user.UserId.ToString(), plan_id = Guid.NewGuid().ToString() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ChangePlan_UpgradeWithoutPaying_Returns409()
    {
        var user = await _factory.CreateUserAsync();
        var enterprise = await PlanAsync(user.Client, "Enterprise");
        var prueba = await PruebaAsync(user);

        var response = await user.Client.PatchJsonAsync(
            $"/api/v1/subscriptions/{prueba.Text("SubscriptionID")}/change-plan",
            new { new_plan_id = enterprise.Text("PlanID") });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("TRIAL", (await PruebaAsync(user)).Text("Status"));
    }

    [Fact]
    public async Task Cancel_Twice_SecondReturns409()
    {
        var user = await _factory.CreateUserAsync();
        var url = $"/api/v1/subscriptions/{(await PruebaAsync(user)).Text("SubscriptionID")}/cancel";

        var first = await user.Client.PatchAsync(url, null);
        var second = await user.Client.PatchAsync(url, null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("CANCELLED", (await first.ReadJsonAsync()).Text("Status"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Register_NewAccount_StartsAThirtyDayTrialOnTheEntryPlan()
    {
        var user = await _factory.CreateUserAsync();
        var basico = await PlanAsync(user.Client, "Básico");

        var subscription = await PruebaAsync(user);

        Assert.Equal(basico.Text("PlanID"), subscription.Text("PlanID"));
        Assert.Equal("TRIAL", subscription.Text("Status"));
        var dias = (subscription.GetProperty("EndDate").GetDateTime()
                    - subscription.GetProperty("StartDate").GetDateTime()).TotalDays;
        Assert.Equal(30, dias, 3);
        // Formato del recurso: PascalCase, como el resto del modulo.
        Assert.False(subscription.TryGetProperty("subscription_id", out _));
    }

    // ------------------------------------------------- al vencer la prueba

    private async Task VencerPruebaAsync(TestUser user)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SemsDbContext>();
        await db.Set<Subscription>().Where(s => s.UserId == user.UserId.ToString())
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.EndDate, DateTime.UtcNow.AddMinutes(-1)));
    }

    [Fact]
    public async Task TrialEnded_ReadsAsExpiredAndBlocksNewSitesUntilAPlanIsPaid()
    {
        var user = await _factory.CreateUserAsync();
        var organizacion = await user.Client.CreateOrganizationAsync(user.UserId);
        var orgId = Guid.Parse(organizacion.Text("organization_id"));
        await VencerPruebaAsync(user);

        Assert.Equal("EXPIRED", (await PruebaAsync(user)).Text("Status"));
        var bloqueado = await user.Client.PostSiteAsync(orgId, "S-VENCIDA");
        Assert.Equal(HttpStatusCode.Conflict, bloqueado.StatusCode);
        Assert.Contains("free trial (ended)", (await bloqueado.ReadJsonAsync()).Text("message"));

        // Paga Básico por el checkout y puede seguir.
        var basico = await PlanAsync(user.Client, "Básico");
        await user.Client.PayForPlanAsync(user.UserId,
            Guid.Parse((await PruebaAsync(user)).Text("SubscriptionID")),
            Guid.Parse(basico.Text("PlanID")), basico.Number("Price"));

        Assert.Equal("ACTIVE", (await PruebaAsync(user)).Text("Status"));
        Assert.Equal(HttpStatusCode.Created,
            (await user.Client.PostSiteAsync(orgId, "S-PAGADA")).StatusCode);
    }
}
