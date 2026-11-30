using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Sems.Api.Modules.Energy.Domain.Model;

namespace Sems.Api.Modules.Energy.Interfaces;

/// <summary>
/// Contrato JSON del modulo de energia.
///
/// <para><b>Importante:</b> el servicio original estaba escrito en FastAPI y
/// serializaba en snake_case (<c>user_id</c>, <c>power_watts</c>,
/// <c>meter_serial</c>...). C# usa camelCase por convencion, asi que cada campo
/// declara su nombre real con <c>[JsonPropertyName]</c>. Sin eso el frontend
/// dejaria de encontrar los campos y las pantallas saldrian vacias.</para>
///
/// <para>Se hace campo por campo a proposito: asi el contrato queda escrito en
/// el propio recurso y no depende de una convencion global que alguien pueda
/// cambiar sin darse cuenta.</para>
/// </summary>
public static class EnergyResources
{
    // ------------------------------------------------------------- peticiones

    public sealed record RegisterMeterRequest(
        [property: JsonPropertyName("user_id")]
        [Required(ErrorMessage = "is required")] string UserId,
        // El local es obligatorio: la tarifa, la potencia contratada y el
        // recibo son del suministro, no de quien da de alta el aparato.
        [property: JsonPropertyName("site_id")]
        [Required(ErrorMessage = "is required")] Guid SiteId,
        // La zona no: al abrir un local puede que aun no esten definidas.
        [property: JsonPropertyName("zone_id")] Guid? ZoneId,
        [property: JsonPropertyName("meter_serial")]
        [Required(ErrorMessage = "is required")] string MeterSerial,
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("brand")] string? Brand,
        [property: JsonPropertyName("location")] string? Location,
        [property: JsonPropertyName("firmware_version")] string? FirmwareVersion,
        [property: JsonPropertyName("max_power_watts")] double? MaxPowerWatts);

    public sealed record CreateReadingRequest(
        [property: JsonPropertyName("user_id")]
        [Required(ErrorMessage = "is required")] string UserId,
        [property: JsonPropertyName("meter_id")]
        [Required(ErrorMessage = "is required")] string MeterId,
        [property: JsonPropertyName("device_id")] string? DeviceId,
        [property: JsonPropertyName("power_watts")] double PowerWatts,
        [property: JsonPropertyName("voltage")] double Voltage,
        [property: JsonPropertyName("current")] double Current,
        [property: JsonPropertyName("frequency")] double Frequency,
        [property: JsonPropertyName("energy_kwh")] double EnergyKwh,
        [property: JsonPropertyName("timestamp")] DateTime? Timestamp,
        [property: JsonPropertyName("reading_type")] string? ReadingType,
        [property: JsonPropertyName("phase")] string? Phase);

    public sealed record SetGoalRequest(
        [property: JsonPropertyName("monthly_goal_kwh")] double MonthlyGoalKwh,
        [property: JsonPropertyName("device_goals")] List<DeviceGoalResource>? DeviceGoals = null);

    public sealed record DeviceGoalResource(
        [property: JsonPropertyName("device_id")] Guid DeviceId,
        [property: JsonPropertyName("monthly_goal_kwh")] double MonthlyGoalKwh);

    // -------------------------------------------------------------- respuestas

    public sealed record ReassignMeterZoneRequest(
        [property: JsonPropertyName("zone_id")] Guid? ZoneId);

    public sealed record MeterResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("user_id")] string UserId,
        [property: JsonPropertyName("site_id")] string SiteId,
        [property: JsonPropertyName("zone_id")] string? ZoneId,
        [property: JsonPropertyName("meter_serial")] string MeterSerial,
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("brand")] string? Brand,
        [property: JsonPropertyName("location")] string? Location,
        [property: JsonPropertyName("status")] MeterStatus Status,
        [property: JsonPropertyName("firmware_version")] string FirmwareVersion,
        [property: JsonPropertyName("max_power_watts")] double MaxPowerWatts,
        [property: JsonPropertyName("registered_at")] DateTime RegisteredAt,
        [property: JsonPropertyName("last_seen_at")] DateTime? LastSeenAt,
        [property: JsonPropertyName("updated_at")] DateTime UpdatedAt)
    {
        public static MeterResponse From(EnergyMeter m) => new(
            m.Id.ToString(), m.UserId, m.SiteId.ToString(), m.ZoneId?.ToString(), m.MeterSerial,
            m.Model, m.Brand, m.Location, m.Status,
            m.FirmwareVersion, m.MaxPowerWatts, m.RegisteredAt, m.LastSeenAt, m.UpdatedAt);
    }

    public sealed record ReadingResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("user_id")] string UserId,
        [property: JsonPropertyName("meter_id")] string MeterId,
        [property: JsonPropertyName("device_id")] string? DeviceId,
        [property: JsonPropertyName("power_watts")] double PowerWatts,
        [property: JsonPropertyName("voltage")] double Voltage,
        [property: JsonPropertyName("current")] double Current,
        [property: JsonPropertyName("frequency")] double Frequency,
        [property: JsonPropertyName("energy_kwh")] double EnergyKwh,
        [property: JsonPropertyName("timestamp")] DateTime Timestamp,
        [property: JsonPropertyName("reading_type")] string ReadingType,
        [property: JsonPropertyName("phase")] string Phase,
        [property: JsonPropertyName("created_at")] DateTime CreatedAt,
        // Lo que costo la energia de esta lectura, con la tarifa del local y la
        // franja en que se midio. Viaja ausente, y no en cero, cuando el local
        // no tiene tarifa reconocida: cero es un importe y esto es "no se sabe".
        [property: JsonPropertyName("estimated_cost")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        decimal? EstimatedCost = null)
    {
        public static ReadingResponse From(EnergyReading r, decimal? estimatedCost = null) => new(
            r.Id.ToString(), r.UserId, r.MeterId, r.DeviceId, r.PowerWatts, r.Voltage, r.Current,
            r.Frequency, r.EnergyKwh, r.Timestamp, r.ReadingType, r.Phase, r.CreatedAt,
            estimatedCost);
    }

    public sealed record ConsumptionResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("user_id")] string UserId,
        [property: JsonPropertyName("device_id")] string DeviceId,
        [property: JsonPropertyName("device_name")] string? DeviceName,
        [property: JsonPropertyName("meter_id")] string? MeterId,
        [property: JsonPropertyName("total_kwh")] double TotalKwh,
        [property: JsonPropertyName("cost_estimate_soles")] double CostEstimateSoles,
        [property: JsonPropertyName("period_start")] DateTime PeriodStart,
        [property: JsonPropertyName("period_end")] DateTime PeriodEnd,
        [property: JsonPropertyName("peak_power_watts")] double PeakPowerWatts,
        [property: JsonPropertyName("average_power_watts")] double AveragePowerWatts,
        [property: JsonPropertyName("reading_count")] int ReadingCount,
        [property: JsonPropertyName("created_at")] DateTime CreatedAt,
        [property: JsonPropertyName("updated_at")] DateTime UpdatedAt)
    {
        public static ConsumptionResponse From(DeviceConsumption c) => new(
            c.Id.ToString(), c.UserId, c.DeviceId, c.DeviceName, c.MeterId, c.TotalKwh,
            c.CostEstimateSoles, c.PeriodStart, c.PeriodEnd, c.PeakPowerWatts,
            c.AveragePowerWatts, c.ReadingCount, c.CreatedAt, c.UpdatedAt);
    }

    public sealed record AlertResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("user_id")] string UserId,
        [property: JsonPropertyName("device_id")] string? DeviceId,
        [property: JsonPropertyName("meter_id")] string? MeterId,
        [property: JsonPropertyName("alert_type")] AlertType AlertType,
        [property: JsonPropertyName("severity")] AlertSeverity Severity,
        [property: JsonPropertyName("threshold_value")] double ThresholdValue,
        [property: JsonPropertyName("actual_value")] double ActualValue,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("is_read")] bool IsRead,
        [property: JsonPropertyName("is_resolved")] bool IsResolved,
        [property: JsonPropertyName("created_at")] DateTime CreatedAt,
        [property: JsonPropertyName("resolved_at")] DateTime? ResolvedAt)
    {
        public static AlertResponse From(ConsumptionAlert a) => new(
            a.Id.ToString(), a.UserId, a.DeviceId, a.MeterId, a.AlertType, a.Severity,
            a.ThresholdValue, a.ActualValue, a.Message, a.IsRead, a.IsResolved, a.CreatedAt,
            a.ResolvedAt);
    }

    public sealed record PricingResponse(
        [property: JsonPropertyName("provider")] string Provider,
        [property: JsonPropertyName("price_per_kwh")] double PricePerKwh,
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("timestamp")] DateTime Timestamp)
    {
        public static PricingResponse From(EnergyPrice p) =>
            new(p.Provider, p.PricePerKwh, p.Currency, p.Timestamp);
    }

    /// <summary>Commercial tariff: prices per time band and power charges.</summary>
    public sealed record TariffResponse(
        [property: JsonPropertyName("provider")] string Provider,
        [property: JsonPropertyName("tariff_category")] string TariffCategory,
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("energy_peak_per_kwh")] decimal EnergyPeakPerKwh,
        [property: JsonPropertyName("energy_off_peak_per_kwh")] decimal EnergyOffPeakPerKwh,
        [property: JsonPropertyName("power_per_kw_month")] decimal PowerPerKwMonth,
        [property: JsonPropertyName("excess_power_per_kw_month")] decimal ExcessPowerPerKwMonth,
        [property: JsonPropertyName("fixed_charge")] decimal FixedCharge,
        [property: JsonPropertyName("igv")] decimal Igv,
        // Solo la franja, sin texto alrededor. Antes venia como
        // "18:00-23:00 every day": una frase en ingles dentro de un campo de
        // datos, que el cliente pintaba tal cual y remataba con su propio
        // "todos los dias", de modo que la pantalla decia las dos cosas, en dos
        // idiomas. La frecuencia va aparte, como bandera, y cada cliente la
        // redacta en su idioma.
        [property: JsonPropertyName("peak_hours")] string PeakHours,
        [property: JsonPropertyName("peak_every_day")] bool PeakEveryDay,
        [property: JsonPropertyName("in_peak_now")] bool InPeakNow,
        [property: JsonPropertyName("timestamp")] DateTime Timestamp)
    {
        public static TariffResponse From(CommercialTariff t) => new(
            t.Provider, t.TariffCategory, t.Currency, t.EnergiaPuntaPorKwh,
            t.EnergiaFueraDePuntaPorKwh, t.PotenciaPorKwMes, t.ExcesoDePotenciaPorKwMes,
            t.CargoFijoMensual, t.Igv,
            $"{HorarioPunta.HoraInicio:00}:00-{HorarioPunta.HoraFin:00}:00",
            // Todos los dias: el pliego solo excluye los domingos a solicitud
            // del cliente, y esa exclusion es de cada suministro, no de la
            // tarifa, asi que la tarifa por si sola no excluye ninguno.
            true,
            HorarioPunta.EsHoraPunta(DateTime.UtcNow), t.Timestamp);
    }

    public sealed record EstimateBillRequest(
        [property: JsonPropertyName("tariff_category")]
        [Required(ErrorMessage = "is required")] string TariffCategory,
        [property: JsonPropertyName("contracted_power_kw")]
        [Required(ErrorMessage = "is required")] decimal ContractedPowerKw,
        [property: JsonPropertyName("kwh_peak")] decimal KwhPeak,
        [property: JsonPropertyName("kwh_off_peak")] decimal KwhOffPeak,
        [property: JsonPropertyName("max_demand_kw")] decimal MaxDemandKw);

    /// <summary>Breakdown of a site's estimated bill.</summary>
    public sealed record BillEstimateResponse(
        [property: JsonPropertyName("kwh_peak")] decimal KwhPeak,
        [property: JsonPropertyName("kwh_off_peak")] decimal KwhOffPeak,
        [property: JsonPropertyName("max_demand_kw")] decimal MaxDemandKw,
        [property: JsonPropertyName("contracted_power_kw")] decimal ContractedPowerKw,
        [property: JsonPropertyName("excess_power_kw")] decimal ExcessPowerKw,
        [property: JsonPropertyName("has_power_excess")] bool HasPowerExcess,
        [property: JsonPropertyName("energy_cost")] decimal EnergyCost,
        [property: JsonPropertyName("power_cost")] decimal PowerCost,
        [property: JsonPropertyName("power_share_pct")] decimal PowerSharePct,
        [property: JsonPropertyName("fixed_charge")] decimal FixedCharge,
        [property: JsonPropertyName("subtotal")] decimal Subtotal,
        [property: JsonPropertyName("igv")] decimal Igv,
        [property: JsonPropertyName("total")] decimal Total,
        [property: JsonPropertyName("currency")] string Currency)
    {
        public static BillEstimateResponse From(BillBreakdown b) => new(
            b.KwhPunta, b.KwhFueraDePunta, b.DemandaMaximaKw, b.PotenciaContratadaKw,
            b.ExcesoDePotenciaKw, b.HayExcesoDePotencia, b.CostoEnergia, b.CostoPotencia,
            b.PesoDeLaPotencia, b.CargoFijo, b.Subtotal, b.Igv, b.Total, b.Currency);
    }

    public sealed record GoalResponse(
        [property: JsonPropertyName("user_id")] string UserId,
        [property: JsonPropertyName("monthly_goal_kwh")] double MonthlyGoalKwh,
        [property: JsonPropertyName("updated_at")] DateTime UpdatedAt,
        [property: JsonPropertyName("device_goals")] List<DeviceGoalResource> DeviceGoals)
    {
        public static GoalResponse From(UserGoal g) => new(
            g.UserId, g.MonthlyGoalKwh, g.UpdatedAt,
            g.DeviceGoals.Select(d => new DeviceGoalResource(d.DeviceId, d.MonthlyGoalKwh)).ToList());
    }
}
