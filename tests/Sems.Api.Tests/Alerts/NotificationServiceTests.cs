using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sems.Api.Modules.Alerts.Application;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Modules.Alerts.Domain.Services;
using Xunit;

namespace Sems.Api.Tests.Alerts;

/// <summary>
/// Que alerta queda asociada a cada correo en la bitacora.
/// </summary>
public class NotificationServiceTests
{
    private readonly INotificationLogRepository _logs = Substitute.For<INotificationLogRepository>();
    private readonly IAlertRepository _alerts = Substitute.For<IAlertRepository>();
    private readonly NotificationService _service;

    public NotificationServiceTests()
    {
        _logs.SaveAsync(Arg.Any<NotificationLog>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<NotificationLog>());
        _service = new NotificationService(Substitute.For<IEmailSender>(), _logs, _alerts,
            NullLogger<NotificationService>.Instance);
    }

    [Fact]
    public async Task SendEmailAsync_AlertOfThisModule_IsLinkedInTheLog()
    {
        var alerta = Alert.Raise(Guid.NewGuid(), null, null, null, "DEMAND", "t", "m",
            "WARNING", "OPEN", DateTime.UtcNow);
        _alerts.FindByIdAsync(alerta.AlertId, Arg.Any<CancellationToken>()).Returns(alerta);

        await _service.SendEmailAsync(alerta.AlertId, "gerente@ejemplo.com", "s", "b");

        await _logs.Received(1).SaveAsync(Arg.Is<NotificationLog>(l => l.AlertId == alerta.AlertId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendEmailAsync_EnergyConsumptionAlert_IsLoggedWithoutTheForeignId()
    {
        // El id de una alerta de consumo de energia no esta en al_alerts: guardarlo
        // viola la clave foranea de la bitacora.
        await _service.SendEmailAsync(Guid.NewGuid(), "gerente@ejemplo.com", "s", "b");

        await _logs.Received(1).SaveAsync(
            Arg.Is<NotificationLog>(l => l.AlertId == null && l.Recipient == "gerente@ejemplo.com"),
            Arg.Any<CancellationToken>());
    }
}
