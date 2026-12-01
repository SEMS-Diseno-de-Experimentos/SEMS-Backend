using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;

namespace Sems.Api.Modules.Subscriptions.Infrastructure;

/// <summary>
/// Pasa a prueba las suscripciones que siguen en un plan que ya no se vende.
/// </summary>
/// <remarks>
/// <para>Al sincronizar el catalogo, Free y Plus quedaron retirados, pero las
/// cuentas suscritas a ellos seguian "activas" en un plan sin cupos: podian dar
/// de alta lo que quisieran sin pagar nunca. Se les abre la misma prueba de 30
/// dias que a una cuenta nueva, sobre el plan de entrada; al vencer, eligen
/// plan como cualquiera.</para>
///
/// <para>Corre en cada arranque y es idempotente: una suscripcion ya movida deja
/// de estar en un plan retirado.</para>
/// </remarks>
public sealed class RetiredPlanSubscriptions
{
    private readonly IPlanRepository _plans;
    private readonly ISubscriptionRepository _subscriptions;
    private readonly ILogger<RetiredPlanSubscriptions> _logger;

    public RetiredPlanSubscriptions(IPlanRepository plans, ISubscriptionRepository subscriptions,
        ILogger<RetiredPlanSubscriptions> logger)
    {
        _plans = plans;
        _subscriptions = subscriptions;
        _logger = logger;
    }

    public async Task MoveToTrialAsync(CancellationToken ct = default)
    {
        var entrada = (await _plans.FindAllActiveAsync(ct)).OrderBy(p => p.Price).FirstOrDefault();
        if (entrada is null)
        {
            return;
        }

        var movidas = 0;
        foreach (var retirado in (await _plans.FindAllAsync(ct)).Where(p => !p.Active))
        {
            foreach (var suscripcion in await _subscriptions.FindByPlanIdAsync(retirado.PlanId, ct))
            {
                if (suscripcion.Status is not (SubscriptionStatus.ACTIVE or SubscriptionStatus.TRIAL))
                {
                    continue;
                }
                suscripcion.MoveToTrial(entrada.PlanId);
                await _subscriptions.SaveAsync(suscripcion, ct);
                movidas++;
            }
        }
        if (movidas > 0)
        {
            _logger.LogInformation(
                "{Count} suscripcion(es) de planes retirados pasaron a prueba en {Plan}", movidas,
                entrada.Name);
        }
    }
}
