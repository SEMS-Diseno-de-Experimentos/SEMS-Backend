using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Subscriptions.Infrastructure;

/// <summary>
/// Cancela las suscripciones vigentes de quien borra su cuenta.
/// </summary>
/// <remarks>
/// Se cancelan y no se borran: los pagos y facturas que cuelgan de ellas son
/// registros contables que hay que conservar. Se hace sobre el repositorio y no
/// con el servicio, que avisaria por correo del cambio a una cuenta que ya no
/// existe.
/// </remarks>
public sealed class SubscriptionUserDeletedHandler : IDomainEventHandler<DomainEvents.UserDeleted>
{
    private readonly ISubscriptionRepository _subscriptions;

    public SubscriptionUserDeletedHandler(ISubscriptionRepository subscriptions) =>
        _subscriptions = subscriptions;

    public async Task HandleAsync(DomainEvents.UserDeleted e, CancellationToken ct = default)
    {
        foreach (var suscripcion in await _subscriptions.FindByUserIdAsync(e.UserId.ToString(), ct))
        {
            if (suscripcion.Status.IsFinal())
            {
                continue;
            }
            suscripcion.Cancel();
            await _subscriptions.SaveAsync(suscripcion, ct);
        }
    }
}
