using Sems.Api.Modules.Subscriptions.Application;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Subscriptions.Infrastructure;

/// <summary>Aplica el plan que Stripe confirmo como pagado.</summary>
public sealed class PlanPurchasedHandler : IDomainEventHandler<DomainEvents.PlanPurchased>
{
    private readonly SubscriptionService _subscriptions;

    public PlanPurchasedHandler(SubscriptionService subscriptions) => _subscriptions = subscriptions;

    public Task HandleAsync(DomainEvents.PlanPurchased e, CancellationToken ct = default) =>
        _subscriptions.ActivatePaidAsync(e.UserId.ToString(), e.SubscriptionId, e.PlanId, ct);
}
