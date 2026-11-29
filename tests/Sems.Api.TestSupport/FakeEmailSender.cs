using System.Collections.Concurrent;
using Sems.Api.Modules.Alerts.Domain.Services;

namespace Sems.Api.TestSupport;

/// <summary>Correo que la aplicacion intento enviar.</summary>
public sealed record SentEmail(string To, string Subject, string Body);

/// <summary>
/// Sustituto del envio de correo: en lugar de salir por SMTP, el mensaje queda
/// guardado para que la prueba compruebe a quien se envio y que decia.
/// </summary>
public sealed class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<SentEmail> _sent = new();

    public IReadOnlyList<SentEmail> Sent => _sent.ToArray();

    /// <summary>Correos enviados a un destinatario.</summary>
    public IReadOnlyList<SentEmail> SentTo(string recipient) => Sent
        .Where(e => string.Equals(e.To, recipient, StringComparison.OrdinalIgnoreCase))
        .ToList();

    /// <summary>Correos enviados a un destinatario con un asunto concreto.</summary>
    public IReadOnlyList<SentEmail> SentTo(string recipient, string subject) => SentTo(recipient)
        .Where(e => string.Equals(e.Subject, subject, StringComparison.Ordinal))
        .ToList();

    /// <summary>
    /// Espera a que llegue un correo a ese destinatario con ese asunto.
    /// </summary>
    /// <remarks>
    /// <para>El envio ya no ocurre dentro de la peticion: la peticion encola y
    /// un trabajador en segundo plano envia. Comprobar justo despues de la
    /// llamada HTTP mediria una carrera, no el comportamiento.</para>
    ///
    /// <para>Devuelve lo que haya cuando se cumple la condicion o cuando se
    /// agota el plazo, de modo que la asercion de quien llama sigue siendo la
    /// que falla, con su propio mensaje, y no un tiempo de espera a secas.</para>
    /// </remarks>
    public async Task<IReadOnlyList<SentEmail>> WaitForAsync(string recipient, string subject,
        int minimum = 1, int timeoutMs = 5000)
    {
        var limite = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < limite)
        {
            var encontrados = SentTo(recipient, subject);
            if (encontrados.Count >= minimum)
            {
                return encontrados;
            }
            await Task.Delay(25);
        }
        return SentTo(recipient, subject);
    }

    /// <summary>
    /// Da tiempo a que salga cualquier correo pendiente, para poder afirmar que
    /// no habia ninguno.
    /// </summary>
    /// <remarks>
    /// Afirmar que la cola esta vacia sin esperar no demuestra nada: estaria
    /// vacia tambien si el correo fuera a salir un instante despues.
    /// </remarks>
    public Task SettleAsync(int ms = 1200) => Task.Delay(ms);

    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        _sent.Enqueue(new SentEmail(to, subject, body));
        return Task.CompletedTask;
    }
}
