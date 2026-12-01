using System.Globalization;
using System.Text.RegularExpressions;

namespace Sems.Api.Shared.Localization;

/// <summary>
/// Traduce los mensajes de la API al idioma que pide el cliente.
/// </summary>
/// <remarks>
/// <para>El ingles es el idioma por defecto de la solucion, como exige el
/// enunciado; el espanol latinoamericano (es-419) se sirve cuando el cliente lo
/// pide con <c>Accept-Language</c>.</para>
///
/// <para>Los mensajes se escriben en ingles en el codigo y se traducen al
/// salir, en un solo lugar. Ponerlos en archivos de recursos obligaria a tocar
/// las 126 llamadas que lanzan errores, y que el texto en ingles siga siendo la
/// clave permite leer el codigo y los registros sin abrir otro archivo.</para>
///
/// <para>Un mensaje sin traduccion se devuelve en ingles: es preferible a
/// inventarle una o devolver una clave vacia.</para>
/// </remarks>
public static class ApiMessages
{
    private static readonly Dictionary<string, string> Espanol = new(StringComparer.Ordinal)
    {
        ["Account is not verified yet"] = "La cuenta aún no está verificada",
        ["Current cannot be negative."] = "La corriente no puede ser negativa.",
        ["Email already exists"] = "El correo ya está registrado",
        ["Frequency must be between 45 and 65 Hz."] = "La frecuencia debe estar entre 45 y 65 Hz.",
        ["Goal cannot be negative"] = "La meta no puede ser negativa",
        ["Google has not verified that email address"] = "Google no ha verificado ese correo",
        ["Google sign-in is not configured"] = "El inicio de sesión con Google no está configurado",
        ["Google token is not valid"] = "El token de Google no es válido",
        ["Google token was issued for another application"] = "El token de Google se emitió para otra aplicación",
        ["Invalid credentials"] = "Credenciales inválidas",
        ["Invalid or unknown token"] = "Token inválido o desconocido",
        ["Invalid refresh token"] = "Token de renovación inválido",
        ["Power watts cannot be negative."] = "La potencia no puede ser negativa.",
        ["Refresh token expired"] = "El token de renovación expiró",
        ["Refresh token was revoked"] = "El token de renovación fue revocado",
        ["Token expired"] = "El token expiró",
        ["Token was already used"] = "El token ya fue usado",
        ["User not found"] = "Usuario no encontrado",
        ["Voltage cannot be negative."] = "El voltaje no puede ser negativo.",
        ["a SUPERVISOR must be assigned to a site"] = "un SUPERVISOR debe estar asignado a un local",
        ["a device with that external_device_code already exists"] = "ya existe un dispositivo con ese external_device_code",
        ["a site with that site_code already exists in this organization"] = "ya existe un local con ese site_code en esta organización",
        ["alert not found"] = "alerta no encontrada",
        ["amount must be greater than zero"] = "el monto debe ser mayor que cero",
        ["an ORG_ADMIN cannot be limited to a single site"] = "un ORG_ADMIN no puede limitarse a un solo local",
        ["an archived organization cannot be reactivated"] = "una organización archivada no puede reactivarse",
        ["an organization with that tax_id already exists"] = "ya existe una organización con ese RUC",
        ["binding is already unlinked"] = "el vínculo ya está desvinculado",
        ["binding not found"] = "vínculo no encontrado",
        ["configuration not found"] = "configuración no encontrada",
        ["connection_protocol is invalid"] = "connection_protocol no es válido",
        ["consumption and demand cannot be negative"] = "el consumo y la demanda no pueden ser negativos",
        ["contracted_power_kw must be greater than zero"] = "contracted_power_kw debe ser mayor que cero",
        ["current password is incorrect"] = "la contraseña actual es incorrecta",
        ["device already has an active binding"] = "el dispositivo ya tiene un vínculo activo",
        ["device not found"] = "dispositivo no encontrado",
        ["either email or user_id is required"] = "se requiere el correo o el user_id",
        ["email address is invalid"] = "el correo no es válido",
        ["floor_area_m2 must be greater than zero"] = "floor_area_m2 debe ser mayor que cero",
        ["full_name must be at most 120 characters"] = "full_name debe tener como máximo 120 caracteres",
        ["invalid alert severity"] = "severidad de alerta inválida",
        ["invalid alert type"] = "tipo de alerta inválido",
        ["invalid amount"] = "monto inválido",
        ["invalid binding status"] = "estado de vínculo inválido",
        ["invalid currency"] = "moneda inválida",
        ["invalid device status transition"] = "cambio de estado de dispositivo inválido",
        ["invalid device status"] = "estado de dispositivo inválido",
        ["invalid meter status"] = "estado de medidor inválido",
        ["invalid stripe signature"] = "firma de Stripe inválida",
        ["invalid subscription status"] = "estado de suscripción inválido",
        ["invalid identifier format"] = "formato de identificador inválido",
        ["invoice not found"] = "factura no encontrada",
        ["max_inactive_minutes must be greater than zero"] = "max_inactive_minutes debe ser mayor que cero",
        ["membership not found"] = "membresía no encontrada",
        ["organization not found"] = "organización no encontrada",
        ["password must be at least 8 characters"] = "la contraseña debe tener al menos 8 caracteres",
        ["payment method not found"] = "método de pago no encontrado",
        ["payment not found"] = "pago no encontrado",
        ["plan not found"] = "plan no encontrado",
        ["removed devices cannot be linked"] = "los dispositivos retirados no se pueden vincular",
        ["removed devices cannot be updated"] = "los dispositivos retirados no se pueden actualizar",
        ["removed devices cannot update configuration"] = "los dispositivos retirados no pueden cambiar su configuración",
        ["role is invalid"] = "el rol no es válido",
        ["segment must be one of RETAIL_CHAIN, INDEPENDENT"] = "segment debe ser RETAIL_CHAIN o INDEPENDENT",
        ["site not found or not active"] = "local no encontrado o inactivo",
        ["site not found"] = "local no encontrado",
        ["stripe webhook is not configured"] = "el webhook de Stripe no está configurado",
        ["subscription cannot be cancelled from current status"] = "la suscripción no se puede cancelar desde su estado actual",
        ["subscription cannot change plan from current status"] = "la suscripción no puede cambiar de plan desde su estado actual",
        ["subscription not found for stripe id"] = "no hay suscripción para ese identificador de Stripe",
        ["subscription not found"] = "suscripción no encontrada",
        ["success_url and cancel_url are required"] = "success_url y cancel_url son obligatorios",
        ["tax_id must be 11 digits"] = "el RUC debe tener 11 dígitos",
        ["the membership does not belong to that organization"] = "la membresía no pertenece a esa organización",
        ["the new password must be different from the current one"] = "la nueva contraseña debe ser distinta de la actual",
        ["the organization is not active"] = "la organización no está activa",
        ["the organization would be left without an administrator"] = "la organización se quedaría sin administrador",
        ["the requested user is not the authenticated one"] = "el usuario pedido no es el autenticado",
        ["the resource does not belong to the authenticated user"] = "el recurso no pertenece al usuario autenticado",
        ["the site does not belong to this organization"] = "el local no pertenece a esta organización",
        ["the site is not active"] = "el local no está activo",
        ["the zone does not belong to the given site"] = "la zona no pertenece al local indicado",
        ["the zone does not belong to this device's site"] = "la zona no pertenece al local de este dispositivo",
        ["there are no plans to start a trial on"] = "no hay planes para iniciar una prueba",
        ["this account already used its free trial; choose a plan through checkout"] = "esta cuenta ya usó su prueba gratis; elige un plan en el pago",
        ["this action requires an organization administrator"] = "esta acción requiere un administrador de la organización",
        ["token does not carry a valid user identifier"] = "el token no lleva un identificador de usuario válido",
        ["unauthorized resource"] = "recurso no autorizado",
        ["unsupported operator"] = "operador no soportado",
        ["user not found"] = "usuario no encontrado",
        ["warning_percent must be between 1 and 100"] = "warning_percent debe estar entre 1 y 100",
        ["zone not found"] = "zona no encontrada",
        ["unexpected error"] = "error inesperado",
        ["to move to a higher plan or end the free trial, pay through checkout"] = "para pasar a un plan superior o terminar la prueba gratis, paga en el checkout",
        ["the free trial is on the Básico plan; pay through checkout to start on another one"] = "la prueba gratis es del plan Básico; paga en el checkout para empezar en otro",
        ["consent is required: part of the alerts for this site will be withheld during the pilot"] = "se requiere consentimiento: durante el piloto se retendrá parte de los avisos de este local",
        ["episode not found"] = "episodio no encontrado",
        ["only the experiment analysts can see the results"] = "solo los analistas del experimento pueden ver los resultados",
        ["an episode starts at or above the warning threshold"] = "un episodio empieza en el umbral de aviso o por encima",
        ["is required"] = "es obligatorio",
        ["must be at least 8 characters"] = "debe tener al menos 8 caracteres",
        ["must be a valid email"] = "debe ser un correo válido",
        ["must be at most 120 characters"] = "debe tener como máximo 120 caracteres",
        ["One or more validation errors occurred."] = "Hay uno o más errores de validación.",
    };

    // Mensajes con datos dentro. El dato se conserva tal cual.
    private static readonly (Regex Patron, string Plantilla)[] Patrones =
    {
        (new Regex("^(\\w+) is required$"), "{0} es obligatorio"),
        (new Regex("^(\\w+) is not a valid identifier$"), "{0} no es un identificador válido"),
        (new Regex("^(\\w+) is invalid$"), "{0} no es válido"),
        (new Regex("^site '(.+)' not found$"), "local '{0}' no encontrado"),
        (new Regex("^Alert '(.+)' not found$"), "alerta '{0}' no encontrada"),
        (new Regex("^Anomaly '(.+)' not found$"), "anomalía '{0}' no encontrada"),
        (new Regex("^Consumption '(.+)' not found$"), "consumo '{0}' no encontrado"),
        (new Regex("^Meter '(.+)' not found$"), "medidor '{0}' no encontrado"),
        (new Regex("^Reading '(.+)' not found$"), "lectura '{0}' no encontrada"),
        (new Regex("^Recommendation '(.+)' not found$"), "recomendación '{0}' no encontrada"),
        (new Regex("^Meter '(.+)' is already registered$"), "el medidor '{0}' ya está registrado"),
        (new Regex("^No readings for meter '(.+)'$"), "no hay lecturas del medidor '{0}'"),
        (new Regex("^No readings found for device '(.+)'$"), "no hay lecturas del dispositivo '{0}'"),
        (new Regex("^no account is registered with '(.+)'$"), "no hay ninguna cuenta registrada con '{0}'"),
        (new Regex("^unsupported operator: (.+)$"), "operador no soportado: {0}"),
        (new Regex("^external provider error: (.+)$"), "error del proveedor externo: {0}"),
        (new Regex("^name must be one of: (.+)$"), "name debe ser uno de: {0}"),
        (new Regex("^property '(.+)' could identify a person and is not accepted$"),
            "la propiedad '{0}' podría identificar a una persona y no se acepta"),
    };

    /// <summary>Si la cultura de la peticion es espanol, en cualquier variante.</summary>
    public static bool IsSpanish(CultureInfo cultura) => cultura.TwoLetterISOLanguageName == "es";

    public static string Translate(string mensaje, CultureInfo cultura)
    {
        if (!IsSpanish(cultura) || string.IsNullOrEmpty(mensaje))
        {
            return mensaje;
        }
        if (Espanol.TryGetValue(mensaje, out var traducido))
        {
            return traducido;
        }
        foreach (var (patron, plantilla) in Patrones)
        {
            var m = patron.Match(mensaje);
            if (m.Success)
            {
                return string.Format(CultureInfo.InvariantCulture, plantilla, m.Groups[1].Value);
            }
        }
        return mensaje;
    }

    /// <summary>Atajo con la cultura de la peticion en curso.</summary>
    public static string Translate(string mensaje) => Translate(mensaje, CultureInfo.CurrentUICulture);
}
