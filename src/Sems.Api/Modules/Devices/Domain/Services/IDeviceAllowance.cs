namespace Sems.Api.Modules.Devices.Domain.Services;

/// <summary>
/// Cuantos dispositivos admite un local segun el plan contratado.
/// </summary>
/// <remarks>
/// <para>Puerto declarado por el consumidor, como <see cref="ISiteDirectory"/>:
/// dispositivos no sabe que existe una suscripcion, solo pregunta cuanto le
/// cabe al local.</para>
///
/// <para>La web ya cortaba el alta al llegar al cupo del plan, pero el
/// servidor no lo exigia: cualquiera que llamara a la API directamente, o una
/// pestaña con datos viejos, podia pasarse. El limite que se cobra tiene que
/// vivir donde no se puede saltar.</para>
/// </remarks>
public interface IDeviceAllowance
{
    /// <summary>Cupo de dispositivos del local, o null si no hay nada que exigir.</summary>
    public sealed record DeviceAllowance(int DevicesIncluded, string PlanName);

    Task<DeviceAllowance?> DeviceAllowanceOfSiteAsync(Guid siteId, CancellationToken ct = default);
}
