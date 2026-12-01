namespace Sems.Api.Modules.Analytics.Domain.Model;

/// <summary>
/// Un evento del plan de seguimiento (seccion 8.2.8): algo que hizo la persona
/// o que le paso al producto, con su momento y sus identificadores.
/// </summary>
/// <remarks>
/// Las propiedades se guardan como JSON porque cada evento trae las suyas y el
/// plan va a crecer; una columna por propiedad obligaria a migrar la base cada
/// vez que se mide algo nuevo.
/// </remarks>
public class ProductEvent
{
    public Guid EventId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public DateTime OccurredAt { get; private set; }
    public DateTime RecordedAt { get; private set; }
    public Guid? UserId { get; private set; }
    public Guid? SiteId { get; private set; }
    public string PropertiesJson { get; private set; } = "{}";

    private ProductEvent()
    {
    }

    public static ProductEvent Record(string name, Guid? userId, Guid? siteId,
        string propertiesJson, DateTime? occurredAt)
    {
        var ahora = DateTime.UtcNow;
        return new ProductEvent
        {
            EventId = Guid.NewGuid(),
            Name = name,
            OccurredAt = occurredAt ?? ahora,
            RecordedAt = ahora,
            UserId = userId,
            SiteId = siteId,
            PropertiesJson = propertiesJson
        };
    }
}
