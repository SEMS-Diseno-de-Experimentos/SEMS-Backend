using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;
using Sems.Api.Modules.Subscriptions.Infrastructure;
using Xunit;

namespace Sems.Api.Tests.Subscriptions;

/// <summary>
/// Carga de los planes por defecto. Los planes se miden en locales
/// (<c>SITES_LIMIT</c>), no en dispositivos.
/// </summary>
public class PlanSeederTests
{
    private readonly PlanesEnMemoria _plans = new();
    private readonly PlanSeeder _seeder;

    public PlanSeederTests() =>
        _seeder = new PlanSeeder(_plans, new ConfigurationBuilder().Build(),
            NullLogger<PlanSeeder>.Instance);

    private List<SubscriptionPlan> _saved => _plans.Planes;

    private static string? Feature(SubscriptionPlan plan, string code) =>
        plan.PlanFeatures.SingleOrDefault(f => f.FeatureCode == code)?.FeatureValue;

    [Fact]
    public async Task SeedAsync_EmptyCatalog_LoadsBasicoProAndEnterprise()
    {
        await _seeder.SeedAsync();

        Assert.Equal(new[] { "Básico", "Pro", "Enterprise" }, _saved.Select(p => p.Name));
        Assert.All(_saved, p => Assert.True(p.Active));
    }

    [Theory]
    [InlineData("Básico", "1", 29.90)]
    [InlineData("Pro", "5", 79.90)]
    [InlineData("Enterprise", "ilimitado", 129.90)]
    public async Task SeedAsync_EmptyCatalog_GivesEachPlanItsSitesLimitAndPrice(string name,
        string sitesLimit, double price)
    {
        await _seeder.SeedAsync();

        var plan = _saved.Single(p => p.Name == name);
        Assert.Equal(sitesLimit, Feature(plan, "SITES_LIMIT"));
        Assert.Equal(price, plan.Price);
        Assert.Equal("PEN", plan.Currency);
    }

    [Fact]
    public async Task SeedAsync_AllPlans_HaveSitesLimitAndNoneKeepsTheOldDevicesLimit()
    {
        await _seeder.SeedAsync();

        Assert.All(_saved, plan =>
        {
            Assert.NotNull(Feature(plan, "SITES_LIMIT"));
            Assert.Null(Feature(plan, "LINKED_DEVICES_LIMIT"));
        });
    }

    [Fact]
    public async Task SeedAsync_CatalogAlreadyUpToDate_WritesNothing()
    {
        var repo = new PlanesEnMemoria();
        var seeder = new PlanSeeder(repo, new ConfigurationBuilder().Build(),
            NullLogger<PlanSeeder>.Instance);
        await seeder.SeedAsync();
        repo.Guardados = 0;

        await seeder.SeedAsync();

        Assert.Equal(0, repo.Guardados);
        Assert.Equal(3, repo.Planes.Count);
    }

    // ------------------------------------------- catalogo anterior en la base

    /// <summary>Lo que tenia produccion: el catalogo de antes del 28 de octubre.</summary>
    private static PlanesEnMemoria CatalogoAnterior()
    {
        var repo = new PlanesEnMemoria();
        var free = SubscriptionPlan.Create("Free", "Gratis", 0, "PEN", "monthly");
        free.AddFeature("LINKED_DEVICES_LIMIT", "Dispositivos", "3");
        var plus = SubscriptionPlan.Create("Plus", "Plus", 15, "PEN", "monthly");
        plus.AddFeature("LINKED_DEVICES_LIMIT", "Dispositivos", "10");
        var pro = SubscriptionPlan.Create("Pro", "Pro", 25, "PEN", "monthly");
        pro.AddFeature("UNLIMITED_DEVICES", "Ilimitado", "enabled");
        pro.AddFeature(PlanFeature.StripePriceIdCode, "Stripe price id", "price_existente");
        repo.Planes.AddRange(new[] { free, plus, pro });
        return repo;
    }

    [Fact]
    public async Task SeedAsync_PreviousCatalog_RetiresWhatIsNoLongerSoldAndAddsTheRest()
    {
        var repo = CatalogoAnterior();

        await new PlanSeeder(repo, new ConfigurationBuilder().Build(),
            NullLogger<PlanSeeder>.Instance).SeedAsync();

        var activos = repo.Planes.Where(p => p.Active).OrderBy(p => p.Price).ToList();
        Assert.Equal(new[] { "Básico", "Pro", "Enterprise" }, activos.Select(p => p.Name));
        Assert.Equal(new[] { 29.90, 79.90, 129.90 }, activos.Select(p => p.Price));
        // Los retirados siguen en la base: hay suscripciones que apuntan a ellos.
        Assert.False(repo.Planes.Single(p => p.Name == "Free").Active);
        Assert.False(repo.Planes.Single(p => p.Name == "Plus").Active);
    }

    [Fact]
    public async Task SeedAsync_PreviousPro_GetsTheCurrentQuotasAndKeepsItsStripePrice()
    {
        var repo = CatalogoAnterior();
        var idDelPro = repo.Planes.Single(p => p.Name == "Pro").PlanId;

        await new PlanSeeder(repo, new ConfigurationBuilder().Build(),
            NullLogger<PlanSeeder>.Instance).SeedAsync();

        // Mismo plan (las suscripciones a Pro siguen apuntando a el), terminos nuevos.
        var pro = repo.Planes.Single(p => p.Name == "Pro");
        Assert.Equal(idDelPro, pro.PlanId);
        Assert.Equal("5", Feature(pro, "SITES_LIMIT"));
        Assert.Equal("50", Feature(pro, "DEVICES_PER_SITE_LIMIT"));
        Assert.Null(Feature(pro, "UNLIMITED_DEVICES"));
        Assert.Equal("price_existente", pro.StripePriceId());
    }

    private sealed class PlanesEnMemoria : IPlanRepository
    {
        public List<SubscriptionPlan> Planes { get; } = new();
        public int Guardados { get; set; }

        public Task<SubscriptionPlan> SaveAsync(SubscriptionPlan plan, CancellationToken ct = default)
        {
            if (!Planes.Contains(plan)) Planes.Add(plan);
            Guardados++;
            return Task.FromResult(plan);
        }

        public Task<SubscriptionPlan?> FindByIdAsync(Guid planId, CancellationToken ct = default) =>
            Task.FromResult(Planes.FirstOrDefault(p => p.PlanId == planId));

        public Task<SubscriptionPlan?> FindByNameAsync(string name, CancellationToken ct = default) =>
            Task.FromResult(Planes.FirstOrDefault(p => p.Name == name));

        public Task<List<SubscriptionPlan>> FindAllActiveAsync(CancellationToken ct = default) =>
            Task.FromResult(Planes.Where(p => p.Active).OrderBy(p => p.Price).ToList());

        public Task<List<SubscriptionPlan>> FindAllAsync(CancellationToken ct = default) =>
            Task.FromResult(Planes.OrderBy(p => p.Price).ToList());

        public Task<long> CountAsync(CancellationToken ct = default) =>
            Task.FromResult((long)Planes.Count);
    }
}
