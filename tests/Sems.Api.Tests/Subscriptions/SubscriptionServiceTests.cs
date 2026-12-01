using NSubstitute;
using Sems.Api.Modules.Subscriptions.Application;
using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;
using Sems.Api.Modules.Subscriptions.Domain.Services;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Events;
using Xunit;

namespace Sems.Api.Tests.Subscriptions;

/// <summary>
/// Alta, cancelacion y cambio de plan, con los repositorios y el bus simulados.
/// </summary>
public class SubscriptionServiceTests
{
    private readonly IPlanRepository _plans = Substitute.For<IPlanRepository>();
    private readonly ISubscriptionRepository _subscriptions = Substitute.For<ISubscriptionRepository>();
    private readonly IDomainEventBus _bus = Substitute.For<IDomainEventBus>();
    private readonly SubscriptionService _service;
    private readonly SubscriptionPlan _pro = SubscriptionPlan.Create("Pro", null, 79.90, "PEN", "monthly");

    public SubscriptionServiceTests()
    {
        _plans.FindByIdAsync(_pro.PlanId, Arg.Any<CancellationToken>()).Returns(_pro);
        _subscriptions.SaveAsync(Arg.Any<Subscription>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Subscription>());

        _service = new SubscriptionService(_plans, _subscriptions, new SubscriptionManager(), _bus);
    }

    private Subscription Stored(Action<Subscription>? arrange = null)
    {
        var subscription = Subscription.Start(Guid.NewGuid().ToString(), _pro.PlanId, null);
        arrange?.Invoke(subscription);
        _subscriptions.FindByIdAsync(subscription.SubscriptionId, Arg.Any<CancellationToken>())
            .Returns(subscription);
        return subscription;
    }

    private SubscriptionPlan ConEntrada()
    {
        var basico = SubscriptionPlan.Create("Básico", null, 29.90, "PEN", "monthly");
        _plans.FindByIdAsync(basico.PlanId, Arg.Any<CancellationToken>()).Returns(basico);
        _plans.FindAllActiveAsync(Arg.Any<CancellationToken>())
            .Returns(new List<SubscriptionPlan> { basico, _pro });
        _subscriptions.FindByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new List<Subscription>());
        return basico;
    }

    // ----------------------------------------------------------------- prueba

    [Fact]
    public async Task StartTrialAsync_EntryPlan_StartsAThirtyDayTrial()
    {
        var basico = ConEntrada();
        var userId = Guid.NewGuid();

        var subscription = await _service.StartTrialAsync(userId.ToString(), basico.PlanId);

        Assert.Equal(SubscriptionStatus.TRIAL, subscription.Status);
        Assert.Equal(30, (subscription.EndDate!.Value - subscription.StartDate).TotalDays, 3);
        _bus.Received(1).Publish(Arg.Is<DomainEvents.SubscriptionChanged>(e => e.UserId == userId));
    }

    [Fact]
    public async Task StartTrialAsync_PaidPlan_IsRefused()
    {
        // Antes este camino creaba una suscripcion activa a cualquier plan sin cobrar.
        ConEntrada();

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.StartTrialAsync(Guid.NewGuid().ToString(), _pro.PlanId));

        Assert.Equal(ErrorCode.CONFLICT, error.Code);
        await _subscriptions.DidNotReceive().SaveAsync(Arg.Any<Subscription>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartTrialAsync_SecondTrial_IsRefused()
    {
        var basico = ConEntrada();
        _subscriptions.FindByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new List<Subscription> { Subscription.StartTrial("u", basico.PlanId) });

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.StartTrialAsync("u", basico.PlanId));

        Assert.Equal(ErrorCode.CONFLICT, error.Code);
    }

    // ------------------------------------------------------------------ pago

    [Fact]
    public async Task ActivatePaidAsync_TrialAccount_MovesToThePaidPlanAndEndsTheTrial()
    {
        var basico = ConEntrada();
        var prueba = Subscription.StartTrial("u", basico.PlanId);
        _subscriptions.FindByUserIdAsync("u", Arg.Any<CancellationToken>())
            .Returns(new List<Subscription> { prueba });

        var pagada = await _service.ActivatePaidAsync("u", prueba.SubscriptionId, _pro.PlanId);

        Assert.Same(prueba, pagada);
        Assert.Equal(SubscriptionStatus.ACTIVE, pagada.Status);
        Assert.Equal(_pro.PlanId, pagada.PlanId);
        Assert.Null(pagada.EndDate);
    }

    [Fact]
    public async Task ActivatePaidAsync_UnknownPlan_ThrowsNotFound()
    {
        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.ActivatePaidAsync("u", null, Guid.NewGuid()));

        Assert.Equal(ErrorCode.NOT_FOUND, error.Code);
    }

    // --------------------------------------------------------- cambio de plan

    [Fact]
    public async Task ChangePlanAsync_UpgradeWithoutPaying_IsRefused()
    {
        var basico = ConEntrada();
        var subscription = Stored(s => s.ActivatePaid(basico.PlanId));

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.ChangePlanAsync(subscription.SubscriptionId, _pro.PlanId));

        Assert.Equal(ErrorCode.CONFLICT, error.Code);
    }

    [Fact]
    public async Task ChangePlanAsync_DowngradeFromAPaidPlan_IsAllowed()
    {
        var basico = ConEntrada();
        var subscription = Stored();

        var cambiada = await _service.ChangePlanAsync(subscription.SubscriptionId, basico.PlanId);

        Assert.Equal(basico.PlanId, cambiada.PlanId);
    }

    [Fact]
    public async Task ChangePlanAsync_DuringTheTrial_IsRefused()
    {
        var basico = ConEntrada();
        var subscription = Stored(s => s.MoveToTrial(_pro.PlanId));

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.ChangePlanAsync(subscription.SubscriptionId, basico.PlanId));

        Assert.Equal(ErrorCode.CONFLICT, error.Code);
    }

    [Fact]
    public async Task CancelAsync_ActiveSubscription_EndsItCancelled()
    {
        var subscription = Stored();

        var cancelled = await _service.CancelAsync(subscription.SubscriptionId);

        Assert.Equal(SubscriptionStatus.CANCELLED, cancelled.Status);
        Assert.NotNull(cancelled.EndDate);
    }

    [Fact]
    public async Task CancelAsync_AlreadyCancelledSubscription_ThrowsConflict()
    {
        var subscription = Stored(s => s.Cancel());

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.CancelAsync(subscription.SubscriptionId));

        Assert.Equal(ErrorCode.CONFLICT, error.Code);
    }

    [Fact]
    public async Task ChangePlanAsync_ExpiredSubscription_ThrowsConflict()
    {
        var subscription = Stored(s => s.UpdateStatus(SubscriptionStatus.EXPIRED));

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.ChangePlanAsync(subscription.SubscriptionId, _pro.PlanId));

        Assert.Equal(ErrorCode.CONFLICT, error.Code);
    }

    [Fact]
    public async Task ChangePlanAsync_UnknownNewPlan_ThrowsNotFound()
    {
        var subscription = Stored();

        var error = await Assert.ThrowsAsync<AppException>(
            () => _service.ChangePlanAsync(subscription.SubscriptionId, Guid.NewGuid()));

        Assert.Equal(ErrorCode.NOT_FOUND, error.Code);
    }
}

/// <summary>Ciclo de la prueba gratis en la propia suscripcion.</summary>
public class SubscriptionTrialTests
{
    [Fact]
    public void Trial_BeforeItsEnd_IsInForce()
    {
        var prueba = Subscription.StartTrial("u", Guid.NewGuid());

        Assert.True(prueba.IsInForce(DateTime.UtcNow.AddDays(29)));
        Assert.Equal(SubscriptionStatus.TRIAL, prueba.EffectiveStatus(DateTime.UtcNow));
    }

    [Fact]
    public void Trial_AfterItsEnd_ReadsAsExpiredWithoutAnyWrite()
    {
        var prueba = Subscription.StartTrial("u", Guid.NewGuid());
        var despues = DateTime.UtcNow.AddDays(31);

        Assert.False(prueba.IsInForce(despues));
        Assert.True(prueba.TrialEnded(despues));
        Assert.Equal(SubscriptionStatus.EXPIRED, prueba.EffectiveStatus(despues));
        Assert.Equal(SubscriptionStatus.TRIAL, prueba.Status);
    }
}
