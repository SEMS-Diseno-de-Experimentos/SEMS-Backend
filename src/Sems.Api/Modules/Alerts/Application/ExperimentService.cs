using System.Globalization;
using System.Text;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Iam.Interfaces.Acl;
using Sems.Api.Shared.Analytics;
using Sems.Api.Shared.Errors;

namespace Sems.Api.Modules.Alerts.Application;

/// <summary>
/// Inscripcion al piloto, apertura de avisos y resultados de E1 y E2.
/// </summary>
public sealed class ExperimentService
{
    private readonly IDemandEpisodeRepository _episodes;
    private readonly IExperimentEnrollmentRepository _enrollments;
    private readonly IProductEventLog _events;

    public ExperimentService(IDemandEpisodeRepository episodes,
        IExperimentEnrollmentRepository enrollments, IProductEventLog events)
    {
        _episodes = episodes;
        _enrollments = enrollments;
        _events = events;
    }

    // ----------------------------------------------------------- inscripcion

    public async Task<ExperimentEnrollment?> EnrollmentOfAsync(Guid siteId,
        CancellationToken ct = default) => await _enrollments.FindBySiteAsync(siteId, ct);

    /// <summary>
    /// Inscribe el local. Exige consentimiento explicito: sin el, el brazo de
    /// control retendria avisos a alguien que no lo acepto.
    /// </summary>
    public async Task<ExperimentEnrollment> EnrollAsync(Guid siteId, Guid userId, bool consent,
        CancellationToken ct = default)
    {
        if (!consent)
        {
            throw AppException.Validation(
                "consent is required: part of the alerts for this site will be withheld during the pilot");
        }

        var inscripcion = await _enrollments.FindBySiteAsync(siteId, ct);
        if (inscripcion is null)
        {
            inscripcion = ExperimentEnrollment.Consent(siteId, userId);
        }
        else if (inscripcion.Active)
        {
            return inscripcion;
        }
        else
        {
            inscripcion.Renew(userId);
        }

        inscripcion = await _enrollments.SaveAsync(inscripcion, ct);
        await _events.RecordAsync(ProductEvents.ExperimentEnrolled, userId, siteId, ct: ct);
        return inscripcion;
    }

    public async Task WithdrawAsync(Guid siteId, Guid userId, CancellationToken ct = default)
    {
        var inscripcion = await _enrollments.FindBySiteAsync(siteId, ct);
        if (inscripcion is not { Active: true })
        {
            return;
        }
        inscripcion.Withdraw();
        await _enrollments.SaveAsync(inscripcion, ct);
        await _events.RecordAsync(ProductEvents.ExperimentWithdrawn, userId, siteId, ct: ct);
    }

    // --------------------------------------------------------------- apertura

    public async Task<DemandEpisode> EpisodeAsync(Guid episodeId, CancellationToken ct = default) =>
        await _episodes.FindByIdAsync(episodeId, ct)
        ?? throw AppException.NotFound("episode not found");

    /// <summary>
    /// Marca la primera apertura del aviso. Abrirlo otra vez no cambia nada:
    /// lo que se mide es cuanto tardo en verse la primera vez.
    /// </summary>
    public async Task MarkOpenedAsync(DemandEpisode episodio, Guid userId, string? channel,
        CancellationToken ct = default)
    {
        var segundos = episodio.AnotarApertura(DateTime.UtcNow);
        if (segundos is null)
        {
            return;
        }
        await _episodes.SaveAsync(episodio, ct);
        await _events.RecordAsync(ProductEvents.AlertOpened, userId, episodio.SiteId,
            new Dictionary<string, object?>
            {
                ["episode_id"] = episodio.EpisodeId,
                ["channel"] = string.IsNullOrWhiteSpace(channel) ? episodio.AlertChannel : channel,
                ["latency_seconds"] = segundos
            }, ct: ct);
    }

    // ------------------------------------------------------------- resultados

    public sealed record ArmResult(string Arm, int Episodes, int RecoveredOnTime, double Rate,
        double CiLow, double CiHigh, double? MedianMinutesToRecovery, int AlertsSent,
        int AlertsOpened);

    public sealed record Comparison(string Name, string Treatment, string Control,
        double MinimumEffect, int RequiredPerGroup, int TreatmentEpisodes, int ControlEpisodes,
        double Difference, double CiLow, double CiHigh, double Z, double PValueZ,
        double PValueFisher, bool Significant, bool ReachesSampleSize, bool Exploratory,
        string Reading);

    public sealed record SiteRow(Guid SiteId, int Control, int A, int B, int RecoveredOnTime);

    public sealed record ClusteringResult(int Sites, double MeanEpisodesPerSite, double? Icc,
        double DesignEffect, int RequiredPerGroupAdjusted);

    public sealed record Results(DateTime From, DateTime To, int EnrolledSites, int EpisodesTotal,
        int EpisodesInProgress, int EpisodesExcluded, List<ArmResult> Arms,
        List<Comparison> Comparisons, ClusteringResult Clustering, List<SiteRow> Sites);

    /// <summary>
    /// Resultados de E1 (aviso frente a silencio) y E2 (texto B frente a A).
    /// </summary>
    /// <remarks>
    /// <para>Un episodio entra al analisis cuando esta cerrado, o cuando ya paso
    /// su hora aunque no haya llegado la lectura que lo cierre: un medidor que
    /// deja de reportar no puede dejar episodios fuera para siempre. Los que
    /// siguen en curso se cuentan aparte.</para>
    ///
    /// <para>Los excluidos por el corte de seguridad no entran: un control que
    /// recibio aviso ya no es control.</para>
    /// </remarks>
    public async Task<Results> ResultsAsync(DateTime? from, DateTime? to,
        CancellationToken ct = default)
    {
        var desde = from ?? DateTime.UtcNow.AddDays(-90);
        var hasta = to ?? DateTime.UtcNow.AddMinutes(1);
        var ahora = DateTime.UtcNow;

        var todos = await _episodes.FindExperimentalAsync(desde, hasta, ct);
        var enCurso = todos.Count(e => e.IsOpen && !e.ExpiredAt(ahora));
        var excluidos = todos.Count(e => e.Excluded);
        var validos = todos.Where(e => !e.Excluded && (!e.IsOpen || e.ExpiredAt(ahora))).ToList();

        ArmResult Brazo(string nombre, IReadOnlyCollection<DemandEpisode> lista)
        {
            var exitos = lista.Count(e => e.RecoveredOnTime);
            var (bajo, alto) = ExperimentStatistics.Wilson(exitos, lista.Count);
            var tiempos = lista.Where(e => e.RecoveredOnTime && e.MinutesToRecovery is not null)
                .Select(e => e.MinutesToRecovery!.Value).OrderBy(t => t).ToList();
            return new ArmResult(nombre, lista.Count, exitos,
                lista.Count == 0 ? 0 : Math.Round((double)exitos / lista.Count, 4),
                Math.Round(bajo, 4), Math.Round(alto, 4), Mediana(tiempos),
                lista.Count(e => e.AlertSentAt is not null), lista.Count(e => e.AlertOpenedAt is not null));
        }

        var control = validos.Where(e => e.Arm == ExperimentArm.CONTROL).ToList();
        var a = validos.Where(e => e.Arm == ExperimentArm.A).ToList();
        var b = validos.Where(e => e.Arm == ExperimentArm.B).ToList();
        var conAviso = a.Concat(b).ToList();

        var brazos = new List<ArmResult>
        {
            Brazo("CONTROL", control), Brazo("A", a), Brazo("B", b), Brazo("A+B", conAviso)
        };

        var porLocal = validos.GroupBy(e => e.SiteId)
            .Select(g => new SiteRow(g.Key, g.Count(e => e.Arm == ExperimentArm.CONTROL),
                g.Count(e => e.Arm == ExperimentArm.A), g.Count(e => e.Arm == ExperimentArm.B),
                g.Count(e => e.RecoveredOnTime)))
            .OrderByDescending(s => s.Control + s.A + s.B)
            .ToList();

        var (icc, m, deff) = ExperimentStatistics.Clustering(
            porLocal.Select(s => (s.RecoveredOnTime, s.Control + s.A + s.B)).ToList());

        // Los efectos minimos y los tamanos son los del diseno (8.2.5): se fijan
        // antes de mirar los datos para no acomodarlos despues al resultado.
        var e1Requerido = ExperimentStatistics.RequiredPerGroup(0.15, 0.60);
        var e1 = Comparar("E1: alert vs no alert", "A+B", "CONTROL", conAviso, control, 0.30,
            (int)Math.Ceiling(e1Requerido * deff), exploratorio: false);
        var e2 = Comparar("E2: actionable text (B) vs measured value (A)", "B", "A", b, a, 0.20,
            (int)Math.Ceiling(ExperimentStatistics.RequiredPerGroup(0.40, 0.60) * deff),
            exploratorio: true);

        return new Results(desde, hasta, await _enrollments.CountActiveAsync(ct), todos.Count,
            enCurso, excluidos, brazos, new List<Comparison> { e1, e2 },
            new ClusteringResult(porLocal.Count, Math.Round(m, 2), icc is null ? null : Math.Round(icc.Value, 4),
                Math.Round(deff, 3), (int)Math.Ceiling(e1Requerido * deff)),
            porLocal);
    }

    private static Comparison Comparar(string nombre, string tratamiento, string control,
        IReadOnlyCollection<DemandEpisode> t, IReadOnlyCollection<DemandEpisode> c,
        double efectoMinimo, int requerido, bool exploratorio)
    {
        var kt = t.Count(e => e.RecoveredOnTime);
        var kc = c.Count(e => e.RecoveredOnTime);
        var (d, bajo, alto) = ExperimentStatistics.Difference(kt, t.Count, kc, c.Count);
        var (z, pz) = ExperimentStatistics.TwoProportionZ(kt, t.Count, kc, c.Count);
        var pf = ExperimentStatistics.FisherExact(kt, t.Count, kc, c.Count);
        var alcanza = t.Count >= requerido && c.Count >= requerido;
        // Se decide con Fisher: con estos tamanos es la prueba honesta.
        var significativo = t.Count > 0 && c.Count > 0 && pf < 0.05;

        string lectura;
        if (t.Count == 0 || c.Count == 0)
        {
            lectura = "No data yet in one of the groups.";
        }
        else if (!alcanza)
        {
            lectura = $"Sample not reached ({Math.Min(t.Count, c.Count)} of {requerido} episodes per group): "
                      + "the result is provisional and cannot confirm or reject the hypothesis yet.";
        }
        else if (significativo && d >= efectoMinimo)
        {
            lectura = "The hypothesis holds: the difference is significant and reaches the minimum effect.";
        }
        else if (significativo)
        {
            lectura = "The difference is significant but smaller than the minimum effect that makes it worth it.";
        }
        else
        {
            lectura = "No significant difference with the planned sample: the hypothesis is not supported.";
        }
        if (exploratorio)
        {
            lectura += " Exploratory by design (8.2.5): it guides the wording, it is not a conclusion.";
        }

        return new Comparison(nombre, tratamiento, control, efectoMinimo, requerido, t.Count, c.Count,
            Math.Round(d, 4), Math.Round(bajo, 4), Math.Round(alto, 4), Math.Round(z, 3),
            Math.Round(pz, 5), Math.Round(pf, 5), significativo, alcanza, exploratorio, lectura);
    }

    private static double? Mediana(IReadOnlyList<double> ordenados)
    {
        if (ordenados.Count == 0)
        {
            return null;
        }
        var medio = ordenados.Count / 2;
        return ordenados.Count % 2 == 1
            ? ordenados[medio]
            : Math.Round((ordenados[medio - 1] + ordenados[medio]) / 2, 2);
    }

    // ----------------------------------------------------------------- export

    /// <summary>
    /// Todos los episodios del piloto en CSV, para repetir el analisis fuera
    /// (seccion 8.4.1) y para aplicar exclusiones que el sistema no conoce,
    /// como un corte de luz o un cierre adelantado.
    /// </summary>
    public async Task<string> ExportCsvAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var episodios = await _episodes.FindExperimentalAsync(from ?? DateTime.UtcNow.AddDays(-90),
            to ?? DateTime.UtcNow.AddMinutes(1), ct);
        var inv = CultureInfo.InvariantCulture;
        string F(DateTime? d) => d?.ToString("yyyy-MM-ddTHH:mm:ssZ", inv) ?? "";
        string N(double? v) => v?.ToString("0.###", inv) ?? "";

        var csv = new StringBuilder();
        csv.AppendLine("episode_id,site_id,arm,started_at,threshold_kw,contracted_kw,start_kw,peak_kw,"
                       + "alert_sent_at,alert_opened_at,recovered_at,minutes_to_recovery,recovered_on_time,"
                       + "closed_at,excluded,exclusion_reason");
        foreach (var e in episodios)
        {
            csv.Append(e.EpisodeId).Append(',').Append(e.SiteId).Append(',').Append(e.Arm).Append(',')
                .Append(F(e.StartedAt)).Append(',').Append(N(e.ThresholdKw)).Append(',')
                .Append(N(e.ContractedKw)).Append(',').Append(N(e.StartKw)).Append(',')
                .Append(N(e.PeakKw)).Append(',').Append(F(e.AlertSentAt)).Append(',')
                .Append(F(e.AlertOpenedAt)).Append(',').Append(F(e.RecoveredAt)).Append(',')
                .Append(N(e.MinutesToRecovery)).Append(',').Append(e.RecoveredOnTime ? 1 : 0).Append(',')
                .Append(F(e.ClosedAt)).Append(',').Append(e.Excluded ? 1 : 0).Append(',')
                .Append(e.ExclusionReason ?? "").AppendLine();
        }
        return csv.ToString();
    }
}

/// <summary>
/// Quien puede ver los resultados del experimento.
/// </summary>
/// <remarks>
/// <para>No se usa el rol ADMIN: hoy cualquiera puede registrarse con el, asi
/// que no protege nada. La lista de correos vive en la configuracion del
/// servidor (<c>EXPERIMENT_ANALYST_EMAILS</c>), que solo el equipo puede
/// cambiar.</para>
///
/// <para>Sin lista configurada nadie es analista: es preferible un panel vacio
/// a uno abierto por olvido.</para>
/// </remarks>
public sealed class ExperimentAnalysts
{
    private readonly HashSet<string> _correos;
    private readonly IIamAcl _iam;

    public ExperimentAnalysts(IConfiguration configuration, IIamAcl iam)
    {
        _iam = iam;
        var lista = configuration["Experiments:AnalystEmails"]
                    ?? Environment.GetEnvironmentVariable("EXPERIMENT_ANALYST_EMAILS")
                    ?? string.Empty;
        _correos = lista.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToLowerInvariant())
            .ToHashSet();
    }

    public async Task<bool> IsAnalystAsync(Guid userId, CancellationToken ct = default)
    {
        if (_correos.Count == 0)
        {
            return false;
        }
        var correo = await _iam.EmailOfAsync(userId, ct);
        return correo is not null && _correos.Contains(correo.ToLowerInvariant());
    }
}
