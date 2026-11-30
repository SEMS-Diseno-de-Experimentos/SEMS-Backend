using Sems.Api.Modules.Devices.Domain.Services;
using Sems.Api.Modules.Organizations.Application;

namespace Sems.Api.Modules.Devices.Infrastructure;

/// <summary>
/// Resuelve <see cref="IDeviceAllowance"/> preguntando a organizaciones.
/// </summary>
/// <remarks>
/// <para>Usa el mismo cupo que los medidores de energia, DEVICES_PER_SITE_LIMIT
/// del catalogo (10, 50 o ilimitado). Es la unica cifra por local que vende el
/// plan y la que la web ya mostraba en la pantalla de dispositivos; inventar
/// otra dejaria al cliente con dos limites distintos para lo mismo.</para>
///
/// <para>Delega en organizaciones por la misma razon que el cupo de medidores:
/// quien decide que plan rige es ese modulo.</para>
/// </remarks>
public sealed class OrganizationsDeviceAllowance : IDeviceAllowance
{
    private readonly OrganizationQueryService _organizaciones;

    public OrganizationsDeviceAllowance(OrganizationQueryService organizaciones) =>
        _organizaciones = organizaciones;

    public async Task<IDeviceAllowance.DeviceAllowance?> DeviceAllowanceOfSiteAsync(Guid siteId,
        CancellationToken ct = default)
    {
        var cupo = await _organizaciones.MeterAllowanceOfSiteAsync(siteId, ct);
        return cupo is null
            ? null
            : new IDeviceAllowance.DeviceAllowance(cupo.MetersPerSiteIncluded, cupo.PlanName);
    }
}
