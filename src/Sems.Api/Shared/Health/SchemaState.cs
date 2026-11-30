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

    public void RecordFailure(Exception error) =>
        PreparationError = $"{error.GetType().Name}: {error.Message}";

    public void RecordSuccess() => PreparationError = null;
}
