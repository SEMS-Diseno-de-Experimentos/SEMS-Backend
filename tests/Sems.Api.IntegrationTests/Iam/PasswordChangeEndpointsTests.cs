using System.Net;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Iam;

/// <summary>
/// Cambio de contrasena con la sesion iniciada, por <c>PUT /api/v1/users/me/password</c>.
/// </summary>
public class PasswordChangeEndpointsTests : IClassFixture<SemsApiFactory>
{
    private const string Route = "/api/v1/users/me/password";
    private const string NewPassword = "Otra-Clave-2026";

    private readonly SemsApiFactory _factory;

    public PasswordChangeEndpointsTests(SemsApiFactory factory) => _factory = factory;

    [Fact]
    public async Task ChangePassword_RightCurrentPassword_OnlyTheNewOneSignsIn()
    {
        var user = await _factory.CreateUserAsync();
        var anonimo = _factory.CreateClient();

        var body = await (await user.Client.PutJsonAsync(Route,
                new { currentPassword = user.Password, newPassword = NewPassword }))
            .ExpectAsync(HttpStatusCode.OK);

        Assert.False(string.IsNullOrWhiteSpace(body.Text("token")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.PostJsonAsync("/api/v1/auth/login",
            new { emailAddress = user.Email, password = user.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonimo.PostJsonAsync("/api/v1/auth/login",
            new { emailAddress = user.Email, password = NewPassword })).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_ClosesOtherSessionsButKeepsTheNewOne()
    {
        var user = await _factory.CreateUserAsync();
        var anonimo = _factory.CreateClient();

        var body = await (await user.Client.PutJsonAsync(Route,
                new { currentPassword = user.Password, newPassword = NewPassword }))
            .ExpectAsync(HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.PostJsonAsync("/api/v1/auth/refresh",
            new { refreshToken = user.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonimo.PostJsonAsync("/api/v1/auth/refresh",
            new { refreshToken = body.Text("refreshToken") })).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_Returns400AndKeepsTheOldOne()
    {
        var user = await _factory.CreateUserAsync();

        var response = await user.Client.PutJsonAsync(Route,
            new { currentPassword = "no-es-la-clave", newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().PostJsonAsync("/api/v1/auth/login",
            new { emailAddress = user.Email, password = user.Password })).StatusCode);
    }

    [Theory]
    [InlineData("corta")]
    [InlineData(null)]
    public async Task ChangePassword_InvalidNewPassword_Returns400(string? nueva)
    {
        var user = await _factory.CreateUserAsync();

        var response = await user.Client.PutJsonAsync(Route,
            new { currentPassword = user.Password, newPassword = nueva });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_SameAsCurrent_Returns400()
    {
        var user = await _factory.CreateUserAsync();

        var response = await user.Client.PutJsonAsync(Route,
            new { currentPassword = user.Password, newPassword = user.Password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WithoutToken_Returns401()
    {
        var response = await _factory.CreateClient().PutJsonAsync(Route,
            new { currentPassword = "cualquiera1", newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
