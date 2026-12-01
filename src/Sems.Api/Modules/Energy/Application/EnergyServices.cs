using Sems.Api.Modules.Energy.Domain.Model;
using Sems.Api.Modules.Energy.Domain.Repositories;
using Sems.Api.Modules.Energy.Domain.Services;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Energy.Application;

/// <summary>Casos de uso que modifican el estado del modulo de energia.</summary>
public sealed class EnergyCommandService
{
    private readonly IEnergyMeterRepository _meters;
    private readonly IEnergyReadingRepository _readings;
    private readonly IConsumptionAlertRepository _alerts;
    private readonly IUserGoalRepository _goals;
    private readonly IEnergyPricingProvider _pricing;
    private readonly ISiteCatalog _sites;
    private readonly IMeterAllowance? _cupos;
    private readonly IDomainEventBus _bus;

    public EnergyCommandService(IEnergyMeterRepository meters, IEnergyReadingRepository readings,
        IConsumptionAlertRepository alerts, IUserGoalRepository goals, IEnergyPricingProvider pricing,
        ISiteCatalog sites, IDomainEventBus bus, IMeterAllowance? cupos = null)
    {
        _meters = meters;
        _readings = readings;
        _alerts = alerts;
        _goals = goals;
        _pricing = pricing;
        _sites = sites;
        _cupos = cupos;
        _bus = bus;
    }

    /// <summary>
    /// Comprueba que al local le queda cupo de medidores en su plan.
    /// </summary>
    /// <remarks>
    /// <para>Se cuentan solo los vigentes: un medidor dado de baja ya no ocupa
    /// sitio, que es justo lo que promete US23.</para>
    ///
    /// <para>Sin adaptador de cupos, o sin plan detras del local, no se
    /// bloquea nada. Es el mismo criterio que con los locales: quien esta
    /// probando el producto tiene que poder instalar su primer medidor.</para>
    /// </remarks>
    private async Task RequireMeterAllowanceAsync(Guid siteId, CancellationToken ct)
    {
        if (_cupos is null)
        {
            return;
        }

        var cupo = await _cupos.MeterAllowanceOfSiteAsync(siteId, ct);
        if (cupo is null)
        {
            return;
        }

        var instalados = (await _meters.FindBySiteIdAsync(siteId, ct))
            .Count(m => m.Status != MeterStatus.inactive);
        if (instalados >= cupo.MetersIncluded)
        {
            throw AppException.Conflict(
                $"the {cupo.PlanName} plan includes {cupo.MetersIncluded} meter(s) per site; "
                + "change the plan to register another one");
        }
    }

    /// <summary>
    /// Comprueba que el local existe y esta vigente antes de colgarle nada.
    /// </summary>
    /// <remarks>
    /// Un local que no existe es un 404 y uno archivado es un 409: son dos
    /// situaciones distintas y el cliente actua distinto ante cada una.
    /// </remarks>
    private async Task RequireActiveSiteAsync(Guid siteId, CancellationToken ct)
    {
        if (!await _sites.SiteExistsAsync(siteId, ct))
        {
            throw AppException.NotFound($"site '{siteId}' not found");
        }
        if (!await _sites.SiteIsActiveAsync(siteId, ct))
        {
            throw AppException.Conflict("the site is not active");
        }
    }

    /// <summary>La zona, si se indica, tiene que ser de ese mismo local.</summary>
    private async Task RequireZoneOfSiteAsync(Guid? zoneId, Guid siteId, CancellationToken ct)
    {
        if (zoneId is null)
        {
            return;
        }
        if (!await _sites.ZoneBelongsToSiteAsync(zoneId.Value, siteId, ct))
        {
            // Sin esta comprobacion se podria colgar un medidor de la zona de
            // otro establecimiento, y su consumo quedaria atribuido al area
            // equivocada, que es justo el dato por el que el cliente paga.
            throw AppException.Validation(
                $"zone '{zoneId}' does not belong to that site");
        }
    }

    /// <summary>Vincular dos veces el mismo numero de serie es un conflicto.</summary>
    public async Task<EnergyMeter> RegisterMeterAsync(string? userId, Guid siteId, Guid? zoneId,
        string? meterSerial, string? model, string? brand, string? location,
        string? firmwareVersion, double? maxPowerWatts, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(meterSerial)
            && await _meters.FindBySerialAsync(meterSerial.Trim(), ct) is not null)
        {
            throw AppException.Conflict($"Meter '{meterSerial}' is already registered");
        }

        if (siteId == Guid.Empty)
        {
            throw AppException.Validation("site_id is required");
        }
        await RequireActiveSiteAsync(siteId, ct);
        await RequireZoneOfSiteAsync(zoneId, siteId, ct);
        await RequireMeterAllowanceAsync(siteId, ct);

        return await _meters.SaveAsync(EnergyMeter.Register(userId, siteId, zoneId, meterSerial,
            model, brand, location, firmwareVersion, maxPowerWatts), ct);
    }

    /// <summary>Traslada un medidor a otra zona del mismo local (US22).</summary>
    public async Task<EnergyMeter> ReassignMeterZoneAsync(Guid meterId, Guid? zoneId,
        CancellationToken ct = default)
    {
        var meter = await _meters.FindByIdAsync(meterId, ct)
                    ?? throw AppException.NotFound($"Meter '{meterId}' not found");
        await RequireZoneOfSiteAsync(zoneId, meter.SiteId, ct);
        meter.ReassignZone(zoneId);
        return await _meters.SaveAsync(meter, ct);
    }

    public async Task<EnergyMeter> DeactivateMeterAsync(Guid meterId, CancellationToken ct = default)
    {
        var meter = await _meters.FindByIdAsync(meterId, ct)
                    ?? throw AppException.NotFound($"Meter '{meterId}' not found");
        meter.Deactivate();
        return await _meters.SaveAsync(meter, ct);
    }

    /// <summary>
    /// Registra una lectura y avisa al resto del sistema.
    ///
    /// <para>El evento <c>ReadingProcessed</c> es el que consumen analytics para
    /// rankings y proyecciones, y alerts para evaluar umbrales. Antes viajaba
    /// por el topic <c>energy.events</c>.</para>
    /// </summary>
    public async Task<EnergyReading> RecordReadingAsync(string? userId, string? meterId,
        string? deviceId, double powerWatts, double voltage, double current, double frequency,
        double energyKwh, DateTime? timestamp, string? readingType, string? phase,
        CancellationToken ct = default)
    {
        var measurement = new PowerReading(powerWatts, voltage, current, frequency, energyKwh);
        var reading = EnergyReading.Record(userId, meterId, deviceId, measurement, timestamp,
            readingType, phase);

        // El medidor se busca antes de publicar porque el evento viaja con el
        // local al que pertenece: sin eso, alerts tendria que preguntarselo a
        // energia para poder evaluar la demanda.
        EnergyMeter? meter = null;
        if (Guid.TryParse(meterId, out var meterGuid))
        {
            meter = await _meters.FindByIdAsync(meterGuid, ct);
        }

        if (Guid.TryParse(userId, out var userGuid))
        {
            _bus.Publish(new DomainEvents.ReadingProcessed(userGuid,
                Guid.TryParse(deviceId, out var d) ? d : null,
                Guid.TryParse(meterId, out var m) ? m : null,
                (decimal)energyKwh, reading.Timestamp,
                meter is { SiteId: var sitio } && sitio != Guid.Empty ? sitio : null,
                powerWatts > 0 ? powerWatts / 1000d : null));
        }

        var saved = await _readings.SaveAsync(reading, ct);

        // El medidor deja constancia de que sigue vivo.
        if (meter is not null)
        {
            meter.UpdateLastSeen();
            await _meters.SaveAsync(meter, ct);
        }

        return saved;
    }

    public async Task<ConsumptionAlert> RaiseAlertAsync(string userId, string? deviceId,
        string? meterId, AlertType type, AlertSeverity severity, double thresholdValue,
        double actualValue, string? message, CancellationToken ct = default)
    {
        var alert = ConsumptionAlert.Raise(userId, deviceId, meterId, type, severity,
            thresholdValue, actualValue, message);

        if (Guid.TryParse(userId, out var userGuid))
        {
            _bus.Publish(new DomainEvents.AlertTriggered(userGuid, alert.Id, type.ToString(),
                severity.ToString(), message ?? string.Empty));
        }

        return await _alerts.SaveAsync(alert, ct);
    }

    public async Task<ConsumptionAlert> MarkAlertReadAsync(Guid alertId, CancellationToken ct = default)
    {
        var alert = await RequireAlertAsync(alertId, ct);
        alert.MarkAsRead();
        return await _alerts.SaveAsync(alert, ct);
    }

    public async Task<ConsumptionAlert> ResolveAlertAsync(Guid alertId, CancellationToken ct = default)
    {
        var alert = await RequireAlertAsync(alertId, ct);
        alert.Resolve();
        return await _alerts.SaveAsync(alert, ct);
    }

    public EnergyPrice CurrentPrice() => _pricing.CurrentPrice();

    /// <summary>Tarifa comercial vigente para una categoria del pliego.</summary>
    public CommercialTariff CurrentTariff(string? tariffCategory) =>
        _pricing.CurrentTariff(TariffCategories.Normalize(tariffCategory));

    /// <summary>
    /// Estima la factura del mes de un local a partir de su consumo por franja
    /// y de la demanda maxima registrada.
    /// </summary>
    /// <remarks>
    /// El local aporta la categoria tarifaria y la potencia contratada; energia
    /// no los guarda ni los consulta, para no depender del modulo de
    /// organizaciones. Es quien llama el que los trae.
    /// </remarks>
    public BillBreakdown EstimateBill(string? tariffCategory, decimal kwhPunta,
        decimal kwhFueraDePunta, decimal demandaMaximaKw, decimal potenciaContratadaKw)
    {
        if (kwhPunta < 0 || kwhFueraDePunta < 0 || demandaMaximaKw < 0)
        {
            throw AppException.Validation("consumption and demand cannot be negative");
        }
        if (potenciaContratadaKw <= 0)
        {
            throw AppException.Validation("contracted_power_kw must be greater than zero");
        }

        return _pricing.CurrentTariff(TariffCategories.Normalize(tariffCategory))
            .Calcular(kwhPunta, kwhFueraDePunta, demandaMaximaKw, potenciaContratadaKw);
    }

    private async Task<ConsumptionAlert> RequireAlertAsync(Guid alertId, CancellationToken ct) =>
        await _alerts.FindByIdAsync(alertId, ct)
        ?? throw AppException.NotFound($"Alert '{alertId}' not found");

    public async Task<UserGoal> SetUserGoalAsync(string userId, double monthlyGoalKwh,
        CancellationToken ct = default) =>
        await SetUserGoalAsync(userId, monthlyGoalKwh, null, ct);

    /// <summary>
    /// Guarda la meta mensual y, si vienen, las metas por equipo.
    /// </summary>
    /// <remarks>
    /// Sin lista de equipos se conservan las que hubiera: asi un cliente que solo
    /// conoce la meta total no borra las que otro guardo.
    /// </remarks>
    public async Task<UserGoal> SetUserGoalAsync(string userId, double monthlyGoalKwh,
        IEnumerable<(Guid DeviceId, double MonthlyGoalKwh)>? deviceGoals,
        CancellationToken ct = default)
    {
        if (monthlyGoalKwh < 0)
            throw AppException.Validation("Goal cannot be negative");
            
        var goal = await _goals.FindByUserIdAsync(userId, ct);
        if (goal == null)
        {
            goal = UserGoal.Create(userId, monthlyGoalKwh);
        }
        else
        {
            goal.UpdateGoal(monthlyGoalKwh);
        }
        if (deviceGoals is not null)
        {
            goal.ReplaceDeviceGoals(deviceGoals);
        }
        return await _goals.SaveAsync(goal, ct);
    }
}

/// <summary>Casos de uso de solo lectura del modulo de energia.</summary>
public sealed class EnergyQueryService
{
    private readonly IEnergyMeterRepository _meters;
    private readonly IEnergyReadingRepository _readings;
    private readonly IDeviceConsumptionRepository _consumptions;
    private readonly IConsumptionAlertRepository _alerts;
    private readonly IUserGoalRepository _goals;
    private readonly IEnergyPricingProvider _pricing;
    private readonly ISiteCatalog _sites;

    public EnergyQueryService(IEnergyMeterRepository meters, IEnergyReadingRepository readings,
        IDeviceConsumptionRepository consumptions, IConsumptionAlertRepository alerts,
        IUserGoalRepository goals, IEnergyPricingProvider pricing, ISiteCatalog sites)
    {
        _meters = meters;
        _readings = readings;
        _consumptions = consumptions;
        _alerts = alerts;
        _goals = goals;
        _pricing = pricing;
        _sites = sites;
    }

    /// <summary>Una lectura y lo que costo su energia, si se pudo valorizar.</summary>
    public sealed record ReadingWithCost(EnergyReading Reading, decimal? EstimatedCost);

    /// <summary>
    /// Pone precio a cada lectura con la tarifa del local de su medidor.
    /// </summary>
    /// <remarks>
    /// <para>Solo energia: la franja horaria del instante medido decide si el
    /// kWh va a precio de punta o de fuera de punta. El cargo por potencia no
    /// entra aqui porque no es de una lectura sino del mes entero, y repartirlo
    /// entre lecturas daria un numero que no significa nada.</para>
    ///
    /// <para>Se consulta un medidor por medidor distinto y un local por local
    /// distinto, no uno por lectura: doscientas lecturas de una tienda son un
    /// medidor y un local. Sin medidor, sin local o sin tarifa reconocida el
    /// coste queda en null y la lectura se muestra igual, con sus kWh.</para>
    /// </remarks>
    public async Task<List<ReadingWithCost>> WithCostAsync(IReadOnlyList<EnergyReading> lecturas,
        CancellationToken ct = default)
    {
        if (lecturas.Count == 0)
        {
            return new List<ReadingWithCost>();
        }

        var medidores = new Dictionary<string, EnergyMeter?>();
        foreach (var meterId in lecturas.Select(l => l.MeterId).Distinct())
        {
            medidores[meterId] = Guid.TryParse(meterId, out var id)
                ? await _meters.FindByIdAsync(id, ct)
                : null;
        }

        var locales = new Dictionary<Guid, ISiteCatalog.SiteSummary?>();
        foreach (var siteId in medidores.Values
                     .Where(m => m is not null && m.SiteId != Guid.Empty)
                     .Select(m => m!.SiteId)
                     .Distinct())
        {
            locales[siteId] = await _sites.SiteSummaryAsync(siteId, ct);
        }

        var tarifas = new Dictionary<Guid, CommercialTariff?>();
        foreach (var (siteId, local) in locales)
        {
            tarifas[siteId] = _pricing.TariffOrNull(local?.TariffCategory);
        }

        return lecturas.Select(lectura =>
        {
            var medidor = medidores.GetValueOrDefault(lectura.MeterId);
            if (medidor is null
                || !locales.TryGetValue(medidor.SiteId, out var local) || local is null
                || !tarifas.TryGetValue(medidor.SiteId, out var tarifa) || tarifa is null)
            {
                return new ReadingWithCost(lectura, null);
            }

            var kwh = (decimal)lectura.EnergyKwh;
            var esPunta = HorarioPunta.FranjaDe(lectura.Timestamp, local.ExcludesSundaysFromPeak)
                          == FranjaHoraria.PUNTA;
            var coste = esPunta
                ? tarifa.CostoDeEnergia(kwh, 0m)
                : tarifa.CostoDeEnergia(0m, kwh);

            return new ReadingWithCost(lectura, Math.Round(coste, 2));
        }).ToList();
    }

    public async Task<EnergyMeter> MeterByIdAsync(Guid meterId, CancellationToken ct = default) =>
        await _meters.FindByIdAsync(meterId, ct)
        ?? throw AppException.NotFound($"Meter '{meterId}' not found");

    /// <summary>Medidores instalados en un local: la cobertura de medicion (US20).</summary>
    public Task<List<EnergyMeter>> MetersBySiteAsync(Guid siteId, CancellationToken ct = default) =>
        _meters.FindBySiteIdAsync(siteId, ct);

    /// <summary>Medidores de una zona concreta del local (US21).</summary>
    public Task<List<EnergyMeter>> MetersByZoneAsync(Guid zoneId, CancellationToken ct = default) =>
        _meters.FindByZoneIdAsync(zoneId, ct);

    public Task<List<EnergyMeter>> MetersByUserAsync(string userId, CancellationToken ct = default) =>
        _meters.FindByUserIdAsync(userId, ct);

    public async Task<EnergyReading> ReadingByIdAsync(Guid readingId, CancellationToken ct = default) =>
        await _readings.FindByIdAsync(readingId, ct)
        ?? throw AppException.NotFound($"Reading '{readingId}' not found");

    public Task<List<EnergyReading>> ReadingsByUserAsync(string userId, int limit,
        CancellationToken ct = default) => _readings.FindByUserIdAsync(userId, limit, ct);

    public Task<List<EnergyReading>> ReadingsByDeviceAsync(string deviceId, int limit, int skip,
        CancellationToken ct = default) => _readings.FindByDeviceIdAsync(deviceId, limit, skip, ct);

    public Task<List<EnergyReading>> ReadingsByRangeAsync(string userId, DateTime from, DateTime to,
        CancellationToken ct = default) => _readings.FindByRangeAsync(userId, from, to, ct);

    public async Task<EnergyReading> LatestByMeterAsync(string meterId, CancellationToken ct = default) =>
        await _readings.FindLatestByMeterAsync(meterId, ct)
        ?? throw AppException.NotFound($"No readings for meter '{meterId}'");

    public async Task<EnergyReading> LatestByDeviceAsync(string deviceId, CancellationToken ct = default) =>
        await _readings.FindLatestByDeviceAsync(deviceId, ct)
        ?? throw AppException.NotFound($"No readings found for device '{deviceId}'");

    public async Task<DeviceConsumption> ConsumptionByIdAsync(Guid id, CancellationToken ct = default) =>
        await _consumptions.FindByIdAsync(id, ct)
        ?? throw AppException.NotFound($"Consumption '{id}' not found");

    public Task<List<DeviceConsumption>> ConsumptionsByUserAsync(string userId,
        CancellationToken ct = default) => _consumptions.FindByUserIdAsync(userId, ct);

    public Task<List<DeviceConsumption>> TopConsumersByUserAsync(string userId, int limit,
        CancellationToken ct = default) => _consumptions.FindTopByUserIdAsync(userId, limit, ct);

    public async Task<ConsumptionAlert> AlertByIdAsync(Guid alertId, CancellationToken ct = default) =>
        await _alerts.FindByIdAsync(alertId, ct)
        ?? throw AppException.NotFound($"Alert '{alertId}' not found");

    public Task<List<ConsumptionAlert>> AlertsByUserAsync(string userId, CancellationToken ct = default) =>
        _alerts.FindByUserIdAsync(userId, ct);

    public Task<List<ConsumptionAlert>> UnreadAlertsByUserAsync(string userId,
        CancellationToken ct = default) => _alerts.FindUnreadByUserIdAsync(userId, ct);

    public async Task<UserGoal> GoalByUserAsync(string userId, CancellationToken ct = default)
    {
        var goal = await _goals.FindByUserIdAsync(userId, ct);
        return goal ?? UserGoal.Create(userId, 0); // Default to 0
    }
}
