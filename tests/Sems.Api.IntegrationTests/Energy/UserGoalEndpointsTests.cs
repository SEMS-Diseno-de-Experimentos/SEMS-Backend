using System.Net;
using System.Text.Json;
using Sems.Api.TestSupport;

namespace Sems.Api.IntegrationTests.Energy;

/// <summary>
/// Metas de consumo: la mensual y la de cada equipo, guardadas en la cuenta.
/// </summary>
public class UserGoalEndpointsTests : IClassFixture<SemsApiFactory>
{
    private readonly SemsApiFactory _factory;

    public UserGoalEndpointsTests(SemsApiFactory factory) => _factory = factory;

    private static Dictionary<Guid, decimal> PorEquipo(JsonElement meta) =>
        meta.GetProperty("device_goals").EnumerateArray()
            .ToDictionary(d => d.Id("device_id"), d => d.Number("monthly_goal_kwh"));

    [Fact]
    public async Task PutGoals_WithDeviceGoals_AreReadBackFromAnotherSession()
    {
        var user = await _factory.CreateUserAsync();
        var camara = Guid.NewGuid();
        var horno = Guid.NewGuid();

        await (await user.Client.PutJsonAsync($"/api/v1/users/{user.UserId}/goals", new
        {
            monthly_goal_kwh = 1200,
            device_goals = new[]
            {
                new { device_id = camara, monthly_goal_kwh = 400 },
                new { device_id = horno, monthly_goal_kwh = 150 }
            }
        })).ExpectAsync(HttpStatusCode.OK);

        var meta = await (await user.Client.GetAsync($"/api/v1/users/{user.UserId}/goals"))
            .ExpectAsync(HttpStatusCode.OK);
        Assert.Equal(1200m, meta.Number("monthly_goal_kwh"));
        Assert.Equal(new Dictionary<Guid, decimal> { [camara] = 400m, [horno] = 150m },
            PorEquipo(meta));
    }

    [Fact]
    public async Task PutGoals_WithoutDeviceGoals_KeepsTheOnesAlreadySaved()
    {
        // Un cliente que solo conoce la meta total no debe borrar las de equipo.
        var user = await _factory.CreateUserAsync();
        var camara = Guid.NewGuid();
        await user.Client.PutJsonAsync($"/api/v1/users/{user.UserId}/goals", new
        {
            monthly_goal_kwh = 1200,
            device_goals = new[] { new { device_id = camara, monthly_goal_kwh = 400 } }
        });

        var meta = await (await user.Client.PutJsonAsync($"/api/v1/users/{user.UserId}/goals",
            new { monthly_goal_kwh = 900 })).ExpectAsync(HttpStatusCode.OK);

        Assert.Equal(900m, meta.Number("monthly_goal_kwh"));
        Assert.Equal(400m, PorEquipo(meta)[camara]);
    }

    [Fact]
    public async Task PutGoals_ZeroForADevice_RemovesItsGoal()
    {
        var user = await _factory.CreateUserAsync();
        var camara = Guid.NewGuid();
        await user.Client.PutJsonAsync($"/api/v1/users/{user.UserId}/goals", new
        {
            monthly_goal_kwh = 1200,
            device_goals = new[] { new { device_id = camara, monthly_goal_kwh = 400 } }
        });

        var meta = await (await user.Client.PutJsonAsync($"/api/v1/users/{user.UserId}/goals", new
        {
            monthly_goal_kwh = 1200,
            device_goals = new[] { new { device_id = camara, monthly_goal_kwh = 0 } }
        })).ExpectAsync(HttpStatusCode.OK);

        Assert.Empty(PorEquipo(meta));
    }

    [Fact]
    public async Task PutGoals_NegativeDeviceGoal_Returns400()
    {
        var user = await _factory.CreateUserAsync();

        var response = await user.Client.PutJsonAsync($"/api/v1/users/{user.UserId}/goals", new
        {
            monthly_goal_kwh = 1200,
            device_goals = new[] { new { device_id = Guid.NewGuid(), monthly_goal_kwh = -5 } }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
