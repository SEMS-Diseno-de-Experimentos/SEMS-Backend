using Sems.Api.Modules.Subscriptions.Domain.Model;
using Sems.Api.Modules.Subscriptions.Domain.Repositories;

namespace Sems.Api.Modules.Subscriptions.Infrastructure;

/// <summary>
/// Mantiene los planes de la base iguales al catalogo que vende el producto.
///
/// <para>Se ejecuta en cada arranque. Es idempotente: reiniciar la aplicacion no
/// duplica nada ni escribe si la base ya coincide.</para>
///
/// <para>El limite de dispositivos vive como caracteristica del plan
/// (<c>LINKED_DEVICES_LIMIT</c>) y no en el codigo: asi se puede cambiar sin
/// volver a desplegar.</para>
/// </summary>
public sealed class PlanSeeder
{
    private readonly IPlanRepository _plans;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PlanSeeder> _logger;

    public PlanSeeder(IPlanRepository plans, IConfiguration configuration, ILogger<PlanSeeder> logger)
    {
        _plans = plans;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>Planes que vende el producto, con su precio y lo que incluyen.</summary>
    /// <remarks>
    /// Los planes se miden en LOCALES, no en dispositivos. En el segmento
    /// anterior el limite de dispositivos tenia sentido: una vivienda tiene unos
    /// pocos. Un supermercado tiene decenas de medidores en un solo local, asi
    /// que lo que de verdad escala con el tamano del cliente es cuantos locales
    /// gestiona.
    /// </remarks>
    private IReadOnlyList<PlanDelCatalogo> Catalogo() => new[]
    {
        new PlanDelCatalogo("Básico", "Un local, con lo esencial para empezar a medir", 29.90,
            Con(Stripe("Stripe:Price:Basico", "STRIPE_PRICE_BASICO", "STRIPE_PRICE_FREE"),
                ("BASIC_DASHBOARD", "Dashboard de consumo por local", "enabled"),
                ("CONSUMPTION_ALERTS", "Alertas de consumo", "enabled"),
                ("SITES_LIMIT", "Locales incluidos", "1"),
                ("DEVICES_PER_SITE_LIMIT", "Medidores por local", "10"))),
        new PlanDelCatalogo("Pro", "Para pequeñas cadenas, con control de demanda", 79.90,
            Con(Stripe("Stripe:Price:Pro", "STRIPE_PRICE_PRO_PLAN", "STRIPE_PRICE_PLUS"),
                ("BASIC_INCLUDED", "Todo lo del plan Básico", "enabled"),
                ("SITES_LIMIT", "Locales incluidos", "5"),
                ("DEVICES_PER_SITE_LIMIT", "Medidores por local", "50"),
                ("ZONE_ANALYTICS", "Consumo desglosado por zona", "enabled"),
                ("DEMAND_ALERTS", "Aviso de demanda antes de superar potencia contratada", "enabled"),
                ("PEAK_HOUR_REPORTS", "Reportes de consumo en hora punta", "enabled"))),
        new PlanDelCatalogo("Enterprise", "Grandes cadenas, con benchmarking entre locales", 129.90,
            Con(Stripe("Stripe:Price:Enterprise", "STRIPE_PRICE_ENTERPRISE", "STRIPE_PRICE_PRO"),
                ("PRO_INCLUDED", "Todo lo del plan Pro", "enabled"),
                ("SITES_LIMIT", "Locales incluidos", "ilimitado"),
                ("DEVICES_PER_SITE_LIMIT", "Medidores por local", "ilimitado"),
                ("SITE_BENCHMARKING", "Benchmarking de eficiencia entre locales", "enabled"),
                ("TARIFF_OPTIMIZATION", "Análisis de categoría tarifaria", "enabled"),
                ("PRIORITY_SUPPORT", "Soporte prioritario", "enabled"))),
    };

    /// <summary>
    /// Deja los planes de la base iguales al catalogo.
    /// </summary>
    /// <remarks>
    /// <para>Antes solo cargaba los planes si la tabla estaba vacia. Produccion ya
    /// tenia los del catalogo anterior (Free S/ 0, Plus S/ 15, Pro S/ 25), sin
    /// <c>SITES_LIMIT</c> ni <c>DEVICES_PER_SITE_LIMIT</c>, asi que la aplicacion
    /// cobraba otros precios que la landing y el reporte, y ningun cupo de
    /// locales, medidores o equipos se aplicaba.</para>
    ///
    /// <para>Ahora sincroniza en cada arranque: crea el plan que falte, pone al
    /// dia el que existe con el mismo nombre y retira (desactiva) el que ya no se
    /// vende. Retirar no toca las suscripciones: quien tiene un plan retirado lo
    /// conserva, pero nadie nuevo puede elegirlo. Es idempotente: si la base ya
    /// coincide, no escribe nada.</para>
    /// </remarks>
    public async Task SeedAsync(CancellationToken ct = default)
    {
        var catalogo = Catalogo();
        foreach (var plan in catalogo)
        {
            var existente = await _plans.FindByNameAsync(plan.Nombre, ct);
            if (existente is null)
            {
                var nuevo = SubscriptionPlan.Create(plan.Nombre, plan.Descripcion, plan.Precio,
                    "PEN", "monthly");
                foreach (var (code, name, value) in plan.Caracteristicas)
                {
                    nuevo.AddFeature(code, name, value);
                }
                await _plans.SaveAsync(nuevo, ct);
                _logger.LogInformation("Plan {Plan} creado", plan.Nombre);
            }
            else if (existente.ApplyCatalog(plan.Descripcion, plan.Precio, "PEN", "monthly",
                         plan.Caracteristicas))
            {
                await _plans.SaveAsync(existente, ct);
                _logger.LogInformation("Plan {Plan} puesto al dia con el catalogo", plan.Nombre);
            }
        }

        var vendidos = catalogo.Select(p => p.Nombre).ToHashSet(StringComparer.Ordinal);
        foreach (var viejo in await _plans.FindAllActiveAsync(ct))
        {
            if (vendidos.Contains(viejo.Name))
            {
                continue;
            }
            viejo.Retire();
            await _plans.SaveAsync(viejo, ct);
            _logger.LogInformation("Plan {Plan} retirado: ya no esta en el catalogo", viejo.Name);
        }
    }

    private sealed record PlanDelCatalogo(string Nombre, string Descripcion, double Precio,
        IReadOnlyList<(string Code, string Name, string Value)> Caracteristicas);

    private static IReadOnlyList<(string, string, string)> Con(
        (string, string, string)? stripe, params (string, string, string)[] caracteristicas) =>
        stripe is { } s ? caracteristicas.Append(s).ToList() : caracteristicas;

    /// <summary>
    /// Ata el plan a su precio de Stripe, si esta configurado.
    /// </summary>
    /// <remarks>
    /// <para>Se acepta tambien el nombre antiguo de la variable para no romper
    /// un entorno que ya la tenga puesta. Los nombres viejos venian del catalogo
    /// anterior (Free, Plus, Pro) y ya no decian la verdad: el plan Pro leia
    /// <c>STRIPE_PRICE_PLUS</c> y Enterprise leia <c>STRIPE_PRICE_PRO</c>, de
    /// modo que configurar "el precio de Pro" cobraba el de Enterprise.</para>
    /// </remarks>
    private (string, string, string)? Stripe(string configKey, string envKey, string envKeyAntiguo)
    {
        var priceId = _configuration[configKey]
                      ?? Environment.GetEnvironmentVariable(envKey)
                      ?? Environment.GetEnvironmentVariable(envKeyAntiguo);
        return string.IsNullOrWhiteSpace(priceId)
            ? null
            : (PlanFeature.StripePriceIdCode, "Stripe price id", priceId);
    }
}
