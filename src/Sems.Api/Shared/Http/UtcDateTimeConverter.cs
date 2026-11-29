using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sems.Api.Shared.Http;

/// <summary>
/// Lee toda fecha del cuerpo como instante en UTC.
/// </summary>
/// <remarks>
/// <para>Las columnas de fecha son <c>timestamptz</c> y Npgsql exige que el
/// <see cref="DateTime.Kind"/> sea <see cref="DateTimeKind.Utc"/> para
/// escribirlas. Pero el deserializador devuelve el Kind que insinua el texto:
/// <c>Utc</c> con una Z al final, <c>Local</c> con un desplazamiento y
/// <c>Unspecified</c> sin zona. Las dos ultimas llegaban a la base tal cual y
/// la peticion moria con un 500 que no decia nada.</para>
///
/// <para>Eso convertia en error del servidor lo que es la forma mas corriente
/// de mandar una hora: un medidor en Lima que publica
/// <c>2026-11-20T10:00:00-05:00</c> recibia un 500, mientras el mismo instante
/// escrito como <c>2026-11-20T15:00:00Z</c> se guardaba sin problema.</para>
///
/// <para>Con una sola conversion se arregla para todos los endpoints a la vez:
/// lecturas, alertas, eventos de equipo y periodos de analitica. La regla es la
/// que la API ya documenta: se habla en UTC. Una fecha con desplazamiento se
/// traslada al instante que le corresponde, y una sin zona se toma como UTC,
/// que es lo unico que se puede suponer sin inventarse de donde viene.</para>
/// </remarks>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    /// <summary>
    /// <c>AdjustToUniversal</c> traslada lo que trae zona y <c>AssumeUniversal</c>
    /// cubre lo que no la trae. Juntos dejan Kind en Utc en los tres casos.
    /// </summary>
    internal const DateTimeStyles Estilos =
        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;

    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        var texto = reader.GetString();
        if (string.IsNullOrWhiteSpace(texto)
            || !DateTime.TryParse(texto, CultureInfo.InvariantCulture, Estilos, out var fecha))
        {
            // El mensaje sale como 400 y no como 500: la fecha viene mal
            // escrita, que es cosa de quien llama.
            throw new JsonException($"'{texto}' is not a valid date and time");
        }
        return fecha;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value,
        JsonSerializerOptions options) =>
        // Siempre con Z: lo que entra en UTC tiene que salir diciendo que lo es.
        writer.WriteStringValue(value.Kind == DateTimeKind.Utc
            ? value
            : value.ToUniversalTime());
}

/// <summary>La misma conversion para las fechas opcionales.</summary>
public sealed class UtcNullableDateTimeConverter : JsonConverter<DateTime?>
{
    private static readonly UtcDateTimeConverter Interno = new();

    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null
            ? null
            : Interno.Read(ref reader, typeof(DateTime), options);

    public override void Write(Utf8JsonWriter writer, DateTime? value,
        JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        Interno.Write(writer, value.Value, options);
    }
}
