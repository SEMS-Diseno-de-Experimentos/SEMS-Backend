namespace Sems.Api.Shared.Health;

/// <summary>
/// Deja constancia de si el esquema se pudo preparar al arrancar.
/// </summary>
/// <remarks>
/// <para>El arranque aplica las migraciones y, si fallan, lo registra y sigue
/// adelante. Eso es deliberado: tirar el proceso dejaria al proveedor
/// reiniciando en bucle por un problema que no esta en el proceso. Pero sin
/// dejar rastro, el resultado es una aplicacion que responde a todo con 500
/// mientras <c>/health/ready</c> dice que esta lista.</para>
///
/// <para>Esta clase es ese rastro. Se registra como singleton, el arranque
/// escribe en ella y la comprobacion de salud la lee, de modo que la causa
/// aparece en la misma respuesta que el sintoma.</para>
/// </remarks>
public sealed class SchemaState
{
    /// <summary>Lo que fallo al preparar el esquema, o nulo si fue bien.</summary>
    public string? PreparationError { get; private set; }

    /// <remarks>
    /// Se guarda el tipo y el SQLSTATE, no el mensaje: esto se publica en un
    /// endpoint anonimo y el mensaje puede llevar el host o el usuario de la base.
    /// El mensaje completo ya queda en el log del arranque.
    /// </remarks>
    public void RecordFailure(Exception error) =>
        PreparationError = HealthDiagnostics.Describir(error);

    public void RecordSuccess() => PreparationError = null;
}
