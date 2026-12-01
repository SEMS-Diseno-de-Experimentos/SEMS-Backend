using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sems.Api.Modules.Analytics.Domain.Model;
using Sems.Api.Shared.Analytics;
using Sems.Api.Shared.Events;
using Sems.Api.Shared.Persistence;

namespace Sems.Api.Modules.Analytics.Infrastructure;

public sealed class ProductEventConfig : IEntityTypeConfiguration<ProductEvent>
{
    public void Configure(EntityTypeBuilder<ProductEvent> b)
    {
        b.ToTable("an_product_events");
        b.HasKey(e => e.EventId);
        b.Property(e => e.Name).HasMaxLength(60).IsRequired();
        b.Property(e => e.PropertiesJson).HasColumnType("text").IsRequired();
        b.HasIndex(e => new { e.Name, e.OccurredAt });
        b.HasIndex(e => e.SiteId);
    }
}

/// <summary>Escribe los eventos de producto en <c>an_product_events</c>.</summary>
/// <remarks>
/// Un fallo al registrar no puede tumbar la operacion que lo origino: perder un
/// evento es peor que no medir, pero perder una lectura o un aviso por no poder
/// medirlo es mucho peor. Por eso el error se anota y se sigue.
/// </remarks>
public sealed class ProductEventLog : IProductEventLog
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly SemsDbContext _db;
    private readonly ILogger<ProductEventLog> _logger;

    public ProductEventLog(SemsDbContext db, ILogger<ProductEventLog> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task RecordAsync(string name, Guid? userId, Guid? siteId,
        IReadOnlyDictionary<string, object?>? properties = null, DateTime? occurredAt = null,
        CancellationToken ct = default)
    {
        var evento = ProductEvent.Record(name, userId, siteId,
            JsonSerializer.Serialize(properties ?? new Dictionary<string, object?>(), Json),
            occurredAt);
        try
        {
            _db.Add(evento);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
        {
            _db.Entry(evento).State = EntityState.Detached;
            _logger.LogWarning(ex, "No se pudo registrar el evento de producto {Name}", name);
        }
    }
}

/// <summary>Primer paso del embudo de activacion (G3).</summary>
public sealed class AccountRegisteredEventHandler : IDomainEventHandler<DomainEvents.UserRegistered>
{
    private readonly IProductEventLog _events;
    public AccountRegisteredEventHandler(IProductEventLog events) => _events = events;

    public Task HandleAsync(DomainEvents.UserRegistered e, CancellationToken ct = default) =>
        _events.RecordAsync(ProductEvents.AccountRegistered, e.UserId, null,
            new Dictionary<string, object?> { ["role"] = e.Role }, e.OccurredAt, ct);
}

/// <summary>Retencion y conversion de la prueba (G4).</summary>
public sealed class SubscriptionChangedEventHandler
    : IDomainEventHandler<DomainEvents.SubscriptionChanged>
{
    private readonly IProductEventLog _events;
    public SubscriptionChangedEventHandler(IProductEventLog events) => _events = events;

    public Task HandleAsync(DomainEvents.SubscriptionChanged e, CancellationToken ct = default) =>
        _events.RecordAsync(ProductEvents.SubscriptionChanged, e.UserId, null,
            new Dictionary<string, object?> { ["plan_name"] = e.PlanName, ["status"] = e.Status },
            e.OccurredAt, ct);
}

/// <summary>
/// Quien borra su cuenta deja de estar en los eventos: se quita el usuario y se
/// conserva el hecho, que ya no identifica a nadie (Ley 29733).
/// </summary>
public sealed class ProductEventsUserDeletedHandler : IDomainEventHandler<DomainEvents.UserDeleted>
{
    private readonly SemsDbContext _db;
    public ProductEventsUserDeletedHandler(SemsDbContext db) => _db = db;

    public Task HandleAsync(DomainEvents.UserDeleted e, CancellationToken ct = default) =>
        _db.Set<ProductEvent>().Where(p => p.UserId == e.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.UserId, (Guid?)null), ct);
}
