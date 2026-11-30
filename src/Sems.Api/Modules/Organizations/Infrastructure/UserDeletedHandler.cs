using Sems.Api.Modules.Organizations.Domain.Repositories;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Organizations.Infrastructure;

/// <summary>
/// Revoca el acceso de quien borra su cuenta a todas sus organizaciones.
/// </summary>
/// <remarks>
/// La organizacion, sus locales y sus datos se quedan: pueden tener otros
/// miembros. Si quien se va era el unico administrador, la organizacion queda
/// sin administrador activo y se comporta como sin plan, igual que si se le
/// hubiera revocado el acceso.
/// </remarks>
public sealed class OrganizationsUserDeletedHandler : IDomainEventHandler<DomainEvents.UserDeleted>
{
    private readonly IMembershipRepository _memberships;

    public OrganizationsUserDeletedHandler(IMembershipRepository memberships) =>
        _memberships = memberships;

    public async Task HandleAsync(DomainEvents.UserDeleted e, CancellationToken ct = default)
    {
        foreach (var membresia in await _memberships.FindByUserIdAsync(e.UserId, ct))
        {
            membresia.Revoke();
            await _memberships.SaveAsync(membresia, ct);
        }
    }
}
