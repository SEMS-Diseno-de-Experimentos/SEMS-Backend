using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Sems.Api.Shared.Analytics;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Http;
using Sems.Api.Shared.Security;

namespace Sems.Api.Modules.Analytics.Interfaces;

/// <summary>
/// Product events sent by the web and mobile apps (tracking plan, section 8.2.8).
/// </summary>
[ApiController]
[Route("api/v1/product-events")]
[Tags("Analytics")]
public sealed class ProductEventsController : ControllerBase
{
    private const int MaxPropiedades = 10;

    // Claves que pueden identificar a una persona. El plan prohibe guardarlas;
    // rechazarlas aqui evita que un cambio en el cliente las cuele sin querer.
    private static readonly HashSet<string> ClavesProhibidas = new(StringComparer.OrdinalIgnoreCase)
    {
        "email", "email_address", "name", "full_name", "phone", "address", "ip"
    };

    private readonly IProductEventLog _events;
    private readonly IAccessPolicy _access;

    public ProductEventsController(IProductEventLog events, IAccessPolicy access)
    {
        _events = events;
        _access = access;
    }

    public sealed record ProductEventRequest(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("site_id")] Guid? SiteId,
        [property: JsonPropertyName("properties")] Dictionary<string, JsonElement>? Properties);

    /// <summary>Records a client-side product event. Only events of the tracking plan are accepted.</summary>
    [HttpPost]
    public async Task<IActionResult> Record([FromBody] ProductEventRequest request)
    {
        var nombre = request.Name?.Trim() ?? string.Empty;
        if (!ProductEvents.FromClient.Contains(nombre))
        {
            throw AppException.Validation(
                $"name must be one of: {string.Join(", ", ProductEvents.FromClient)}");
        }

        var caller = User.CallerId();
        if (request.SiteId is { } sitio)
        {
            await _access.MustReachSiteAsync(caller, sitio);
        }

        var propiedades = new Dictionary<string, object?>();
        foreach (var (clave, valor) in request.Properties ?? new Dictionary<string, JsonElement>())
        {
            if (propiedades.Count >= MaxPropiedades)
            {
                throw AppException.Validation($"at most {MaxPropiedades} properties are accepted");
            }
            if (ClavesProhibidas.Contains(clave))
            {
                throw AppException.Validation($"property '{clave}' could identify a person and is not accepted");
            }
            propiedades[clave] = valor.ValueKind switch
            {
                JsonValueKind.String => valor.GetString() is { Length: > 120 } s ? s[..120] : valor.GetString(),
                JsonValueKind.Number => valor.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => throw AppException.Validation($"property '{clave}' must be a string, number or boolean")
            };
        }

        await _events.RecordAsync(nombre, caller, request.SiteId, propiedades);
        return Accepted();
    }
}
