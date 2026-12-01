using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sems.Api.Modules.Alerts.Domain.Model;
using Sems.Api.Modules.Alerts.Domain.Repositories;
using Sems.Api.Shared.Persistence;

namespace Sems.Api.Modules.Alerts.Infrastructure;

public sealed class DemandEpisodeConfig : IEntityTypeConfiguration<DemandEpisode>
{
    public void Configure(EntityTypeBuilder<DemandEpisode> b)
    {
        b.ToTable("al_demand_episodes");
        b.HasKey(e => e.EpisodeId);
        b.Property(e => e.Arm).HasConversion<string>().HasMaxLength(10);
        b.Property(e => e.AlertChannel).HasMaxLength(20);
        b.Property(e => e.ExclusionReason).HasMaxLength(40);
        // Los calculados no se guardan: salen de las fechas, y guardarlos
        // permitiria que dijeran otra cosa que ellas.
        b.Ignore(e => e.IsOpen);
        b.Ignore(e => e.SilencesAlerts);
        b.Ignore(e => e.RecoveredOnTime);
        b.Ignore(e => e.MinutesToRecovery);
        b.HasIndex(e => new { e.DemandRuleId, e.ClosedAt });
        b.HasIndex(e => new { e.Arm, e.StartedAt });
        b.HasIndex(e => e.SiteId);

        // La regla puede borrarse; el episodio ya ocurrio y es un dato del
        // experimento, asi que no se va con ella. Sin clave foranea a proposito.
    }
}

public sealed class ExperimentEnrollmentConfig : IEntityTypeConfiguration<ExperimentEnrollment>
{
    public void Configure(EntityTypeBuilder<ExperimentEnrollment> b)
    {
        b.ToTable("al_experiment_enrollments");
        b.HasKey(e => e.SiteId);
        b.Ignore(e => e.Active);
    }
}

public sealed class DemandEpisodeRepository : IDemandEpisodeRepository
{
    private readonly SemsDbContext _db;
    public DemandEpisodeRepository(SemsDbContext db) => _db = db;

    public async Task<DemandEpisode> SaveAsync(DemandEpisode e, CancellationToken ct = default)
    {
        if (_db.Entry(e).State == EntityState.Detached) _db.Add(e);
        await _db.SaveChangesAsync(ct);
        return e;
    }

    public Task<DemandEpisode?> FindByIdAsync(Guid episodeId, CancellationToken ct = default) =>
        _db.Set<DemandEpisode>().FirstOrDefaultAsync(e => e.EpisodeId == episodeId, ct);

    public Task<DemandEpisode?> FindOpenByRuleAsync(Guid demandRuleId, CancellationToken ct = default) =>
        _db.Set<DemandEpisode>()
            .Where(e => e.DemandRuleId == demandRuleId && e.ClosedAt == null)
            .OrderByDescending(e => e.StartedAt)
            .FirstOrDefaultAsync(ct);

    public Task<List<DemandEpisode>> FindExperimentalAsync(DateTime from, DateTime to,
        CancellationToken ct = default) =>
        _db.Set<DemandEpisode>()
            .Where(e => e.Arm != ExperimentArm.NONE && e.StartedAt >= from && e.StartedAt < to)
            .OrderBy(e => e.StartedAt)
            .ToListAsync(ct);
}

public sealed class ExperimentEnrollmentRepository : IExperimentEnrollmentRepository
{
    private readonly SemsDbContext _db;
    public ExperimentEnrollmentRepository(SemsDbContext db) => _db = db;

    public async Task<ExperimentEnrollment> SaveAsync(ExperimentEnrollment e, CancellationToken ct = default)
    {
        if (_db.Entry(e).State == EntityState.Detached) _db.Add(e);
        await _db.SaveChangesAsync(ct);
        return e;
    }

    public Task<ExperimentEnrollment?> FindBySiteAsync(Guid siteId, CancellationToken ct = default) =>
        _db.Set<ExperimentEnrollment>().FirstOrDefaultAsync(e => e.SiteId == siteId, ct);

    public Task<int> CountActiveAsync(CancellationToken ct = default) =>
        _db.Set<ExperimentEnrollment>().CountAsync(e => e.WithdrawnAt == null, ct);
}
