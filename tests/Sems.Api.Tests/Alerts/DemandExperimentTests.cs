using NSubstitute;
using Sems.Api.Modules.Alerts.Application;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Alerts.Domain.Services;
using Sems.Api.Shared.Analytics;
using Sems.Api.Shared.Events;
using Xunit;

namespace Sems.Api.Tests.Alerts;

/// <summary>Ciclo de vida de un episodio de demanda (definicion de la seccion 8.2.3).</summary>
public class DemandEpisodeTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 23, 0, 0, DateTimeKind.Utc);

    // 120 kW contratados, aviso al 85 %: el umbral es 102 kW.
    private static DemandRule Regla() =>
        DemandRule.Create(Guid.NewGuid(), Guid.NewGuid(), "Contracted", 120, 85, true);

    private static DemandEpisode Abierto(ExperimentArm brazo = ExperimentArm.A) =>
        DemandEpisode.Open(Regla(), brazo, 104, T0);

    [Fact]
    public void Open_BelowTheThreshold_IsRefused()
    {
        Assert.ThrowsAny<Exception>(() => DemandEpisode.Open(Regla(), ExperimentArm.A, 90, T0));
    }

    [Fact]
    public void Registrar_FirstReadingBelowWithin30Minutes_CountsAsRecoveredOnTime()
    {
        var episodio = Abierto();

        Assert.False(episodio.Registrar(106, T0.AddMinutes(5)));
        Assert.True(episodio.Registrar(95, T0.AddMinutes(20)));

        Assert.True(episodio.RecoveredOnTime);
        Assert.True(episodio.IsOpen);
        Assert.Equal(106, episodio.PeakKw);
    }

    [Fact]
    public void Registrar_TwoConsecutiveReadingsBelow_ClosesTheEpisode()
    {
        var episodio = Abierto();

        episodio.Registrar(95, T0.AddMinutes(10));
        episodio.Registrar(94, T0.AddMinutes(11));

        Assert.False(episodio.IsOpen);
        Assert.Equal(T0.AddMinutes(11), episodio.ClosedAt);
    }

    [Fact]
    public void Registrar_ABelowReadingFollowedByAHighOne_ResetsTheCount()
    {
        var episodio = Abierto();

        episodio.Registrar(95, T0.AddMinutes(10));
        episodio.Registrar(105, T0.AddMinutes(11));
        episodio.Registrar(96, T0.AddMinutes(12));

        Assert.True(episodio.IsOpen);
        Assert.Equal(T0.AddMinutes(10), episodio.RecoveredAt);
    }

    [Fact]
    public void Recovery_After30Minutes_IsNotOnTime()
    {
        var episodio = Abierto();

        episodio.Registrar(95, T0.AddMinutes(31));

        Assert.NotNull(episodio.RecoveredAt);
        Assert.False(episodio.RecoveredOnTime);
    }

    [Fact]
    public void CerrarPorTiempo_ClosesAtSixtyMinutesWithoutRecovery()
    {
        var episodio = Abierto();
        Assert.True(episodio.ExpiredAt(T0.AddMinutes(60)));

        episodio.CerrarPorTiempo();

        Assert.Equal(T0.AddMinutes(60), episodio.ClosedAt);
        Assert.False(episodio.RecoveredOnTime);
    }

    [Fact]
    public void MinutesToRecovery_CountsFromTheAlertWhenThereIsOne()
    {
        var episodio = Abierto();
        episodio.AnotarAviso(Guid.NewGuid(), T0.AddMinutes(2), "email");

        episodio.Registrar(90, T0.AddMinutes(12));

        Assert.Equal(10, episodio.MinutesToRecovery);
    }

    [Fact]
    public void AnotarApertura_OnlyTheFirstOpeningCounts()
    {
        var episodio = Abierto();
        episodio.AnotarAviso(Guid.NewGuid(), T0, "email");

        Assert.Equal(90, episodio.AnotarApertura(T0.AddSeconds(90)));
        Assert.Null(episodio.AnotarApertura(T0.AddMinutes(10)));
        Assert.Equal(T0.AddSeconds(90), episodio.AlertOpenedAt);
    }

    [Fact]
    public void Control_AboveContractedPower_TriggersTheSafetyCutoff()
    {
        var episodio = Abierto(ExperimentArm.CONTROL);

        Assert.False(episodio.RequiereCorteDeSeguridad(110));
        Assert.True(episodio.RequiereCorteDeSeguridad(121));
        Assert.False(Abierto(ExperimentArm.A).RequiereCorteDeSeguridad(121));
    }
}

/// <summary>Valores contrastados con las tablas del informe y con la literatura.</summary>
public class ExperimentStatisticsTests
{
    [Theory]
    [InlineData(0.15, 0.60, 17)]
    [InlineData(0.40, 0.60, 97)]
    [InlineData(0.25, 0.70, 19)]
    [InlineData(0.20, 0.50, 39)]
    public void RequiredPerGroup_MatchesTheTableOfSection825(double p1, double p2, int esperado)
    {
        Assert.Equal(esperado, ExperimentStatistics.RequiredPerGroup(p1, p2));
    }

    [Fact]
    public void Wilson_FiveOfTen()
    {
        var (bajo, alto) = ExperimentStatistics.Wilson(5, 10);
        Assert.Equal(0.2366, bajo, 4);
        Assert.Equal(0.7634, alto, 4);
    }

    [Fact]
    public void Wilson_ZeroSuccesses_StaysInsideTheUnitInterval()
    {
        var (bajo, alto) = ExperimentStatistics.Wilson(0, 10);
        Assert.Equal(0, bajo, 6);
        Assert.Equal(0.2775, alto, 4);
    }

    [Fact]
    public void Difference_ReproducesNewcombe1998Example()
    {
        // Newcombe (1998), tabla II: 56/70 frente a 48/80, metodo 10.
        var (d, bajo, alto) = ExperimentStatistics.Difference(56, 70, 48, 80);
        Assert.Equal(0.2, d, 6);
        Assert.Equal(0.0524, bajo, 4);
        Assert.Equal(0.3339, alto, 4);
    }

    [Theory]
    [InlineData(3, 4, 1, 4, 0.4857)]
    [InlineData(12, 17, 3, 17, 0.0049)]
    public void FisherExact_TwoSided(int k1, int n1, int k2, int n2, double esperado)
    {
        Assert.Equal(esperado, ExperimentStatistics.FisherExact(k1, n1, k2, n2), 4);
    }

    [Fact]
    public void TwoProportionZ_NoDifference_GivesPOne()
    {
        var (z, p) = ExperimentStatistics.TwoProportionZ(5, 10, 5, 10);
        Assert.Equal(0, z, 6);
        Assert.Equal(1, p, 6);
    }

    [Fact]
    public void Clustering_IdenticalSites_HasNoIntraclassCorrelation()
    {
        var (icc, m, deff) = ExperimentStatistics.Clustering(new[] { (4, 8), (4, 8), (4, 8) });
        Assert.Equal(0, icc!.Value, 6);
        Assert.Equal(8, m);
        Assert.Equal(1, deff, 6);
    }

    [Fact]
    public void Clustering_SitesThatAlwaysOrNeverRecover_InflateTheDesignEffect()
    {
        var (icc, _, deff) = ExperimentStatistics.Clustering(new[] { (8, 8), (0, 8), (8, 8), (0, 8) });
        Assert.True(icc > 0.9);
        Assert.True(deff > 7);
    }
}

/// <summary>
/// La evaluacion de demanda con el experimento activo: que brazo avisa, con
/// que texto, y cuando se rompe el control por seguridad.
/// </summary>
public class DemandExperimentEvaluationTests
{
    private static readonly Guid SiteId = Guid.NewGuid();
    private static readonly DateTime T0 = new(2026, 12, 1, 23, 0, 0, DateTimeKind.Utc);

    private readonly IAlertRepository _alerts = Substitute.For<IAlertRepository>();
    private readonly IDemandRuleRepository _rules = Substitute.For<IDemandRuleRepository>();
    private readonly IDemandEpisodeRepository _episodes = Substitute.For<IDemandEpisodeRepository>();
    private readonly IExperimentEnrollmentRepository _enrollments = Substitute.For<IExperimentEnrollmentRepository>();
    private readonly IArmAssigner _arms = Substitute.For<IArmAssigner>();
    private readonly ISiteLoadReader _load = Substitute.For<ISiteLoadReader>();
    private readonly IProductEventLog _events = Substitute.For<IProductEventLog>();
    private readonly IDomainEventBus _bus = Substitute.For<IDomainEventBus>();
    private readonly List<DemandEpisode> _guardados = new();
    private readonly AlertCommandService _service;

    public DemandExperimentEvaluationTests()
    {
        _alerts.SaveAsync(Arg.Any<Alert>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<Alert>());
        _rules.FindActiveBySiteIdAsync(SiteId, Arg.Any<CancellationToken>())
            .Returns(new List<DemandRule> { DemandRule.Create(SiteId, Guid.NewGuid(), "Contracted", 120, 85, true) });
        _episodes.SaveAsync(Arg.Any<DemandEpisode>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var e = c.Arg<DemandEpisode>();
            if (!_guardados.Contains(e)) _guardados.Add(e);
            return e;
        });
        _episodes.FindOpenByRuleAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => _guardados.LastOrDefault(e => e.IsOpen));
        _enrollments.FindBySiteAsync(SiteId, Arg.Any<CancellationToken>())
            .Returns(ExperimentEnrollment.Consent(SiteId, Guid.NewGuid()));
        _load.LoadAtAsync(SiteId, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new SiteLoad(104, new List<ZoneLoad> { new(Guid.NewGuid(), "Sales floor", 40) }, true));

        _service = new AlertCommandService(_alerts, Substitute.For<IThresholdRepository>(),
            Substitute.For<IInactivityRuleRepository>(), _rules,
            Substitute.For<INotificationPreferenceRepository>(), _bus,
            new DemandExperimentContext(_episodes, _enrollments, _arms, _load, _events));
    }

    private void Brazo(ExperimentArm brazo) => _arms.Assign(Arg.Any<bool>()).Returns(brazo);

    private Task<List<Alert>> Lectura(double kw, int minuto) =>
        _service.EvaluateDemandAsync(SiteId, kw, T0.AddMinutes(minuto));

    [Fact]
    public async Task Control_CrossingTheThreshold_RecordsTheEpisodeButSendsNoAlert()
    {
        Brazo(ExperimentArm.CONTROL);

        var alertas = await Lectura(104, 0);

        Assert.Empty(alertas);
        _bus.DidNotReceive().Publish(Arg.Any<DomainEvents.AlertTriggered>());
        var episodio = Assert.Single(_guardados);
        Assert.Equal(ExperimentArm.CONTROL, episodio.Arm);
        await _events.Received(1).RecordAsync(ProductEvents.AlertSuppressed, Arg.Any<Guid?>(),
            SiteId, Arg.Any<IReadOnlyDictionary<string, object?>?>(), Arg.Any<DateTime?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Control_AboveContractedPower_SendsTheAlertAndLeavesTheAnalysis()
    {
        Brazo(ExperimentArm.CONTROL);
        await Lectura(104, 0);

        var alertas = await Lectura(125, 3);

        Assert.Single(alertas);
        var episodio = Assert.Single(_guardados);
        Assert.True(episodio.Excluded);
        Assert.Equal(DemandEpisode.ExclusionPorSeguridad, episodio.ExclusionReason);
    }

    [Fact]
    public async Task ArmA_SendsTheMeasuredValueText()
    {
        Brazo(ExperimentArm.A);

        var alerta = Assert.Single(await Lectura(104, 0));

        Assert.Contains("104 kW of 120 kW contracted", alerta.Message);
        Assert.NotNull(_guardados.Single().AlertSentAt);
    }

    [Fact]
    public async Task ArmB_NamesTheZoneAndTheKilowattsToCut()
    {
        Brazo(ExperimentArm.B);

        var alerta = Assert.Single(await Lectura(104, 0));

        Assert.StartsWith("Act now", alerta.Title);
        Assert.Contains("Zone 'Sales floor'", alerta.Message);
        Assert.Contains("frees the 2 kW needed", alerta.Message);
    }

    [Fact]
    public async Task ArmA_AlsoStoresTheSpanishText()
    {
        Brazo(ExperimentArm.A);

        var alerta = Assert.Single(await Lectura(104, 0));

        Assert.Equal("Demanda cerca del límite contratado", alerta.TitleEs);
        Assert.Contains("104 kW de 120 kW contratados", alerta.MessageEs);
    }

    [Fact]
    public async Task ArmB_SpanishTextNamesTheZoneToo()
    {
        Brazo(ExperimentArm.B);

        var alerta = Assert.Single(await Lectura(104, 0));

        Assert.StartsWith("Actúa ahora", alerta.TitleEs);
        Assert.Contains("La zona «Sales floor»", alerta.MessageEs);
        Assert.Contains("libera los 2 kW", alerta.MessageEs);
    }

    [Fact]
    public async Task TheAlertCarriesTheEpisodeSoTheEmailLinkCanMeasureTheOpening()
    {
        Brazo(ExperimentArm.A);

        await Lectura(104, 0);

        var episodio = _guardados.Single();
        _bus.Received(1).Publish(Arg.Is<DomainEvents.AlertTriggered>(e => e.EpisodeId == episodio.EpisodeId));
    }

    [Fact]
    public async Task SiteOutsideThePilot_AlwaysAlertsAndUsesArmNone()
    {
        _enrollments.FindBySiteAsync(SiteId, Arg.Any<CancellationToken>()).Returns((ExperimentEnrollment?)null);

        Assert.Single(await Lectura(104, 0));

        Assert.Equal(ExperimentArm.NONE, _guardados.Single().Arm);
        _arms.DidNotReceive().Assign(Arg.Any<bool>());
    }

    [Fact]
    public async Task SameEpisode_KeepsItsArmAcrossReadings()
    {
        Brazo(ExperimentArm.CONTROL);
        await Lectura(104, 0);
        Brazo(ExperimentArm.A);

        Assert.Empty(await Lectura(106, 1));

        Assert.Single(_guardados);
        _arms.Received(1).Assign(Arg.Any<bool>());
    }

    [Fact]
    public async Task AfterRecoveryAndClosure_TheNextCrossingOpensANewEpisode()
    {
        Brazo(ExperimentArm.A);
        await Lectura(104, 0);
        await Lectura(95, 10);
        await Lectura(94, 11);

        await Lectura(105, 40);

        Assert.Equal(2, _guardados.Count);
        Assert.True(_guardados[0].RecoveredOnTime);
        Assert.False(_guardados[0].IsOpen);
        Assert.True(_guardados[1].IsOpen);
    }
}
