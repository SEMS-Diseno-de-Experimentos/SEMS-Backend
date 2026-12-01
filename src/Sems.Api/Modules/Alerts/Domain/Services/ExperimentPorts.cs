using Sems.Api.Modules.Alerts.Domain.Model;

namespace Sems.Api.Modules.Alerts.Domain.Services;

/// <summary>Sortea el brazo de cada episodio.</summary>
/// <remarks>
/// Es un puerto para que las pruebas puedan fijar el brazo: con el azar real,
/// una prueba de "el control no avisa" pasaria o fallaria segun la suerte.
/// </remarks>
public interface IArmAssigner
{
    /// <param name="admiteVarianteB">Si el local tiene zonas con medidor, sin las
    /// cuales el texto accionable no tiene que nombrar.</param>
    ExperimentArm Assign(bool admiteVarianteB);
}

/// <summary>Asignacion 1:1:1 (o 1:1 sin zonas), por episodio y no por dia.</summary>
public sealed class RandomArmAssigner : IArmAssigner
{
    public ExperimentArm Assign(bool admiteVarianteB) =>
        Random.Shared.Next(admiteVarianteB ? 3 : 2) switch
        {
            0 => ExperimentArm.CONTROL,
            1 => ExperimentArm.A,
            _ => ExperimentArm.B
        };
}

/// <summary>
/// Carga del local en un momento dado, sumando el ultimo dato de cada medidor.
/// </summary>
/// <remarks>
/// Lo contesta energia. Alertas lo necesita por dos motivos: la demanda del
/// local es la suma de sus medidores (no la de la lectura que acaba de
/// llegar), y la variante B tiene que poder nombrar la zona que mas carga.
/// </remarks>
public interface ISiteLoadReader
{
    Task<SiteLoad> LoadAtAsync(Guid siteId, DateTime momento, CancellationToken ct = default);
}

public sealed record ZoneLoad(Guid ZoneId, string Name, double Kw);

/// <param name="TotalKw">Suma de los medidores con dato reciente.</param>
/// <param name="Zones">Zonas con carga, de mayor a menor.</param>
/// <param name="HasZonedMeters">Si el local tiene algun medidor asignado a zona.</param>
public sealed record SiteLoad(double TotalKw, List<ZoneLoad> Zones, bool HasZonedMeters);
