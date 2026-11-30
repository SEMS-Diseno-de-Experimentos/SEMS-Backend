using System.Collections.Concurrent;

namespace Sems.Api.Modules.Alerts.Application;

/// <summary>Correo pendiente de salir.</summary>
public sealed record OutgoingEmail(Guid? AlertId, string Recipient, string Subject, string Body);

/// <summary>
/// Cola de correos por enviar.
/// </summary>
/// <remarks>
/// <para>Antes cada manejador esperaba el envio dentro de la peticion que lo
/// origino, y el envio reintenta tres veces con esperas de 2 y 4 segundos. Con
/// el servidor de correo caido eso convertia el alta de una cuenta en seis
/// segundos de espera, y lo mismo le pasaba al cobro de un pago y a cada
/// lectura que levantaba una alerta. El usuario veia el boton girando y daba la
/// aplicacion por colgada.</para>
///
/// <para>Un correo de bienvenida no es parte de dar de alta una cuenta: si sale
/// un segundo despues, nadie lo nota. Lo que no puede es decidir cuanto tarda
/// la respuesta. Por eso la peticion encola y sigue.</para>
///
/// <para>La cola vive en memoria, como la de recalculo de hallazgos: si el
/// proceso se cae con correos dentro, se pierden. Es aceptable para lo que son
/// (avisos), y el intento queda registrado en el historial de notificaciones
/// cuando sale.</para>
/// </remarks>
public sealed class OutgoingEmailQueue
{
    private readonly ConcurrentQueue<OutgoingEmail> _pendientes = new();

    public void Encolar(OutgoingEmail correo) => _pendientes.Enqueue(correo);

    public bool TryTomar(out OutgoingEmail? correo) => _pendientes.TryDequeue(out correo);

    public bool HayPendientes => !_pendientes.IsEmpty;
}

/// <summary>
/// Vacia la cola de correos.
/// </summary>
/// <remarks>
/// Abre un ambito nuevo por correo: el servicio de notificaciones y su
/// repositorio son de ambito de peticion, y aqui no hay peticion. Un correo que
/// falla no debe dejar sin enviar a los siguientes, asi que se registra y se
/// sigue, igual que hace el trabajador de hallazgos.
/// </remarks>
public sealed class OutgoingEmailWorker : BackgroundService
{
    private static readonly TimeSpan Latido = TimeSpan.FromMilliseconds(200);

    private readonly OutgoingEmailQueue _cola;
    private readonly IServiceScopeFactory _ambitos;
    private readonly ILogger<OutgoingEmailWorker> _logger;

    public OutgoingEmailWorker(OutgoingEmailQueue cola, IServiceScopeFactory ambitos,
        ILogger<OutgoingEmailWorker> logger)
    {
        _cola = cola;
        _ambitos = ambitos;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var reloj = new PeriodicTimer(Latido);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await reloj.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (_cola.TryTomar(out var correo) && correo is not null)
            {
                if (stoppingToken.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    using var ambito = _ambitos.CreateScope();
                    await ambito.ServiceProvider.GetRequiredService<NotificationService>()
                        .SendEmailAsync(correo.AlertId, correo.Recipient, correo.Subject,
                            correo.Body, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "No se pudo procesar el correo para {Recipient}",
                        correo.Recipient);
                }
            }
        }
    }
}
