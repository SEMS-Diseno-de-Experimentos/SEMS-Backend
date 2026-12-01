using Sems.Api.Shared.Errors;

namespace Sems.Api.Modules.Subscriptions.Domain.Model;

/// <summary>Estados posibles de una suscripcion.</summary>
public enum SubscriptionStatus
{
    ACTIVE,
    INACTIVE,
    CANCELLED,
    PENDING_RENEWAL,
    EXPIRED,

    /// <summary>Prueba gratis: rige hasta <c>EndDate</c> sin haber pagado.</summary>
    TRIAL
}

public static class SubscriptionStatusExtensions
{
    public static SubscriptionStatus ToSubscriptionStatus(string? value) =>
        Enum.TryParse<SubscriptionStatus>(value?.Trim(), ignoreCase: true, out var s)
        && Enum.IsDefined(s)
            ? s
            : throw AppException.Validation("invalid subscription status");

    /// <summary>Una suscripcion cancelada o vencida ya no admite cambios.</summary>
    public static bool IsFinal(this SubscriptionStatus status) =>
        status is SubscriptionStatus.CANCELLED or SubscriptionStatus.EXPIRED;
}

/// <summary>
/// Caracteristica incluida en un plan.
///
/// <para>El valor es texto libre para poder expresar tanto interruptores
/// (<c>"enabled"</c>) como limites numericos (<c>"3"</c>), que es como el
/// frontend decide cuantos dispositivos permite cada plan.</para>
/// </summary>
public class PlanFeature
{
    public const string StripePriceIdCode = "STRIPE_PRICE_ID";

    public Guid FeatureId { get; private set; }
    public Guid PlanId { get; private set; }
    public string? FeatureCode { get; private set; }
    public string? FeatureName { get; private set; }
    public string? FeatureValue { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private PlanFeature()
    {
    }

    public static PlanFeature Create(Guid planId, string? code, string? name, string? value) => new()
    {
        FeatureId = Guid.NewGuid(),
        PlanId = planId,
        FeatureCode = code,
        FeatureName = name,
        FeatureValue = value,
        CreatedAt = DateTime.UtcNow
    };
}

/// <summary>Plan comercial al que un usuario puede suscribirse.</summary>
public class SubscriptionPlan
{
    public Guid PlanId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public double Price { get; private set; }
    public string Currency { get; private set; } = "PEN";
    public string BillingPeriod { get; private set; } = "monthly";
    public bool Active { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>Relacion de navegacion: EF Core carga las caracteristicas con el plan.</summary>
    public List<PlanFeature> PlanFeatures { get; private set; } = new();

    private SubscriptionPlan()
    {
    }

    public static SubscriptionPlan Create(string name, string? description, double price,
        string? currency, string? billingPeriod) => new()
    {
        PlanId = Guid.NewGuid(),
        Name = name,
        Description = description,
        Price = price,
        Currency = string.IsNullOrWhiteSpace(currency) ? "PEN" : currency,
        BillingPeriod = string.IsNullOrWhiteSpace(billingPeriod) ? "monthly" : billingPeriod,
        Active = true,
        CreatedAt = DateTime.UtcNow,
        PlanFeatures = new List<PlanFeature>()
    };

    public void AddFeature(string? code, string? name, string? value) =>
        PlanFeatures.Add(PlanFeature.Create(PlanId, code, name, value));

    /// <summary>
    /// Pone el plan en los terminos del catalogo vigente. Devuelve si cambio algo.
    /// </summary>
    /// <remarks>
    /// El precio de Stripe no forma parte del catalogo sino del entorno: se
    /// conserva el que el plan ya tuviera, salvo que el catalogo traiga otro.
    /// </remarks>
    public bool ApplyCatalog(string? description, double price, string currency,
        string billingPeriod, IReadOnlyList<(string Code, string Name, string Value)> features)
    {
        static bool EsStripe(string? code) =>
            string.Equals(code, PlanFeature.StripePriceIdCode, StringComparison.OrdinalIgnoreCase);

        var actuales = PlanFeatures.Where(f => !EsStripe(f.FeatureCode))
            .Select(f => (f.FeatureCode ?? "", f.FeatureName ?? "", f.FeatureValue ?? ""))
            .OrderBy(f => f.Item1).ToList();
        var nuevas = features.Where(f => !EsStripe(f.Code))
            .Select(f => (f.Code, f.Name, f.Value)).OrderBy(f => f.Code).ToList();
        var stripeNuevo = features.FirstOrDefault(f => EsStripe(f.Code));
        var stripeCambia = stripeNuevo.Code is not null && stripeNuevo.Value != StripePriceId();

        var cambia = Description != description || Price != price || Currency != currency
                     || BillingPeriod != billingPeriod || !Active || stripeCambia
                     || !actuales.SequenceEqual(nuevas);
        if (!cambia)
        {
            return false;
        }

        Description = description;
        Price = price;
        Currency = currency;
        BillingPeriod = billingPeriod;
        Active = true;
        PlanFeatures.RemoveAll(f => !EsStripe(f.FeatureCode) || stripeCambia);
        foreach (var (code, name, value) in features)
        {
            if (!EsStripe(code) || stripeCambia)
            {
                AddFeature(code, name, value);
            }
        }
        return true;
    }

    /// <summary>
    /// Saca el plan del catalogo. Quien ya lo tiene lo conserva; nadie nuevo puede
    /// elegirlo.
    /// </summary>
    public void Retire() => Active = false;

    /// <summary>Identificador del precio en Stripe, si el plan esta enlazado.</summary>
    public string? StripePriceId() => PlanFeatures
        .FirstOrDefault(f => string.Equals(f.FeatureCode, PlanFeature.StripePriceIdCode,
            StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(f.FeatureValue))
        ?.FeatureValue;
}

/// <summary>
/// Suscripcion de un usuario a un plan.
///
/// <para><c>EndDate</c> y <c>StripeSubscriptionId</c> son opcionales: el primero
/// solo se llena al cancelar o vencer, y el segundo queda nulo cuando la
/// suscripcion no esta enlazada a Stripe.</para>
/// </summary>
public class Subscription
{
    public Guid SubscriptionId { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public Guid PlanId { get; private set; }
    public SubscriptionStatus Status { get; private set; }
    public DateTime StartDate { get; private set; }
    public DateTime? EndDate { get; private set; }
    public string? StripeSubscriptionId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private Subscription()
    {
    }

    /// <summary>Dias de prueba gratis con que arranca toda cuenta nueva.</summary>
    public const int TrialDays = 30;

    /// <summary>
    /// Suscripcion de prueba: el plan rige gratis hasta la fecha de fin.
    /// </summary>
    /// <remarks>
    /// La pantalla de registro prometia "30 dias de prueba gratis" y el backend
    /// no tenia prueba: toda cuenta quedaba con el plan de entrada activo para
    /// siempre, sin pagar. Ahora la prueba tiene fecha de fin y, al vencer, la
    /// cuenta sigue viendo sus datos pero no puede dar de alta locales,
    /// medidores ni equipos hasta elegir un plan.
    /// </remarks>
    public static Subscription StartTrial(string userId, Guid planId, int days = TrialDays)
    {
        var now = DateTime.UtcNow;
        return new Subscription
        {
            SubscriptionId = Guid.NewGuid(),
            UserId = userId,
            PlanId = planId,
            Status = SubscriptionStatus.TRIAL,
            StartDate = now,
            EndDate = now.AddDays(days),
            CreatedAt = now
        };
    }

    /// <summary>La prueba ya termino y nadie pago.</summary>
    public bool TrialEnded(DateTime now) =>
        Status == SubscriptionStatus.TRIAL && EndDate is { } fin && fin <= now;

    /// <summary>Si el plan rige ahora: pagado, o en prueba todavia vigente.</summary>
    public bool IsInForce(DateTime now) =>
        Status == SubscriptionStatus.ACTIVE
        || (Status == SubscriptionStatus.TRIAL && !TrialEnded(now));

    /// <summary>
    /// Estado que se publica: una prueba vencida se informa como EXPIRED aunque
    /// en la base siga como TRIAL, porque vence por el paso del tiempo y no por
    /// una escritura.
    /// </summary>
    public SubscriptionStatus EffectiveStatus(DateTime now) =>
        TrialEnded(now) ? SubscriptionStatus.EXPIRED : Status;

    /// <summary>
    /// Pasa a un plan pagado. Lo llama la confirmacion del cobro, no el cliente.
    /// </summary>
    /// <remarks>
    /// El periodo arranca hoy: la renovacion se cuenta desde el pago, no desde
    /// que se creo la cuenta.
    /// </remarks>
    public void ActivatePaid(Guid planId)
    {
        PlanId = planId;
        Status = SubscriptionStatus.ACTIVE;
        StartDate = DateTime.UtcNow;
        EndDate = null;
    }

    /// <summary>Pone la suscripcion en prueba sobre otro plan.</summary>
    public void MoveToTrial(Guid planId, int days = TrialDays)
    {
        PlanId = planId;
        Status = SubscriptionStatus.TRIAL;
        StartDate = DateTime.UtcNow;
        EndDate = StartDate.AddDays(days);
    }

    public static Subscription Start(string userId, Guid planId, string? stripeSubscriptionId)
    {
        var now = DateTime.UtcNow;
        return new Subscription
        {
            SubscriptionId = Guid.NewGuid(),
            UserId = userId,
            PlanId = planId,
            Status = SubscriptionStatus.ACTIVE,
            StartDate = now,
            StripeSubscriptionId = stripeSubscriptionId,
            CreatedAt = now
        };
    }

    public void Cancel()
    {
        Status = SubscriptionStatus.CANCELLED;
        EndDate = DateTime.UtcNow;
    }

    public void ChangePlan(Guid newPlanId) => PlanId = newPlanId;

    public void UpdateStatus(SubscriptionStatus next) => Status = next;

    public void LinkToStripe(string stripeSubscriptionId) =>
        StripeSubscriptionId = stripeSubscriptionId;
}
