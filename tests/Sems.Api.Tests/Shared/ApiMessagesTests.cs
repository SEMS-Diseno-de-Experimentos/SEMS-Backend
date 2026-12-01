using System.Globalization;
using Sems.Api.Shared.Localization;
using Xunit;

namespace Sems.Api.Tests.Shared;

/// <summary>Traduccion de los mensajes de la API (i18n, en_US y es_419).</summary>
public class ApiMessagesTests
{
    private static readonly CultureInfo Es = new("es-419");
    private static readonly CultureInfo En = new("en-US");

    [Fact]
    public void English_IsLeftAsWritten()
    {
        Assert.Equal("Invalid credentials", ApiMessages.Translate("Invalid credentials", En));
    }

    [Theory]
    [InlineData("Invalid credentials", "Credenciales inválidas")]
    [InlineData("is required", "es obligatorio")]
    [InlineData("current password is incorrect", "la contraseña actual es incorrecta")]
    public void Spanish_ExactMessages(string ingles, string espanol)
    {
        Assert.Equal(espanol, ApiMessages.Translate(ingles, Es));
    }

    [Theory]
    [InlineData("site_id is required", "site_id es obligatorio")]
    [InlineData("site '1234' not found", "local '1234' no encontrado")]
    [InlineData("external provider error: timeout", "error del proveedor externo: timeout")]
    public void Spanish_MessagesWithData_KeepTheData(string ingles, string espanol)
    {
        Assert.Equal(espanol, ApiMessages.Translate(ingles, Es));
    }

    [Fact]
    public void Spanish_FromPeru_IsAlsoTranslated()
    {
        Assert.Equal("Usuario no encontrado", ApiMessages.Translate("User not found", new CultureInfo("es-PE")));
    }

    [Fact]
    public void Spanish_UnknownMessage_FallsBackToEnglishRatherThanInventing()
    {
        Assert.Equal("something new happened", ApiMessages.Translate("something new happened", Es));
    }
}
