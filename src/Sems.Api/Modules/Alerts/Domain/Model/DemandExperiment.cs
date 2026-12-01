using Sems.Api.Shared.Errors;

namespace Sems.Api.Modules.Alerts.Domain.Model;

/// <summary>
/// Brazo del experimento al que cae un episodio (seccion 8.2.4 del informe).
/// </summary>
/// <remarks>
/// <para><see cref="NONE"/> no es un brazo: es el episodio de un local que no
/// esta en el piloto. Se registra igual porque alimenta las metricas de
/// producto, pero queda fuera del analisis del experimento.</para>
/// </remarks>
public enum ExperimentArm
{
    NONE,

    /// <summary>Se registra el episodio y no se avisa.</summary>
    CONTROL,

    /// <summary>Aviso con el texto actual: demanda medida frente a lo contratado.</summary>
    A,

    /// <summary>Aviso accionable: que zona reducir y cuantos kW hacen falta.</summary>
    B
}

/// <summary>
/// Un cruce del umbral de demanda con identidad propia: la unidad de analisis
/// de los experimentos E1 y E2.
/// </summary>
/// <remarks>
/// <para>Antes el sistema guardaba alertas sueltas. Sabia que a las 18:04 la
/// demanda llego a 104 kW y que aviso, pero no agrupaba ese cruce, el silencio
/// posterior y la recuperacion en una sola cosa. Sin ese agrupamiento no hay
/// forma de responder si el aviso provoco la bajada.</para>
///
/// <para>Las reglas salen de la definicion operativa de la seccion 8.2.3: el
/// episodio empieza en la primera lectura sobre el umbral y termina cuando dos
/// lecturas seguidas caen por debajo, o a los 60 minutos. Hay "reduccion a
/// tiempo" si alguna lectura cae por debajo dentro de los 30 minutos.</para>
///
/// <para>El reloj es el de las lecturas, no el del servidor: lo que se mide es
/// cuando bajo la demanda, no cuando llego el dato.</para>
/// </remarks>
public class DemandEpisode
{
    /// <summary>Ventana en la que una bajada cuenta como respuesta al aviso.</summary>
    public static readonly TimeSpan VentanaDeRespuesta = TimeSpan.FromMinutes(30);

    /// <summary>Duracion maxima: pasado esto el episodio se cierra solo.</summary>
    public static readonly TimeSpan DuracionMaxima = TimeSpan.FromMinutes(60);

    /// <summary>Lecturas seguidas por debajo que cierran el episodio.</summary>
    public const int LecturasParaCerrar = 2;

    public const string ExclusionPorSeguridad = "safety_cutoff";

    public Guid EpisodeId { get; private set; }
    public Guid SiteId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid DemandRuleId { get; private set; }

    public ExperimentArm Arm { get; private set; }

    public double ThresholdKw { get; private set; }
    public double ContractedKw { get; private set; }
    public double StartKw { get; private set; }
    public double PeakKw { get; private set; }

    public DateTime StartedAt { get; private set; }
    public DateTime LastReadingAt { get; private set; }

    public Guid? AlertId { get; private set; }
    public DateTime? AlertSentAt { get; private set; }
    public string? AlertChannel { get; private set; }
    public DateTime? AlertOpenedAt { get; private set; }

    /// <summary>Primera lectura por debajo del umbral dentro del episodio.</summary>
    public DateTime? RecoveredAt { get; private set; }

    public int ConsecutiveBelow { get; private set; }
    public DateTime? ClosedAt { get; private set; }

    public bool Excluded { get; private set; }
    public string? ExclusionReason { get; private set; }

    /// <summary>Si ya se registro que el brazo de control retuvo el aviso.</summary>
    public bool SuppressionRecorded { get; private set; }

    private DemandEpisode()
    {
    }

    public static DemandEpisode Open(DemandRule regla, ExperimentArm arm, double demandaKw,
        DateTime medidoEn)
    {
        if (demandaKw < regla.UmbralDeAvisoKw)
        {
            throw AppException.Validation("an episode starts at or above the warning threshold");
        }

        return new DemandEpisode
        {
            EpisodeId = Guid.NewGuid(),
            SiteId = regla.SiteId,
            UserId = regla.UserId,
            DemandRuleId = regla.DemandRuleId,
            Arm = arm,
            ThresholdKw = regla.UmbralDeAvisoKw,
            ContractedKw = regla.ContractedPowerKw,
            StartKw = demandaKw,
            PeakKw = demandaKw,
            StartedAt = medidoEn,
            LastReadingAt = medidoEn
        };
    }

    public bool IsOpen => ClosedAt is null;

    /// <summary>Si a esa hora el episodio ya deberia haberse cerrado por tiempo.</summary>
    public bool ExpiredAt(DateTime momento) => momento - StartedAt >= DuracionMaxima;

    /// <summary>Si en el experimento esta lectura debe quedarse sin aviso.</summary>
    public bool SilencesAlerts => Arm == ExperimentArm.CONTROL && !Excluded;

    /// <summary>Hubo bajada por debajo del umbral dentro de los 30 minutos.</summary>
    public bool RecoveredOnTime =>
        RecoveredAt is not null && RecoveredAt.Value - StartedAt <= VentanaDeRespuesta;

    /// <summary>
    /// Minutos desde el aviso (o desde el cruce, en control) hasta la bajada.
    /// </summary>
    public double? MinutesToRecovery =>
        RecoveredAt is null
            ? null
            : Math.Round((RecoveredAt.Value - (AlertSentAt ?? StartedAt)).TotalMinutes, 2);

    /// <summary>Anota una lectura. Devuelve true si con ella el episodio se recupero.</summary>
    public bool Registrar(double demandaKw, DateTime medidoEn)
    {
        if (!IsOpen)
        {
            return false;
        }

        // Las lecturas llegan casi siempre en orden; si una llega tarde no
        // retrocede la ultima hora vista, que es la que decide el cierre.
        if (medidoEn > LastReadingAt)
        {
            LastReadingAt = medidoEn;
        }
        PeakKw = Math.Max(PeakKw, demandaKw);

        if (demandaKw >= ThresholdKw)
        {
            ConsecutiveBelow = 0;
            return false;
        }

        ConsecutiveBelow++;
        var recienRecuperado = RecoveredAt is null;
        RecoveredAt ??= medidoEn;
        if (ConsecutiveBelow >= LecturasParaCerrar)
        {
            ClosedAt = medidoEn;
        }
        return recienRecuperado;
    }

    /// <summary>Cierra por tiempo: llego a los 60 minutos sin dos lecturas bajas.</summary>
    public void CerrarPorTiempo()
    {
        if (IsOpen)
        {
            ClosedAt = StartedAt + DuracionMaxima;
        }
    }

    public void AnotarAviso(Guid alertId, DateTime enviadoEn, string canal)
    {
        // Solo cuenta el primero: es el que puede provocar la respuesta que se
        // mide. Los siguientes (escalar a EXCEEDED) son del mismo episodio.
        if (AlertSentAt is not null)
        {
            return;
        }
        AlertId = alertId;
        AlertSentAt = enviadoEn;
        AlertChannel = canal;
    }

    /// <summary>
    /// Devuelve los segundos desde el envio si es la primera apertura, o null si
    /// ya estaba abierta o nunca se envio.
    /// </summary>
    public double? AnotarApertura(DateTime abiertoEn)
    {
        if (AlertSentAt is null || AlertOpenedAt is not null)
        {
            return null;
        }
        AlertOpenedAt = abiertoEn;
        return Math.Max(0, Math.Round((abiertoEn - AlertSentAt.Value).TotalSeconds));
    }

    public void AnotarSupresion() => SuppressionRecorded = true;

    /// <summary>
    /// Corte de seguridad de la seccion 8.2.4: si un episodio de control pasa
    /// del 100 % de lo contratado se avisa igual, y el episodio sale del
    /// analisis porque ya no es un control limpio.
    /// </summary>
    public bool RequiereCorteDeSeguridad(double demandaKw) =>
        Arm == ExperimentArm.CONTROL && !Excluded && demandaKw > ContractedKw;

    public void Excluir(string motivo)
    {
        Excluded = true;
        ExclusionReason = motivo;
    }
}

/// <summary>
/// Consentimiento de un local para entrar al piloto.
/// </summary>
/// <remarks>
/// <para>Es requisito etico del diseno (seccion 8.2.4): en el brazo de control
/// se retiene el aviso, y eso solo es aceptable si el responsable lo acepto por
/// escrito sabiendo que una parte de los avisos no le llegara. Por eso nadie
/// entra al experimento por defecto, y salir es inmediato.</para>
/// </remarks>
public class ExperimentEnrollment
{
    public Guid SiteId { get; private set; }
    public Guid ConsentedByUserId { get; private set; }
    public DateTime ConsentedAt { get; private set; }
    public DateTime? WithdrawnAt { get; private set; }

    private ExperimentEnrollment()
    {
    }

    public static ExperimentEnrollment Consent(Guid siteId, Guid userId) => new()
    {
        SiteId = siteId,
        ConsentedByUserId = userId,
        ConsentedAt = DateTime.UtcNow
    };

    public bool Active => WithdrawnAt is null;

    public void Withdraw() => WithdrawnAt ??= DateTime.UtcNow;

    /// <summary>Volver a entrar renueva el consentimiento con quien lo da ahora.</summary>
    public void Renew(Guid userId)
    {
        ConsentedByUserId = userId;
        ConsentedAt = DateTime.UtcNow;
        WithdrawnAt = null;
    }
}
