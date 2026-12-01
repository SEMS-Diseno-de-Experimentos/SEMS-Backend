using Sems.Api.Modules.Alerts.Domain.Services;
using Sems.Api.Modules.Energy.Domain.Repositories;
using Sems.Api.Modules.Energy.Domain.Services;

namespace Sems.Api.Modules.Alerts.Infrastructure;

/// <summary>
/// Carga del local a partir de las lecturas de energia.
/// </summary>
/// <remarks>
/// <para>Suma la ultima lectura de cada medidor dentro de los 15 minutos
/// anteriores al momento pedido. Un medidor que dejo de reportar no aporta: su
/// ultimo dato puede ser de ayer, y sumarlo inventaria una carga que no
/// existe.</para>
///
/// <para>El momento es el de la lectura y no el reloj del servidor, para que
/// una carga de datos historicos se evalue con la carga que habia entonces.</para>
/// </remarks>
public sealed class EnergySiteLoadReader : ISiteLoadReader
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(15);

    private readonly IEnergyMeterRepository _meters;
    private readonly IEnergyReadingRepository _readings;
    private readonly ISiteCatalog _sites;

    public EnergySiteLoadReader(IEnergyMeterRepository meters, IEnergyReadingRepository readings,
        ISiteCatalog sites)
    {
        _meters = meters;
        _readings = readings;
        _sites = sites;
    }

    public async Task<SiteLoad> LoadAtAsync(Guid siteId, DateTime momento,
        CancellationToken ct = default)
    {
        var medidores = await _meters.FindBySiteIdAsync(siteId, ct);
        if (medidores.Count == 0)
        {
            return new SiteLoad(0, new List<ZoneLoad>(), false);
        }

        var zonaDe = medidores.ToDictionary(m => m.Id.ToString(), m => m.ZoneId);
        var ultimas = (await _readings.FindByMetersAsync(zonaDe.Keys.ToList(), momento - Vigencia, ct))
            .Where(l => l.Timestamp <= momento)
            .GroupBy(l => l.MeterId)
            .Select(g => g.OrderByDescending(l => l.Timestamp).First())
            .ToList();

        var porZona = new Dictionary<Guid, double>();
        double total = 0;
        foreach (var lectura in ultimas)
        {
            var kw = lectura.PowerWatts / 1000d;
            total += kw;
            if (zonaDe.TryGetValue(lectura.MeterId, out var zona) && zona is not null)
            {
                porZona[zona.Value] = porZona.GetValueOrDefault(zona.Value) + kw;
            }
        }

        var nombres = (await _sites.ActiveZonesOfAsync(siteId, ct)).ToDictionary(z => z.ZoneId, z => z.Name);
        var zonas = porZona
            .Where(p => nombres.ContainsKey(p.Key))
            .Select(p => new ZoneLoad(p.Key, nombres[p.Key], Math.Round(p.Value, 2)))
            .OrderByDescending(z => z.Kw)
            .ToList();

        return new SiteLoad(Math.Round(total, 3), zonas, medidores.Any(m => m.ZoneId is not null));
    }
}
