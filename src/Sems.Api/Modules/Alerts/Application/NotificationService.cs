using Polly;
using Polly.Retry;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Alerts.Domain.Services;

namespace Sems.Api.Modules.Alerts.Application;

/// <summary>
/// Envio de correo con reintentos y registro.
///
/// <para>Reemplaza al <c>sendWithRetry</c> escrito a mano en Go: aqui los tres
/// intentos con espera creciente los aporta Polly, y solo cuando se agotan se
/// deja el fallo asentado en la bitacora.</para>
///
/// <para>Un correo que no sale <b>nunca</b> debe tumbar la operacion de negocio
/// que lo origino: el cobro ya ocurrio aunque el comprobante no llegue. Por eso
/// el fallo definitivo se registra y se calla.</para>
/// </summary>
public sealed class NotificationService
{
    private readonly IEmailSender _emailSender;
    private readonly INotificationLogRepository _logs;
    private readonly IAlertRepository _alerts;
    private readonly ILogger<NotificationService> _logger;
    private readonly ResiliencePipeline _retryPipeline;

    public NotificationService(IEmailSender emailSender, INotificationLogRepository logs,
        IAlertRepository alerts, ILogger<NotificationService> logger)
    {
        _emailSender = emailSender;
        _logs = logs;
        _alerts = alerts;
        _logger = logger;

        // Tres intentos con espera creciente: 2s, 4s, 8s.
        _retryPipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromSeconds(2),
                BackoffType = DelayBackoffType.Exponential,
                OnRetry = args =>
                {
                    _logger.LogWarning("Reintentando envio de correo (intento {Attempt})",
                        args.AttemptNumber + 1);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    public async Task SendEmailAsync(Guid? alertId, string recipient, string subject, string body,
        CancellationToken ct = default)
    {
        alertId = await AlertaDeEsteModuloAsync(alertId, ct);
        try
        {
            await _retryPipeline.ExecuteAsync(
                async token => await _emailSender.SendAsync(recipient, subject, body, token), ct);

            await _logs.SaveAsync(NotificationLog.Sent(alertId, "email", recipient), ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo enviar el correo a {Recipient} tras 3 intentos",
                recipient);
            await _logs.SaveAsync(
                NotificationLog.Failed(alertId, "email", recipient, ex.Message), ct);
        }
    }

    /// <summary>
    /// El identificador solo se guarda si es de una alerta de este modulo.
    /// </summary>
    /// <remarks>
    /// <para>El aviso de una alerta de consumo del modulo de energia llega con el
    /// id de esa alerta, que vive en otra tabla. La bitacora lo guardaba igual y su
    /// clave foranea apunta a al_alerts: en produccion esas filas impedian crear
    /// la clave y, con ella, aplicar las migraciones, y la API entera respondia
    /// 500. Ya con la clave creada, cada aviso de energia fallaria al
    /// registrarse.</para>
    ///
    /// <para>Se guarda sin alerta en vez de no guardarse: lo que importa del
    /// registro es a quien se escribio y si salio.</para>
    /// </remarks>
    private async Task<Guid?> AlertaDeEsteModuloAsync(Guid? alertId, CancellationToken ct) =>
        alertId is { } id && await _alerts.FindByIdAsync(id, ct) is not null ? id : null;
}
