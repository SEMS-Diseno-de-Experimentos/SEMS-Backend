using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;
using Sems.Api.Modules.Subscriptions.Domain.Services;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Subscriptions.Application;

/// <summary>Casos de uso del modulo de suscripciones.</summary>
public sealed class SubscriptionService
{
    private readonly IPlanRepository _plans;
    private readonly ISubscriptionRepository _subscriptions;
    private readonly SubscriptionManager _manager;
    private readonly IDomainEventBus _bus;

    public SubscriptionService(IPlanRepository plans, ISubscriptionRepository subscriptions,
        SubscriptionManager manager, IDomainEventBus bus)
    {
        _plans = plans;
        _subscriptions = subscriptions;
        _manager = manager;
        _bus = bus;
    }

    // ------------------------------------------------------------------ planes

    public Task<List<SubscriptionPlan>> ActivePlansAsync(CancellationToken ct = default) =>
        _plans.FindAllActiveAsync(ct);

    public async Task<SubscriptionPlan> PlanByIdAsync(Guid planId, CancellationToken ct = default) =>
        await _plans.FindByIdAsync(planId, ct) ?? throw AppException.NotFound("plan not found");

    // ----------------------------------------------------------- suscripciones

    public async Task<Subscription> SubscriptionByIdAsync(Guid subscriptionId,
        CancellationToken ct = default) =>
        await _subscriptions.FindByIdAsync(subscriptionId, ct)
        ?? throw AppException.NotFound("subscription not found");

    public Task<List<Subscription>> SubscriptionsByUserAsync(string userId,
        CancellationToken ct = default) => _subscriptions.FindByUserIdAsync(userId, ct);

    /// <summary>
    /// Abre la prueba gratis de una cuenta. Solo una vez, y solo en el plan de
    /// entrada.
    /// </summary>
    /// <remarks>
    /// Antes el endpoint creaba una suscripcion activa al plan que el cliente
    /// pidiera, sin cobrar: cualquiera podia darse Enterprise llamando a la API.
    /// Lo que se paga entra ahora por el checkout (<see cref="ActivatePaidAsync"/>).
    /// </remarks>
    public async Task<Subscription> StartTrialAsync(string userId, Guid planId,
        CancellationToken ct = default)
    {
        await PlanByIdAsync(planId, ct);
        var entrada = (await _plans.FindAllActiveAsync(ct)).OrderBy(p => p.Price).FirstOrDefault()
                      ?? throw AppException.NotFound("there are no plans to start a trial on");
        if (planId != entrada.PlanId)
        {
            throw AppException.Conflict(
                $"the free trial is on the {entrada.Name} plan; pay through checkout to start on another one");
        }
        if ((await _subscriptions.FindByUserIdAsync(userId, ct)).Count > 0)
        {
            throw AppException.Conflict("this account already used its free trial; choose a plan through checkout");
        }

        var subscription = Subscription.StartTrial(userId, planId);
        await PublishChangeAsync(subscription, ct);
        return await _subscriptions.SaveAsync(subscription, ct);
    }

    /// <summary>
    /// Aplica un plan pagado. Lo llama la confirmacion del cobro de Stripe.
    /// </summary>
    /// <remarks>
    /// Antes el plan lo cambiaba el navegador al volver de la pasarela, y el
    /// servidor no tenia como saber si el pago habia ocurrido. Ahora solo lo
    /// cambia el webhook firmado, que es el unico aviso fiable de cobro.
    /// </remarks>
    public async Task<Subscription> ActivatePaidAsync(string userId, Guid? subscriptionId,
        Guid planId, CancellationToken ct = default)
    {
        await PlanByIdAsync(planId, ct);
        var suscripciones = await _subscriptions.FindByUserIdAsync(userId, ct);
        var subscription = suscripciones.FirstOrDefault(s => s.SubscriptionId == subscriptionId)
                           ?? suscripciones.FirstOrDefault();
        if (subscription is null || subscription.Status == SubscriptionStatus.CANCELLED)
        {
            subscription = Subscription.Start(userId, planId, null);
        }
        else
        {
            subscription.ActivatePaid(planId);
        }
        await PublishChangeAsync(subscription, ct);
        return await _subscriptions.SaveAsync(subscription, ct);
    }

    public async Task<Subscription> CancelAsync(Guid subscriptionId, CancellationToken ct = default)
    {
        var subscription = await SubscriptionByIdAsync(subscriptionId, ct);
        _manager.EnsureCanCancel(subscription.Status);
        subscription.Cancel();
        await PublishChangeAsync(subscription, ct);
        return await _subscriptions.SaveAsync(subscription, ct);
    }

    public async Task<Subscription> ChangePlanAsync(Guid subscriptionId, Guid newPlanId,
        CancellationToken ct = default)
    {
        var subscription = await SubscriptionByIdAsync(subscriptionId, ct);
        _manager.EnsureCanChangePlan(subscription.Status);
        var nuevo = await PlanByIdAsync(newPlanId, ct);
        var actual = await PlanByIdAsync(subscription.PlanId, ct);

        // Sin pagar solo se baja de plan, y solo desde un plan pagado. Subir, o
        // salir de la prueba, pasa por el checkout: antes este endpoint dejaba
        // a cualquiera pasarse a Enterprise sin cobro.
        if (subscription.Status != SubscriptionStatus.ACTIVE || nuevo.Price > actual.Price)
        {
            throw AppException.Conflict(
                "to move to a higher plan or end the free trial, pay through checkout");
        }
        subscription.ChangePlan(newPlanId);
        await PublishChangeAsync(subscription, ct);
        return await _subscriptions.SaveAsync(subscription, ct);
    }

    /// <summary>Usado por el webhook de Stripe para reflejar el estado real del cobro.</summary>
    public async Task<Subscription> UpdateStatusFromStripeAsync(string stripeSubscriptionId,
        SubscriptionStatus status, CancellationToken ct = default)
    {
        var subscription = await _subscriptions.FindByStripeSubscriptionIdAsync(stripeSubscriptionId, ct)
                           ?? throw AppException.NotFound("subscription not found for stripe id");

        subscription.UpdateStatus(status);
        await PublishChangeAsync(subscription, ct);
        return await _subscriptions.SaveAsync(subscription, ct);
    }

    /// <summary>
    /// Avisa al resto del sistema del cambio de plan.
    ///
    /// <para>Antes viajaba por el topic <c>subscriptions.events</c>.</para>
    /// </summary>
    private async Task PublishChangeAsync(Subscription subscription, CancellationToken ct)
    {
        if (!Guid.TryParse(subscription.UserId, out var userGuid))
        {
            // El identificador no es un UUID: no se emite el evento, pero la
            // operacion de negocio no debe fallar por eso.
            return;
        }

        var plan = await _plans.FindByIdAsync(subscription.PlanId, ct);
        _bus.Publish(new DomainEvents.SubscriptionChanged(userGuid, subscription.SubscriptionId,
            plan?.Name ?? "unknown", subscription.Status.ToString()));
    }
}
