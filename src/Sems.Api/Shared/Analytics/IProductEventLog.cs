namespace Sems.Api.Shared.Analytics;

/// <summary>
/// Registro de eventos de producto del plan de seguimiento (seccion 8.2.8).
/// </summary>
/// <remarks>
/// <para>Es compartido porque los eventos nacen en todos los modulos: el
/// registro en IAM, el local en organizaciones, el episodio en alertas. Que
/// cada uno escriba en su propia tabla obligaria a unir cinco tablas para
/// armar un embudo.</para>
///
/// <para>Las propiedades llevan identificadores opacos, nunca el correo ni el
/// nombre de la persona: es una condicion del plan, no una preferencia.</para>
/// </remarks>
public interface IProductEventLog
{
    Task RecordAsync(string name, Guid? userId, Guid? siteId,
        IReadOnlyDictionary<string, object?>? properties = null, DateTime? occurredAt = null,
        CancellationToken ct = default);
}

/// <summary>Nombres de los eventos, en pasado y con el sujeto primero.</summary>
public static class ProductEvents
{
    public const string AccountRegistered = "account_registered";
    public const string DemandRuleCreated = "demand_rule_created";
    public const string ThresholdCrossed = "threshold_crossed";
    public const string AlertSuppressed = "alert_suppressed";
    public const string AlertSent = "alert_sent";
    public const string AlertOpened = "alert_opened";
    public const string DemandRecovered = "demand_recovered";
    public const string EpisodeClosed = "episode_closed";
    public const string ExperimentEnrolled = "experiment_enrolled";
    public const string ExperimentWithdrawn = "experiment_withdrawn";
    public const string SubscriptionChanged = "subscription_changed";

    // Los que dispara el navegador. Son los unicos que el endpoint publico
    // acepta: los que deciden el experimento salen solo del servidor, para que
    // un bloqueador o una pestana cerrada no puedan hacerlos desaparecer.
    public const string ZoneBreakdownViewed = "zone_breakdown_viewed";
    public const string BillEstimateViewed = "bill_estimate_viewed";
    public const string SiteComparisonViewed = "site_comparison_viewed";
    public const string InsightViewed = "insight_viewed";

    public static readonly IReadOnlySet<string> FromClient = new HashSet<string>
    {
        ZoneBreakdownViewed, BillEstimateViewed, SiteComparisonViewed, InsightViewed
    };
}
