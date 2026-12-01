using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Sems.Api.Modules.Alerts.Application;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Http;
using Sems.Api.Shared.Security;

namespace Sems.Api.Modules.Alerts.Interfaces;

/// <summary>
/// Experiment on demand alerts (chapter VIII): site enrollment, alert opening
/// and results for E1 and E2.
/// </summary>
[ApiController]
[Route("api/v1/experiments/demand-alerts")]
[Tags("Experiments")]
public sealed class ExperimentController : ControllerBase
{
    // El resto del modulo responde en snake_case; los resultados tambien, aunque
    // se serialicen aqui para no escribir un recurso por cada registro anidado.
    private static readonly JsonSerializerOptions Snake = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly ExperimentService _experiment;
    private readonly ExperimentAnalysts _analysts;
    private readonly IAccessPolicy _access;

    public ExperimentController(ExperimentService experiment, ExperimentAnalysts analysts,
        IAccessPolicy access)
    {
        _experiment = experiment;
        _analysts = analysts;
        _access = access;
    }

    public sealed record EnrollmentResponse(
        [property: JsonPropertyName("site_id")] Guid SiteId,
        [property: JsonPropertyName("enrolled")] bool Enrolled,
        [property: JsonPropertyName("consented_at")] DateTime? ConsentedAt,
        [property: JsonPropertyName("withdrawn_at")] DateTime? WithdrawnAt)
    {
        public static EnrollmentResponse From(Guid siteId, ExperimentEnrollment? e) =>
            new(siteId, e?.Active ?? false, e?.ConsentedAt, e?.WithdrawnAt);
    }

    public sealed record EnrollRequest(
        [property: JsonPropertyName("consent")] [Required(ErrorMessage = "is required")] bool Consent);

    public sealed record OpenedRequest([property: JsonPropertyName("channel")] string? Channel);

    public sealed record AccessResponse([property: JsonPropertyName("analyst")] bool Analyst);

    /// <summary>Whether the caller can see the experiment results.</summary>
    [HttpGet("access")]
    public async Task<AccessResponse> Access() =>
        new(await _analysts.IsAnalystAsync(User.CallerId()));

    /// <summary>Whether the site takes part in the pilot.</summary>
    [HttpGet("sites/{siteId:guid}/enrollment")]
    public async Task<EnrollmentResponse> Enrollment(Guid siteId)
    {
        await _access.MustReachSiteAsync(User.CallerId(), siteId);
        return EnrollmentResponse.From(siteId, await _experiment.EnrollmentOfAsync(siteId));
    }

    /// <summary>Enrolls the site in the pilot. Requires explicit consent.</summary>
    [HttpPut("sites/{siteId:guid}/enrollment")]
    public async Task<EnrollmentResponse> Enroll(Guid siteId, [FromBody] EnrollRequest request)
    {
        var caller = User.CallerId();
        await _access.MustReachSiteAsync(caller, siteId);
        return EnrollmentResponse.From(siteId,
            await _experiment.EnrollAsync(siteId, caller, request.Consent));
    }

    /// <summary>Withdraws the site from the pilot. Takes effect on the next episode.</summary>
    [HttpDelete("sites/{siteId:guid}/enrollment")]
    public async Task<IActionResult> Withdraw(Guid siteId)
    {
        var caller = User.CallerId();
        await _access.MustReachSiteAsync(caller, siteId);
        await _experiment.WithdrawAsync(siteId, caller);
        return NoContent();
    }

    /// <summary>Records that the alert of an episode was opened (first time only).</summary>
    [HttpPost("episodes/{episodeId:guid}/opened")]
    public async Task<IActionResult> Opened(Guid episodeId, [FromBody] OpenedRequest? request)
    {
        var caller = User.CallerId();
        var episodio = await _experiment.EpisodeAsync(episodeId);
        // Solo quien recibio el aviso o alcanza el local puede marcarlo: si no,
        // cualquiera podria adelantar la apertura y falsear la latencia.
        await _access.MustOwnOrReachSiteAsync(caller, episodio.UserId, episodio.SiteId);
        await _experiment.MarkOpenedAsync(episodio, caller, request?.Channel);
        return NoContent();
    }

    /// <summary>Results of E1 and E2 with confidence intervals and p-values.</summary>
    [HttpGet("results")]
    [ProducesResponseType(typeof(ExperimentService.Results), StatusCodes.Status200OK)]
    public async Task<IActionResult> Results([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        await MustBeAnalystAsync();
        return new JsonResult(await _experiment.ResultsAsync(from, to), Snake);
    }

    /// <summary>Every pilot episode as CSV, to repeat the analysis elsewhere.</summary>
    [HttpGet("episodes.csv")]
    public async Task<IActionResult> Export([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        await MustBeAnalystAsync();
        var csv = await _experiment.ExportCsvAsync(from, to);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv", "demand-alert-episodes.csv");
    }

    private async Task MustBeAnalystAsync()
    {
        if (!await _analysts.IsAnalystAsync(User.CallerId()))
        {
            throw AppException.Forbidden("only the experiment analysts can see the results");
        }
    }
}
