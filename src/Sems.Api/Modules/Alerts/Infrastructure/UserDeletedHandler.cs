using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Alerts.Infrastructure;

/// <summary>Borra las preferencias de aviso de quien borra su cuenta.</summary>
public sealed class AlertsUserDeletedHandler : IDomainEventHandler<DomainEvents.UserDeleted>
{
    private readonly INotificationPreferenceRepository _preferences;

    public AlertsUserDeletedHandler(INotificationPreferenceRepository preferences) =>
        _preferences = preferences;

    public Task HandleAsync(DomainEvents.UserDeleted e, CancellationToken ct = default) =>
        _preferences.DeleteByUserIdAsync(e.UserId, ct);
}
