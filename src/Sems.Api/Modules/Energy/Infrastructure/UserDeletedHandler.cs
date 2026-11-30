using Sems.Api.Modules.Energy.Domain.Repositories;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Energy.Infrastructure;

/// <summary>Borra las metas de consumo, que son de la persona y no del local.</summary>
public sealed class EnergyUserDeletedHandler : IDomainEventHandler<DomainEvents.UserDeleted>
{
    private readonly IUserGoalRepository _goals;

    public EnergyUserDeletedHandler(IUserGoalRepository goals) => _goals = goals;

    public Task HandleAsync(DomainEvents.UserDeleted e, CancellationToken ct = default) =>
        _goals.DeleteByUserIdAsync(e.UserId.ToString(), ct);
}
