using Microsoft.AspNetCore.Mvc;
using Sems.Api.Modules.Iam.Application;
using Sems.Api.Modules.Iam.Domain.Repositories;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Http;

namespace Sems.Api.Modules.Iam.Interfaces;

/// <summary>Details of the user the request token belongs to.</summary>
public sealed record UserResource(Guid UserId, string EmailAddress, List<string> Roles,
    string? FullName, string? Segment)
{
    public static UserResource From(Sems.Api.Modules.Iam.Domain.Model.User user) =>
        new(user.UserId, user.EmailAddress, new List<string> { user.Role.ToString() },
            user.FullName, user.Segment?.ToString());
}

/// <summary>
/// Consulta del usuario autenticado.
///
/// <para>El cliente conoce su identificador porque se lo devolvio el inicio de
/// sesion, pero ese dato caduca con el token y no sirve para saber si el papel
/// del usuario cambio despues. Este recurso resuelve la identidad desde el
/// token en cada peticion, que es la unica fuente en la que el cliente no
/// puede influir.</para>
/// </summary>
[ApiController]
[Route("api/v1/users")]
[Tags("Users")]
public sealed class UserController : ControllerBase
{
    private readonly IUserRepository _users;
    private readonly UserProfileService _profiles;
    private readonly AccountRecoveryService _recovery;

    public UserController(IUserRepository users, UserProfileService profiles,
        AccountRecoveryService recovery)
    {
        _users = users;
        _profiles = profiles;
        _recovery = recovery;
    }

    /// <summary>Returns the user who owns the token used to call.</summary>
    [HttpGet("me")]
    public async Task<UserResource> Me(CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(User.CallerId(), ct)
            ?? throw AppException.NotFound("user not found");
        return UserResource.From(user);
    }

    /// <summary>Updates the caller's own name and segment.</summary>
    /// <remarks>
    /// El usuario sale del token y no de la ruta: nadie puede renombrar a otro.
    /// </remarks>
    [HttpPut("me")]
    public async Task<UserResource> UpdateMe([FromBody] AuthResources.UpdateProfileRequest request,
        CancellationToken ct) =>
        UserResource.From(await _profiles.UpdateProfileAsync(User.CallerId(), request.FullName,
            request.Segment, ct));

    /// <summary>Changes the caller's password and returns a fresh session.</summary>
    /// <remarks>
    /// Las demas sesiones abiertas se cierran; el cliente reemplaza sus tokens
    /// por los que devuelve esta respuesta.
    /// </remarks>
    [HttpPut("me/password")]
    public async Task<AuthResources.LoginResponse> ChangePassword(
        [FromBody] AuthResources.ChangePasswordRequest request, CancellationToken ct) =>
        AuthResources.LoginResponse.From(await _recovery.ChangePasswordAsync(User.CallerId(),
            request.CurrentPassword, request.NewPassword, ct));

    /// <summary>Deletes the caller's own account.</summary>
    /// <remarks>
    /// Como en PUT /me, la cuenta sale del token: nadie puede borrar la de otro.
    /// El token sigue siendo valido hasta que caduca, pero ya no hay usuario
    /// detras ni token de refresco con que renovarlo.
    /// </remarks>
    [HttpDelete("me")]
    public async Task<IActionResult> DeleteMe(CancellationToken ct)
    {
        await _profiles.DeleteAccountAsync(User.CallerId(), ct);
        return NoContent();
    }
}
