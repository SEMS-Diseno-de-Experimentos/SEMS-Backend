using Sems.Api.Modules.Iam.Domain.Model;
using Sems.Api.Modules.Iam.Domain.Repositories;
using Sems.Api.Modules.Iam.Domain.Services;
using Sems.Api.Shared.Errors;

namespace Sems.Api.Modules.Iam.Application;

/// <summary>
/// Cambios que el usuario hace sobre su propio perfil.
/// </summary>
/// <remarks>
/// Esta aparte de la autenticacion a proposito: cambiar el nombre no toca
/// credenciales ni roles, y mezclarlo con el alta y el login haria pasar por
/// ese codigo una operacion que no necesita ninguna de sus comprobaciones.
/// </remarks>
public sealed class UserProfileService
{
    private readonly IUserRepository _users;
    private readonly IIamEventPublisher _events;

    public UserProfileService(IUserRepository users, IIamEventPublisher events)
    {
        _users = users;
        _events = events;
    }

    /// <summary>Guarda el nombre y el segmento del usuario indicado.</summary>
    public async Task<User> UpdateProfileAsync(Guid userId, string? fullName, string? segment,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId, ct)
                   ?? throw AppException.NotFound("user not found");

        user.UpdateProfile(fullName, UserSegmentExtensions.ToUserSegment(segment));
        return await _users.SaveAsync(user, ct);
    }

    /// <summary>Borra la cuenta del usuario indicado.</summary>
    /// <remarks>
    /// <para>No habia forma de darse de baja: quien queria irse tenia que
    /// pedirlo al equipo, y la ley de proteccion de datos personales (Ley 29733)
    /// le da derecho a que se cancelen sus datos.</para>
    ///
    /// <para>Se borra la fila, no se marca: un usuario "borrado" que sigue en la
    /// tabla conserva el correo y la contrasena. El evento avisa al resto de
    /// modulos y se entrega solo si el borrado confirma.</para>
    /// </remarks>
    public async Task DeleteAccountAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId, ct)
                   ?? throw AppException.NotFound("user not found");

        _events.PublishUserDeleted(user.UserId);
        await _users.DeleteAsync(user, ct);
    }
}
