using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;
using Sems.Api.Modules.Subscriptions.Infrastructure;
using Xunit;

namespace Sems.Api.Tests.Subscriptions;

/// <summary>Cuentas que quedaron en un plan que ya no se vende.</summary>
public class RetiredPlanSubscriptionsTests
{
    [Fact]
    public async Task MoveToTrialAsync_ActiveSubscriptionOnARetiredPlan_StartsATrialOnTheEntryPlan()
    {
        var basico = SubscriptionPlan.Create("Básico", null, 29.90, "PEN", "monthly");
        var free = SubscriptionPlan.Create("Free", null, 0, "PEN", "monthly");
        free.Retire();
        var vieja = Subscription.Start("u", free.PlanId, null);
        var plans = Substitute.For<IPlanRepository>();
        plans.FindAllActiveAsync(Arg.Any<CancellationToken>()).Returns(new List<SubscriptionPlan> { basico });
        plans.FindAllAsync(Arg.Any<CancellationToken>()).Returns(new List<SubscriptionPlan> { free, basico });
        var subscriptions = Substitute.For<ISubscriptionRepository>();
        subscriptions.FindByPlanIdAsync(free.PlanId, Arg.Any<CancellationToken>())
            .Returns(new List<Subscription> { vieja });

        await new RetiredPlanSubscriptions(plans, subscriptions,
            NullLogger<RetiredPlanSubscriptions>.Instance).MoveToTrialAsync();

        Assert.Equal(SubscriptionStatus.TRIAL, vieja.Status);
        Assert.Equal(basico.PlanId, vieja.PlanId);
        await subscriptions.Received(1).SaveAsync(vieja, Arg.Any<CancellationToken>());
    }
}
