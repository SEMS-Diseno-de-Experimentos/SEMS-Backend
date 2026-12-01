using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Alerts.Domain.Services;
using Sems.Api.Modules.Iam.Interfaces.Acl;
using Sems.Api.Shared.Events;

namespace Sems.Api.Modules.Alerts.Application;

/// <summary>
/// Convierte eventos de dominio en correos al usuario.
///
/// <para>Sustituye al consumidor de Kafka del servicio de alertas. Cada clase
/// escucha un tipo de evento en lugar de un topic, y el bus solo las invoca
/// despues de que la transaccion que origino el evento haya confirmado.</para>
/// </summary>
public sealed class UserRegisteredHandler : IDomainEventHandler<DomainEvents.UserRegistered>
{
    private readonly OutgoingEmailQueue _correos;
    private readonly string _appBaseUrl;

    public UserRegisteredHandler(OutgoingEmailQueue correos, IConfiguration configuration)
    {
        _correos = correos;
        _appBaseUrl = AppUrl.From(configuration);
    }

    public Task HandleAsync(DomainEvents.UserRegistered e, CancellationToken ct = default)
    {
        _correos.Encolar(new OutgoingEmail(null, e.EmailAddress, "Welcome to SEMS",
            $"""
             Hello,

             Your SEMS account is ready. You can now link your meters and start
             seeing where your electricity bill actually goes.

             Sign in here: {_appBaseUrl}

             The SEMS team
             """));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Codigo de verificacion de cuenta.
///
/// <para>El token llega en el evento y no se vuelve a consultar: quien lo emitio
/// es el unico que lo conoce en claro, ya que en base de datos se guarda su
/// resumen.</para>
/// </summary>
public sealed class VerificationRequestedHandler
    : IDomainEventHandler<DomainEvents.VerificationRequested>
{
    private readonly OutgoingEmailQueue _correos;
    private readonly string _appBaseUrl;

    public VerificationRequestedHandler(OutgoingEmailQueue correos,
        IConfiguration configuration)
    {
        _correos = correos;
        _appBaseUrl = AppUrl.From(configuration);
    }

    public Task HandleAsync(DomainEvents.VerificationRequested e, CancellationToken ct = default)
    {
        _correos.Encolar(new OutgoingEmail(null, e.EmailAddress, "Verify your SEMS account",
            $"""
             Hello,

             Use this code to activate your account:

                 {e.Token}

             Or open this link directly: {_appBaseUrl}/verify?token={e.Token}

             If this wasn't you, please ignore this message.
             """));
        return Task.CompletedTask;
    }
}

public sealed class PasswordResetRequestedHandler
    : IDomainEventHandler<DomainEvents.PasswordResetRequested>
{
    private readonly OutgoingEmailQueue _correos;
    private readonly string _appBaseUrl;

    public PasswordResetRequestedHandler(OutgoingEmailQueue correos,
        IConfiguration configuration)
    {
        _correos = correos;
        _appBaseUrl = AppUrl.From(configuration);
    }

    public Task HandleAsync(DomainEvents.PasswordResetRequested e, CancellationToken ct = default)
    {
        _correos.Encolar(new OutgoingEmail(null, e.EmailAddress, "Reset your SEMS password",
            $"""
             Hello,

             We received a request to change your password. Use this link:

                 {_appBaseUrl}/reset-password?token={e.Token}

             The link expires in one hour. If this wasn't you, ignore this
             message and your password will stay the same.
             """));
        return Task.CompletedTask;
    }
}

/// <summary>Comprobante de pago. El correo se resuelve preguntando a IAM.</summary>
public sealed class PaymentProcessedHandler : IDomainEventHandler<DomainEvents.PaymentProcessed>
{
    private readonly OutgoingEmailQueue _correos;
    private readonly IIamAcl _iam;
    private readonly ILogger<PaymentProcessedHandler> _logger;
    private readonly string _appBaseUrl;

    public PaymentProcessedHandler(OutgoingEmailQueue correos, IIamAcl iam,
        IConfiguration configuration, ILogger<PaymentProcessedHandler> logger)
    {
        _correos = correos;
        _iam = iam;
        _logger = logger;
        _appBaseUrl = AppUrl.From(configuration);
    }

    public async Task HandleAsync(DomainEvents.PaymentProcessed e, CancellationToken ct = default)
    {
        var email = await _iam.EmailOfAsync(e.UserId, ct);
        if (email is null)
        {
            _logger.LogWarning("No se encontro correo para el usuario {UserId}", e.UserId);
            return;
        }

        _correos.Encolar(new OutgoingEmail(null, email, "SEMS payment receipt",
            $"""
             Hello,

             Your payment was recorded successfully.

                 Amount:       {e.Amount} {e.Currency.ToUpperInvariant()}
                 Reference:    {e.PaymentId}
                 Status:       {e.Status}

             You can see the details at {_appBaseUrl}/subscription

             Thank you for using SEMS.
             """));
    }
}

/// <summary>Alerta de consumo disparada por un umbral o una regla de inactividad.</summary>
public sealed class AlertTriggeredHandler : IDomainEventHandler<DomainEvents.AlertTriggered>
{
    private readonly OutgoingEmailQueue _correos;
    private readonly IIamAcl _iam;
    private readonly ILogger<AlertTriggeredHandler> _logger;
    private readonly string _appBaseUrl;

    public AlertTriggeredHandler(OutgoingEmailQueue correos, IIamAcl iam,
        IConfiguration configuration, ILogger<AlertTriggeredHandler> logger)
    {
        _correos = correos;
        _iam = iam;
        _logger = logger;
        _appBaseUrl = AppUrl.From(configuration);
    }

    public async Task HandleAsync(DomainEvents.AlertTriggered e, CancellationToken ct = default)
    {
        var email = await _iam.EmailOfAsync(e.UserId, ct);
        if (email is null)
        {
            _logger.LogWarning("No se encontro correo para el usuario {UserId}", e.UserId);
            return;
        }

        // El episodio va en el enlace para medir cuando se abrio el aviso
        // (evento alert_opened). Lo registra la web al abrir la pagina.
        var enlace = e.EpisodeId is { } episodio
            ? $"{_appBaseUrl}/alerts?episode={episodio}"
            : $"{_appBaseUrl}/alerts";

        _correos.Encolar(new OutgoingEmail(e.AlertId, email, "Consumption alert at your site",
            $"""
             Hello,

             {e.Message}

             Severity: {e.Severity}

             See the details at {enlace}
             """));
    }
}

/// <summary>
/// Evalua los umbrales cada vez que llega una lectura.
///
/// <para>Sustituye al consumidor del topic <c>energy.events</c>. Si alguna regla
/// activa del dispositivo se rompe, levanta la alerta correspondiente.</para>
/// </summary>
public sealed class ReadingProcessedHandler : IDomainEventHandler<DomainEvents.ReadingProcessed>
{
    private readonly IThresholdRepository _thresholds;
    private readonly AlertCommandService _alertCommands;
    private readonly ILogger<ReadingProcessedHandler> _logger;

    public ReadingProcessedHandler(IThresholdRepository thresholds,
        AlertCommandService alertCommands, ILogger<ReadingProcessedHandler> logger)
    {
        _thresholds = thresholds;
        _alertCommands = alertCommands;
        _logger = logger;
    }

    public async Task HandleAsync(DomainEvents.ReadingProcessed e, CancellationToken ct = default)
    {
        if (e.DeviceId is null)
        {
            return;
        }

        var value = (double)e.ConsumptionKwh;

        foreach (var threshold in await _thresholds.FindActiveByDeviceIdAsync(e.DeviceId, ct))
        {
            if (!threshold.IsBreachedBy(value))
            {
                continue;
            }

            var message = $"Device exceeded threshold '{threshold.ThresholdName}': " +
                          $"{value} {threshold.Operator.Symbol()} {threshold.ThresholdValue} " +
                          $"{threshold.Metric}";

            var mensajeEs = $"El dispositivo superó el umbral «{threshold.ThresholdName}»: " +
                            $"{value} {threshold.Operator.Symbol()} {threshold.ThresholdValue} " +
                            $"{threshold.Metric}";

            await _alertCommands.CreateAlertAsync(e.UserId, e.DeviceId, threshold.ThresholdId,
                null, "threshold_exceeded", "Consumption above threshold", message, "high",
                null, e.RecordedAt, ct, "Consumo por encima del umbral", mensajeEs);

            _logger.LogInformation("Umbral {ThresholdId} roto por el dispositivo {DeviceId}",
                threshold.ThresholdId, e.DeviceId);
        }
    }
}

/// <summary>
/// Evalua la demanda del local cada vez que llega una lectura (US29 y US30).
/// </summary>
/// <remarks>
/// <para>Antes la evaluacion solo ocurria si alguien llamaba al endpoint a
/// mano, lo que vaciaba de sentido a la alerta: el pico que fija el cargo del
/// mes dura minutos, y nadie esta pulsando un boton cuando pasa.</para>
///
/// <para>El freno para no inundar al cliente vive en la regla
/// (<c>DemandRule.MereceAviso</c>), no aqui: es una decision de negocio, y asi
/// vale igual para la evaluacion automatica y para la manual.</para>
/// </remarks>
public sealed class DemandReadingHandler : IDomainEventHandler<DomainEvents.ReadingProcessed>
{
    private readonly AlertCommandService _alertCommands;
    private readonly ISiteLoadReader _load;
    private readonly ILogger<DemandReadingHandler> _logger;

    public DemandReadingHandler(AlertCommandService alertCommands, ISiteLoadReader load,
        ILogger<DemandReadingHandler> logger)
    {
        _alertCommands = alertCommands;
        _load = load;
        _logger = logger;
    }

    public async Task HandleAsync(DomainEvents.ReadingProcessed e, CancellationToken ct = default)
    {
        if (e.SiteId is null || e.PowerKw is null or <= 0)
        {
            return;
        }

        // La demanda del local es la suma de sus medidores, no la de la lectura
        // que acaba de llegar: con dos medidores de 60 kW el local esta en 120,
        // aunque cada lectura por separado diga 60.
        var carga = await _load.LoadAtAsync(e.SiteId.Value, e.RecordedAt, ct);
        var demandaKw = carga.TotalKw > 0 ? carga.TotalKw : e.PowerKw.Value;

        var levantadas = await _alertCommands.EvaluateDemandAsync(e.SiteId.Value, demandaKw,
            e.RecordedAt, ct);
        if (levantadas.Count > 0)
        {
            _logger.LogInformation(
                "La demanda de {PowerKw} kW levanto {Count} alerta(s) en el local {SiteId}",
                demandaKw, levantadas.Count, e.SiteId);
        }
    }
}

/// <summary>URL publica del frontend, usada en los enlaces de los correos.</summary>
internal static class AppUrl
{
    public static string From(IConfiguration configuration) =>
        configuration["App:BaseUrl"]
        ?? Environment.GetEnvironmentVariable("FRONTEND_URL")
        ?? "https://sems-web-application.vercel.app";
}
