using System.Net;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Iam;

/// <summary>
/// Baja de la propia cuenta, de la peticion a lo que queda en cada modulo.
/// </summary>
public class AccountDeletionEndpointsTests : IClassFixture<SemsApiFactory>
{
    private readonly SemsApiFactory _factory;

    public AccountDeletionEndpointsTests(SemsApiFactory factory) => _factory = factory;

    [Fact]
    public async Task DeleteMe_ThenTheCredentialsNoLongerWork()
    {
        var user = await _factory.CreateUserAsync();
        var anonimo = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.NoContent,
            (await user.Client.DeleteAsync("/api/v1/users/me")).StatusCode);

        var login = await anonimo.PostJsonAsync("/api/v1/auth/login",
            new { emailAddress = user.Email, password = user.Password });
        var refresh = await anonimo.PostJsonAsync("/api/v1/auth/refresh",
            new { refreshToken = user.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task DeleteMe_TheSameEmailCanSignUpAgain()
    {
        var user = await _factory.CreateUserAsync();
        await user.Client.DeleteAsync("/api/v1/users/me");

        var alta = await _factory.CreateClient().PostJsonAsync("/api/v1/auth/register",
            new { emailAddress = user.Email, password = user.Password });

        Assert.Equal(HttpStatusCode.OK, alta.StatusCode);
    }

    [Fact]
    public async Task DeleteMe_CancelsTheSubscriptionAndRevokesTheMemberships()
    {
        var user = await _factory.CreateUserAsync();
        await user.Client.CreateSiteForAsync(user.UserId);

        await user.Client.DeleteAsync("/api/v1/users/me");

        // El token sigue firmado hasta que caduca: sirve para mirar lo que quedo.
        var suscripcion = Assert.Single((await (await user.Client.GetAsync(
            $"/api/v1/subscriptions/users/{user.UserId}")).ExpectAsync(HttpStatusCode.OK))
            .EnumerateArray());
        Assert.Equal("CANCELLED", suscripcion.Text("Status"));

        var organizaciones = await (await user.Client.GetAsync(
            $"/api/v1/users/{user.UserId}/organizations")).ExpectAsync(HttpStatusCode.OK);
        Assert.Empty(organizaciones.EnumerateArray());
    }

    [Fact]
    public async Task DeleteMe_WithoutAToken_Returns401()
    {
        var response = await _factory.CreateClient().DeleteAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
