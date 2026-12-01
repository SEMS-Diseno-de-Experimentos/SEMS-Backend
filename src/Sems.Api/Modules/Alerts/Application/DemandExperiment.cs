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

    /// <summary>Variante A en espanol, con las mismas cifras que <see cref="Actual"/>.</summary>
    public static (string Titulo, string Mensaje) ActualEs(DemandRule regla, DemandLevel nivel,
        double demandaKw)
    {
        var margen = regla.MargenKw(demandaKw);
        return nivel == DemandLevel.WARNING
            ? ("Demanda cerca del límite contratado",
               string.Format(Inv, "El local está en {0:0.##} kW de {1:0.##} kW contratados. Quedan {2:0.##} kW de margen.",
                   demandaKw, regla.ContractedPowerKw, margen))
            : ("Demanda por encima de lo contratado",
               string.Format(Inv, "El local llegó a {0:0.##} kW, {1:0.##} kW por encima de los {2:0.##} kW contratados. "
                   + "El cargo por exceso de potencia se aplica a todo el mes.",
                   demandaKw, Math.Abs(margen), regla.ContractedPowerKw));
    }

    /// <summary>Variante B en espanol, con la misma regla de redaccion que <see cref="Accionable"/>.</summary>
    public static (string Titulo, string Mensaje) AccionableEs(DemandRule regla, DemandLevel nivel,
        double demandaKw, SiteLoad carga)
    {
        var porcentaje = demandaKw / regla.ContractedPowerKw * 100;
        var necesario = Math.Max(0.5, Math.Ceiling((demandaKw - regla.UmbralDeAvisoKw) * 2) / 2);

        var zonas = carga.Zones.Where(z => z.Kw > 0).Take(2).ToList();
        string accion;
        if (zonas.Count == 0)
        {
            accion = string.Format(Inv,
                "Apaga ahora los equipos no esenciales (aire acondicionado adicional, iluminación de exhibición): "
                + "con {0:0.#} kW menos el local vuelve por debajo del {1:0.#} %.",
                necesario, regla.WarningPercent);
        }
        else if (zonas[0].Kw >= necesario || zonas.Count == 1)
        {
            accion = string.Format(Inv,
                "La zona «{0}» consume {1:0.#} kW en este momento. Apagar ahí los equipos no esenciales "
                + "(aire acondicionado adicional, iluminación de exhibición) libera los {2:0.#} kW que hacen falta "
                + "para volver por debajo del {3:0.#} %.",
                zonas[0].Name, zonas[0].Kw, necesario, regla.WarningPercent);
        }
        else
        {
            accion = string.Format(Inv,
                "Reduce {0:0.#} kW: empieza por la zona «{1}» ({2:0.#} kW ahora) y sigue con «{3}» ({4:0.#} kW). "
                + "Así el local vuelve por debajo del {5:0.#} %.",
                necesario, zonas[0].Name, zonas[0].Kw, zonas[1].Name, zonas[1].Kw, regla.WarningPercent);
        }

        return nivel == DemandLevel.WARNING
            ? (string.Format(Inv, "Actúa ahora: demanda al {0:0} % de lo contratado", porcentaje),
               accion + string.Format(Inv, " Medido: {0:0.##} kW de {1:0.##} kW contratados.",
                   demandaKw, regla.ContractedPowerKw))
            : (string.Format(Inv, "Actúa ahora: demanda por encima de lo contratado ({0:0} %)", porcentaje),
               accion + string.Format(Inv,
                   " Medido: {0:0.##} kW de {1:0.##} kW contratados; el cargo por exceso de potencia se aplica "
                   + "a todo el mes, así que ahora el objetivo es no marcar un pico mayor.",
                   demandaKw, regla.ContractedPowerKw));
    }
}
