using System.Text.Json;
using Sems.Api.Shared.Http;
using Xunit;

namespace Sems.Api.Tests.Shared;

/// <summary>
/// Que toda fecha del cuerpo entre como instante en UTC.
/// </summary>
/// <remarks>
/// Las columnas son <c>timestamptz</c> y Npgsql rechaza un <c>DateTime</c> cuyo
/// Kind no sea Utc. Antes el Kind lo decidia el texto recibido, asi que una hora
/// con desplazamiento acababa en un 500 y la misma hora con Z se guardaba bien.
/// </remarks>
public class UtcDateTimeConverterTests
{
    private static readonly JsonSerializerOptions Opciones = Construir();

    private static JsonSerializerOptions Construir()
    {
        var o = new JsonSerializerOptions();
        o.Converters.Add(new UtcDateTimeConverter());
        o.Converters.Add(new UtcNullableDateTimeConverter());
        return o;
    }

    private sealed record Cuerpo(DateTime Momento, DateTime? Opcional);

    private static Cuerpo Leer(string json) =>
        JsonSerializer.Deserialize<Cuerpo>(json, Opciones)!;

    [Theory]
    [InlineData("2026-11-20T15:00:00Z")]
    [InlineData("2026-11-20T10:00:00-05:00")]
    [InlineData("2026-11-20T15:00:00")]
    public void EveryWayOfWritingTheSameInstant_ArrivesAsTheSameUtcMoment(string escrito)
    {
        var leido = Leer($"{{\"Momento\":\"{escrito}\",\"Opcional\":null}}");

        // Las tres formas son las 15:00 UTC: con Z, con el desplazamiento de
        // Lima, y sin zona, que se toma como UTC porque es lo que la API dice
        // hablar.
        Assert.Equal(DateTimeKind.Utc, leido.Momento.Kind);
        Assert.Equal(new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc), leido.Momento);
    }

    [Fact]
    public void AnOptionalDate_KeepsBeingOptional()
    {
        Assert.Null(Leer("{\"Momento\":\"2026-11-20T15:00:00Z\",\"Opcional\":null}").Opcional);

        var conValor = Leer(
            "{\"Momento\":\"2026-11-20T15:00:00Z\",\"Opcional\":\"2026-11-20T10:00:00-05:00\"}");
        Assert.Equal(DateTimeKind.Utc, conValor.Opcional!.Value.Kind);
        Assert.Equal(new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc), conValor.Opcional);
    }

    [Fact]
    public void ADateThatIsNotADate_IsTheCallersMistakeAndNotAServerFailure()
    {
        // La capa de MVC convierte JsonException en 400. Devolver 500 por un
        // texto mal escrito dejaba a quien llama sin saber que corregir.
        Assert.Throws<JsonException>(() =>
            Leer("{\"Momento\":\"ayer por la tarde\",\"Opcional\":null}"));
    }

    [Fact]
    public void WhatGoesOut_SaysThatItIsUtc()
    {
        var json = JsonSerializer.Serialize(
            new Cuerpo(new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc), null), Opciones);

        Assert.Contains("2026-11-20T15:00:00Z", json);
    }

    [Fact]
    public void ALocalMomentOnTheWayOut_IsTranslatedAndNotRelabelled()
    {
        var local = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Local);

        var json = JsonSerializer.Serialize(new Cuerpo(local, null), Opciones);

        // Lo que importa es el instante, no los digitos: marcarlo como UTC sin
        // trasladarlo moveria la lectura varias horas.
        Assert.Contains(local.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss") + "Z", json);
    }
}
