using System.Globalization;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Alerts.Domain.Services;
using Sems.Api.Shared.Analytics;

namespace Sems.Api.Modules.Alerts.Application;

/// <summary>
/// Lo que la evaluacion de demanda necesita para correr el experimento.
/// </summary>
/// <remarks>
/// Se agrupa en un solo objeto para no pasar cinco dependencias mas a un
/// servicio que ya recibe seis, y para que quede a la vista cuales existen
/// solo por el experimento.
/// </remarks>
public sealed record DemandExperimentContext(
    IDemandEpisodeRepository Episodes,
    IExperimentEnrollmentRepository Enrollments,
    IArmAssigner Arms,
    ISiteLoadReader Load,
    IProductEventLog Events);

/// <summary>Textos de la alerta de demanda en sus dos variantes (tarjeta E2).</summary>
public static class DemandAlertText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Variante A: la que ya existia, demanda medida frente a lo contratado.</summary>
    public static (string Titulo, string Mensaje, string Severidad) Actual(DemandRule regla,
        DemandLevel nivel, double demandaKw)
    {
        var margen = regla.MargenKw(demandaKw);
        return nivel == DemandLevel.WARNING
            ? ("Demand close to the contracted limit",
               string.Format(Inv, "The site is at {0:0.##} kW of {1:0.##} kW contracted. {2:0.##} kW of headroom left.",
                   demandaKw, regla.ContractedPowerKw, margen),
               "WARNING")
            : ("Demand above the contracted limit",
               string.Format(Inv, "The site reached {0:0.##} kW, {1:0.##} kW above the {2:0.##} kW contracted. "
                   + "The excess power charge applies to the whole month.",
                   demandaKw, Math.Abs(margen), regla.ContractedPowerKw),
               "CRITICAL");
    }

    /// <summary>
    /// Variante B: dice que hacer. Nombra la zona que mas carga y cuantos kW
    /// hay que bajar para volver bajo el umbral.
    /// </summary>
    /// <remarks>
    /// La hipotesis de E2 es que el responsable no actua porque un numero no le
    /// dice que apagar. Por eso el texto empieza por la accion y deja la cifra
    /// medida para despues.
    /// </remarks>
    public static (string Titulo, string Mensaje, string Severidad) Accionable(DemandRule regla,
        DemandLevel nivel, double demandaKw, SiteLoad carga)
    {
        var porcentaje = demandaKw / regla.ContractedPowerKw * 100;
        // Lo que falta para volver bajo el umbral, redondeado hacia arriba a
        // medio kW: pedir 11.2 kW invita a quedarse en el borde.
        var necesario = Math.Max(0.5, Math.Ceiling((demandaKw - regla.UmbralDeAvisoKw) * 2) / 2);

        var zonas = carga.Zones.Where(z => z.Kw > 0).Take(2).ToList();
        string accion;
        if (zonas.Count == 0)
        {
            accion = string.Format(Inv,
                "Switch off non-essential equipment now (extra air conditioning, display lighting): "
                + "{0:0.#} kW less brings the site back under {1:0.#}%.",
                necesario, regla.WarningPercent);
        }
        else if (zonas[0].Kw >= necesario || zonas.Count == 1)
        {
            accion = string.Format(Inv,
                "Zone '{0}' is drawing {1:0.#} kW right now. Switching off non-essential equipment "
                + "there (extra air conditioning, display lighting) frees the {2:0.#} kW needed to get "
                + "back under {3:0.#}%.",
                zonas[0].Name, zonas[0].Kw, necesario, regla.WarningPercent);
        }
        else
        {
            accion = string.Format(Inv,
                "Reduce {0:0.#} kW: start with zone '{1}' ({2:0.#} kW now) and then '{3}' ({4:0.#} kW). "
                + "That brings the site back under {5:0.#}%.",
                necesario, zonas[0].Name, zonas[0].Kw, zonas[1].Name, zonas[1].Kw, regla.WarningPercent);
        }

        return nivel == DemandLevel.WARNING
            ? (string.Format(Inv, "Act now: demand at {0:0}% of contracted", porcentaje),
               accion + string.Format(Inv, " Measured: {0:0.##} kW of {1:0.##} kW contracted.",
                   demandaKw, regla.ContractedPowerKw),
               "WARNING")
            : (string.Format(Inv, "Act now: demand above contracted ({0:0}%)", porcentaje),
               accion + string.Format(Inv,
                   " Measured: {0:0.##} kW of {1:0.##} kW contracted; the excess power charge "
                   + "applies to the whole month, so the goal now is not to set a higher peak.",
                   demandaKw, regla.ContractedPowerKw),
               "CRITICAL");
    }
}
