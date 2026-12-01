using Sems.Api.Modules.Payments.Domain.Services;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;

namespace Sems.Api.Modules.Payments.Infrastructure;

/// <summary>Resuelve <see cref="IPlanCatalog"/> contra el catalogo de suscripciones.</summary>
public sealed class SubscriptionsPlanCatalog : IPlanCatalog
{
    private readonly IPlanRepository _plans;

    public SubscriptionsPlanCatalog(IPlanRepository plans) => _plans = plans;

    public async Task<IPlanCatalog.PlanPrice?> PlanForSaleAsync(Guid planId,
        CancellationToken ct = default)
    {
        var plan = await _plans.FindByIdAsync(planId, ct);
        // Un plan retirado ya no se vende, aunque siga en la base.
        return plan is { Active: true }
            ? new IPlanCatalog.PlanPrice(plan.PlanId, plan.Name, plan.Price, plan.Currency)
            : null;
    }
}
