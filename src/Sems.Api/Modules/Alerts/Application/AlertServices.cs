using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Alerts.Domain.Services;
using Sems.Api.Shared.Analytics;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Alerts.Application;

/// <summary>Casos de uso que modifican el estado del modulo de alertas.</summary>
public sealed class AlertCommandService
{
    private readonly IAlertRepository _alerts;
    private readonly IThresholdRepository _thresholds;
    private readonly IInactivityRuleRepository _rules;
    private readonly IDemandRuleRepository _demandRules;
    private readonly INotificationPreferenceRepository _preferences;
    private readonly IDomainEventBus _bus;
    private readonly DemandExperimentContext _experimento;

    public AlertCommandService(IAlertRepository alerts, IThresholdRepository thresholds,
        IInactivityRuleRepository rules, IDemandRuleRepository demandRules,
        INotificationPreferenceRepository preferences, IDomainEventBus bus,
        DemandExperimentContext experimento)
    {
        _alerts = alerts;
        _thresholds = thresholds;
        _rules = rules;
        _demandRules = demandRules;
        _preferences = preferences;
        _bus = bus;
        _experimento = experimento;
    }

    // ------------------------------------------------------ reglas de demanda

    public async Task<DemandRule> CreateDemandRuleAsync(Guid siteId, Guid userId, string? ruleName,
        double contractedPowerKw, double? warningPercent, bool? active,
        CancellationToken ct = default)
    {
        var regla = DemandRule.Create(siteId, userId, ruleName, contractedPowerKw, warningPercent,
            active);
        regla = await _demandRules.SaveAsync(regla, ct);
        await _experimento.Events.RecordAsync(ProductEvents.DemandRuleCreated, userId, siteId,
            new Dictionary<string, object?> { ["threshold_percent"] = regla.WarningPercent }, ct: ct);
        return regla;
    }

    public Task<List<DemandRule>> DemandRulesBySiteAsync(Guid siteId, CancellationToken ct = default) =>
        _demandRules.FindActiveBySiteIdAsync(siteId, ct);

    /// <summary>
    /// Evalua una demanda medida contra las reglas del local y levanta la alerta
    /// que corresponda.
    /// </summary>
    /// <remarks>
    /// <para>Se levanta una alerta por regla incumplida, no una por local: un
    /// local puede tener una regla estricta para el turno de noche y otra mas
    /// laxa para el dia.</para>
    ///
    /// <para>La severidad distingue los dos casos porque la accion del cliente
    /// es distinta: con WARNING todavia puede apagar algo y evitar el recargo;
    /// con EXCEEDED el cargo del mes ya esta hecho y lo unico util es que no se
    /// repita.</para>
    ///
    /// <para>Cada cruce del umbral abre un episodio (seccion 8.2.3). En los
    /// locales del piloto el episodio cae al azar en control, texto A o texto
    /// B; en el resto queda como NONE y se avisa como siempre.</para>
    /// </remarks>
    public Task<List<Alert>> EvaluateDemandAsync(Guid siteId, double demandaKw,
        CancellationToken ct = default) =>
        EvaluateDemandAsync(siteId, demandaKw, null, ct);

    public async Task<List<Alert>> EvaluateDemandAsync(Guid siteId, double demandaKw,
        DateTime? medidoEn, CancellationToken ct = default)
    {
        var levantadas = new List<Alert>();

        var ahora = DateTime.UtcNow;
        var momento = medidoEn ?? ahora;
        bool? enPiloto = null;
        SiteLoad? carga = null;

        foreach (var regla in await _demandRules.FindActiveBySiteIdAsync(siteId, ct))
        {
            var episodio = await SeguirEpisodioAsync(regla, demandaKw, momento, ct);

            var nivel = regla.Evaluar(demandaKw);
            if (nivel == DemandLevel.OK)
            {
                // El episodio termino: se limpia el silencio para que el
                // siguiente pico avise sin esperar media hora.
                regla.AnotarNormalidad();
                await _demandRules.SaveAsync(regla, ct);
                continue;
            }

            if (episodio is null)
            {
                enPiloto ??= await _experimento.Enrollments.FindBySiteAsync(siteId, ct)
                    is { Active: true };
                var brazo = ExperimentArm.NONE;
                if (enPiloto.Value)
                {
                    carga ??= await _experimento.Load.LoadAtAsync(siteId, momento, ct);
                    brazo = _experimento.Arms.Assign(carga.HasZonedMeters);
                }
                episodio = DemandEpisode.Open(regla, brazo, demandaKw, momento);
                await _experimento.Episodes.SaveAsync(episodio, ct);
                await RegistrarAsync(ProductEvents.ThresholdCrossed, episodio, momento, ct,
                    ("measured_kw", demandaKw), ("contracted_kw", regla.ContractedPowerKw),
                    ("arm", episodio.Arm.ToString()));
            }

            // Corte de seguridad: un control que pasa de lo contratado se avisa
            // igual, sin esperar el silencio, y sale del analisis.
            var corte = episodio.RequiereCorteDeSeguridad(demandaKw);
            if (corte)
            {
                episodio.Excluir(DemandEpisode.ExclusionPorSeguridad);
            }
            else if (episodio.SilencesAlerts)
            {
                if (!episodio.SuppressionRecorded)
                {
                    episodio.AnotarSupresion();
                    await RegistrarAsync(ProductEvents.AlertSuppressed, episodio, momento, ct,
                        ("reason", "experiment_control"));
                }
                await _experimento.Episodes.SaveAsync(episodio, ct);
                continue;
            }

            // Un medidor que reporta cada minuto evalua la regla cada minuto; sin
            // este freno, un local trabajando al 90% generaria una alerta por
            // lectura y el cliente dejaria de leerlas.
            if (!corte && !regla.MereceAviso(nivel, ahora))
            {
                await _experimento.Episodes.SaveAsync(episodio, ct);
                continue;
            }

            var accionable = episodio.Arm == ExperimentArm.B && !corte;
            if (accionable)
            {
                carga ??= await _experimento.Load.LoadAtAsync(siteId, momento, ct);
            }
            var (titulo, mensaje, severidad) = accionable
                ? DemandAlertText.Accionable(regla, nivel, demandaKw, carga!)
                : DemandAlertText.Actual(regla, nivel, demandaKw);

            var alerta = Alert.RaiseDemand(regla.UserId, regla.SiteId, titulo, mensaje, severidad,
                demandaKw, regla.ContractedPowerKw);
            var (tituloEs, mensajeEs) = accionable
                ? DemandAlertText.AccionableEs(regla, nivel, demandaKw, carga!)
                : DemandAlertText.ActualEs(regla, nivel, demandaKw);
            alerta.Traducir(tituloEs, mensajeEs);

            // Igual que el resto de alertas: el correo lo envia quien escucha
            // este evento. Sin el, la alerta se guardaba pero nadie se enteraba.
            // El episodio viaja para que el enlace del correo mida la apertura.
            _bus.Publish(new DomainEvents.AlertTriggered(regla.UserId, alerta.AlertId, "DEMAND",
                severidad, mensaje, episodio.EpisodeId));

            regla.AnotarAviso(nivel, ahora);
            await _demandRules.SaveAsync(regla, ct);

            var primerAviso = episodio.AlertSentAt is null;
            episodio.AnotarAviso(alerta.AlertId, momento, "email");
            await _experimento.Episodes.SaveAsync(episodio, ct);
            if (primerAviso)
            {
                await RegistrarAsync(ProductEvents.AlertSent, episodio, momento, ct,
                    ("channel", "email"), ("variant", accionable ? "B" : "A"),
                    ("arm", episodio.Arm.ToString()));
            }

            levantadas.Add(await _alerts.SaveAsync(alerta, ct));
        }

        return levantadas;
    }

    /// <summary>
    /// Pasa la lectura al episodio abierto de la regla. Devuelve el episodio si
    /// sigue abierto despues de la lectura, o null si no habia o se cerro.
    /// </summary>
    private async Task<DemandEpisode?> SeguirEpisodioAsync(DemandRule regla, double demandaKw,
        DateTime momento, CancellationToken ct)
    {
        var episodio = await _experimento.Episodes.FindOpenByRuleAsync(regla.DemandRuleId, ct);
        if (episodio is null)
        {
            return null;
        }

        // Si paso la hora sin dos lecturas bajas, el episodio se cierra a los 60
        // minutos y esta lectura, si sigue alta, abre uno nuevo.
        if (episodio.ExpiredAt(momento))
        {
            episodio.CerrarPorTiempo();
            await _experimento.Episodes.SaveAsync(episodio, ct);
            await RegistrarCierreAsync(episodio, ct);
            return null;
        }

        if (episodio.Registrar(demandaKw, momento))
        {
            await RegistrarAsync(ProductEvents.DemandRecovered, episodio, momento, ct,
                ("minutes_since_crossing",
                    Math.Round((episodio.RecoveredAt!.Value - episodio.StartedAt).TotalMinutes, 2)));
        }
        await _experimento.Episodes.SaveAsync(episodio, ct);

        if (episodio.IsOpen)
        {
            return episodio;
        }
        await RegistrarCierreAsync(episodio, ct);
        return null;
    }

    private Task RegistrarCierreAsync(DemandEpisode episodio, CancellationToken ct) =>
        RegistrarAsync(ProductEvents.EpisodeClosed, episodio, episodio.ClosedAt!.Value, ct,
            ("recovered", episodio.RecoveredOnTime), ("peak_kw", episodio.PeakKw),
            ("duration_minutes",
                Math.Round((episodio.ClosedAt!.Value - episodio.StartedAt).TotalMinutes, 2)));

    private Task RegistrarAsync(string nombre, DemandEpisode episodio, DateTime momento,
        CancellationToken ct, params (string Clave, object? Valor)[] propiedades)
    {
        var datos = new Dictionary<string, object?> { ["episode_id"] = episodio.EpisodeId };
        foreach (var (clave, valor) in propiedades)
        {
            datos[clave] = valor;
        }
        return _experimento.Events.RecordAsync(nombre, episodio.UserId, episodio.SiteId, datos,
            momento, ct);
    }

    public async Task<Alert> CreateAlertAsync(Guid userId, Guid? deviceId, Guid? thresholdId,
        Guid? inactivityRuleId, string? alertType, string? title, string? message, string? severity,
        string? status, DateTime? triggeredAt, CancellationToken ct = default,
        string? titleEs = null, string? messageEs = null)
    {
        var alert = Alert.Raise(userId, deviceId, thresholdId, inactivityRuleId, alertType, title,
            message, severity, status, triggeredAt);
        if (titleEs is not null && messageEs is not null)
        {
            alert.Traducir(titleEs, messageEs);
        }

        // El envio del correo lo dispara este evento, no una llamada directa:
        // asi la alerta se guarda aunque el servidor de correo este caido.
        _bus.Publish(new DomainEvents.AlertTriggered(userId, alert.AlertId, alertType ?? string.Empty,
            severity ?? string.Empty, message ?? string.Empty));

        return await _alerts.SaveAsync(alert, ct);
    }

    public async Task<Alert> UpdateStatusAsync(Guid alertId, string status, DateTime? resolvedAt,
        CancellationToken ct = default)
    {
        var alert = await _alerts.FindByIdAsync(alertId, ct)
                    ?? throw AppException.NotFound("alert not found");
        alert.UpdateStatus(status, resolvedAt);
        return await _alerts.SaveAsync(alert, ct);
    }

    public Task<AlertThreshold> CreateThresholdAsync(Guid userId, Guid? deviceId, string? name,
        string? metric, string? op, double value, bool? active, CancellationToken ct = default) =>
        _thresholds.SaveAsync(AlertThreshold.Create(userId, deviceId, name, metric,
            OperatorExtensions.ToOperator(op), value, active), ct);

    public Task<InactivityRule> CreateInactivityRuleAsync(Guid userId, Guid? deviceId,
        string? ruleName, int maxInactiveMinutes, bool active, CancellationToken ct = default)
    {
        if (maxInactiveMinutes <= 0)
        {
            throw AppException.Validation("max_inactive_minutes must be greater than zero");
        }
        return _rules.SaveAsync(InactivityRule.Create(userId, deviceId, ruleName,
            maxInactiveMinutes, active), ct);
    }

    /// <summary>Repetir el canal actualiza la preferencia en vez de duplicarla.</summary>
    public async Task<NotificationPreference> CreatePreferenceAsync(Guid userId, string channel,
        bool enabled, string? minSeverity, DateTime? quietStart, DateTime? quietEnd,
        CancellationToken ct = default)
    {
        var existing = await _preferences.FindByUserIdAndChannelAsync(userId, channel, ct);
        if (existing is not null)
        {
            existing.Update(enabled, minSeverity, quietStart, quietEnd);
            return await _preferences.SaveAsync(existing, ct);
        }

        return await _preferences.SaveAsync(NotificationPreference.Create(userId, channel, enabled,
            minSeverity, quietStart, quietEnd), ct);
    }
}

/// <summary>Consultas del modulo de alertas.</summary>
public sealed class AlertQueryService
{
    private readonly IAlertRepository _alerts;
    private readonly IThresholdRepository _thresholds;
    private readonly IInactivityRuleRepository _rules;
    private readonly INotificationPreferenceRepository _preferences;

    public AlertQueryService(IAlertRepository alerts, IThresholdRepository thresholds,
        IInactivityRuleRepository rules, INotificationPreferenceRepository preferences)
    {
        _alerts = alerts;
        _thresholds = thresholds;
        _rules = rules;
        _preferences = preferences;
    }

    public Task<List<Alert>> AllAlertsAsync(CancellationToken ct = default) =>
        _alerts.FindAllAsync(ct);

    public async Task<Alert> AlertByIdAsync(Guid alertId, CancellationToken ct = default) =>
        await _alerts.FindByIdAsync(alertId, ct) ?? throw AppException.NotFound("alert not found");

    public Task<List<Alert>> AlertsByUserAsync(Guid userId, CancellationToken ct = default) =>
        _alerts.FindByUserIdAsync(userId, ct);

    public Task<List<AlertThreshold>> ThresholdsByUserAsync(Guid userId, CancellationToken ct = default) =>
        _thresholds.FindByUserIdAsync(userId, ct);

    public Task<List<InactivityRule>> RulesByUserAsync(Guid userId, CancellationToken ct = default) =>
        _rules.FindByUserIdAsync(userId, ct);

    public Task<List<NotificationPreference>> PreferencesByUserAsync(Guid userId,
        CancellationToken ct = default) => _preferences.FindByUserIdAsync(userId, ct);
}
