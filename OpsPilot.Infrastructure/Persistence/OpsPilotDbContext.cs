
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OpsPilot.Application.Realtime;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using OpsPilot.Infrastructure.Security;
using OpsPilot.Domain.Entities;

namespace OpsPilot.Infrastructure.Persistence;

public class OpsPilotDbContext : IdentityDbContext<OperatorUser>
{
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<RefreshGrant> RefreshGrants => Set<RefreshGrant>();
    public DbSet<ServiceApiKey> ServiceApiKeys => Set<ServiceApiKey>();
    public DbSet<SecurityAuditEvent> SecurityAuditEvents => Set<SecurityAuditEvent>();
    private readonly IOperationsPublisher? publisher;
    private readonly ILogger<OpsPilotDbContext>? logger;

    public OpsPilotDbContext(DbContextOptions<OpsPilotDbContext> options,
        IOperationsPublisher? publisher = null, ILogger<OpsPilotDbContext>? logger = null) : base(options)
    {
        this.publisher = publisher;
        this.logger = logger;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        // An outer transaction can still roll back after SaveChanges. Never advertise those writes.
        List<OperationEvent>? pending = null;
        if (publisher != null && Database.CurrentTransaction == null && System.Transactions.Transaction.Current == null)
        {
            try { pending = OperationChanges.Capture(this); }
            catch (Exception) { logger?.LogWarning("Could not collect operation events."); }
        }

        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (saved > 0 && pending is { Count: > 0 })
        {
            try { publisher!.Publish(pending); }
            catch (Exception) { logger?.LogWarning("Operation notification failed after commit."); }
        }
        return saved;
    }

    public DbSet<MonitoredService> MonitoredServices
        => Set<MonitoredService>();

    public DbSet<ServiceDependency> ServiceDependencies
        => Set<ServiceDependency>();

    public DbSet<HealthCheck> HealthChecks
        => Set<HealthCheck>();

    public DbSet<Incident> Incidents
        => Set<Incident>();

    public DbSet<Alert> Alerts
        => Set<Alert>();

    public DbSet<ApplicationLog> ApplicationLogs
        => Set<ApplicationLog>();

    public DbSet<IncidentTimeline> IncidentTimelines
        => Set<IncidentTimeline>();

    public DbSet<RootCauseAnalysis> RootCauseAnalyses
        => Set<RootCauseAnalysis>();

    public DbSet<CopilotConversation> CopilotConversations => Set<CopilotConversation>();
    public DbSet<CopilotTurn> CopilotTurns => Set<CopilotTurn>();

    protected override void OnModelCreating(
        ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<OperatorUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
        modelBuilder.Entity<UserSession>().HasIndex(x => new { x.UserId, x.ExpiresAt });
        modelBuilder.Entity<ServiceApiKey>().HasIndex(x => x.KeyHash).IsUnique();
        modelBuilder.Entity<SecurityAuditEvent>().HasIndex(x => x.CreatedAt);

        modelBuilder.Entity<CopilotConversation>(entity =>
        {
            entity.Property(x => x.OwnerUserId).HasMaxLength(450);
            entity.Property(x => x.DataVersion).IsConcurrencyToken();
            entity.HasIndex(x => new { x.IncidentId, x.CreatedAt });
            entity.HasOne<Incident>().WithMany().HasForeignKey(x => x.IncidentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CopilotTurn>(entity =>
        {
            entity.Property(x => x.Question).HasMaxLength(1000);
            entity.Property(x => x.Topic).HasMaxLength(40);
            entity.HasIndex(x => new { x.ConversationId, x.Sequence }).IsUnique();
            entity.HasOne<CopilotConversation>().WithMany().HasForeignKey(x => x.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Monitored Services
        modelBuilder.Entity<MonitoredService>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(x => x.Environment)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(x => x.Description)
                .HasMaxLength(1000);

            entity.Property(x => x.HealthCheckUrl)
                .HasMaxLength(2048);

            entity.Property(x => x.OwnerTeam)
                .HasMaxLength(150);

            entity.HasIndex(x => new
            {
                x.Name,
                x.Environment
            }).IsUnique();

            entity.HasIndex(x => x.Status);

            entity.HasIndex(x => new
            {
                x.IsActive,
                x.LastCheckedAt
            });
        });

        // Service Dependencies
        modelBuilder.Entity<ServiceDependency>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasOne(x => x.Service)
                .WithMany(x => x.Dependencies)
                .HasForeignKey(x => x.ServiceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.DependsOnService)
                .WithMany(x => x.DependentServices)
                .HasForeignKey(x => x.DependsOnServiceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(x => new
            {
                x.ServiceId,
                x.DependsOnServiceId
            }).IsUnique();

            entity.ToTable(table =>
                table.HasCheckConstraint(
                    "CK_ServiceDependency_NoSelfReference",
                    "[ServiceId] <> [DependsOnServiceId]"));
        });

        // Health Checks
        modelBuilder.Entity<HealthCheck>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasOne(x => x.Service)
                .WithMany(x => x.HealthChecks)
                .HasForeignKey(x => x.ServiceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(x => new
            {
                x.ServiceId,
                x.CheckedAt
            });

            entity.Property(x => x.ErrorMessage)
                .HasMaxLength(2000);
        });

        // Incidents
        modelBuilder.Entity<Incident>(entity =>
        {
            entity.HasKey(x => x.Id);

            // Reject stale transitions in the same transaction as their timeline writes.
            entity.Property(x => x.Status).IsConcurrencyToken();
            entity.Property(x => x.IncidentNumber)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(x => x.Title)
                .IsRequired()
                .HasMaxLength(250);

            entity.Property(x => x.AssignedTeam)
                .HasMaxLength(150);

            entity.HasIndex(x => x.IncidentNumber)
                .IsUnique();

            entity.HasIndex(x => new
            {
                x.Status,
                x.Severity
            });

            entity.HasIndex(x => x.DetectedAt);

            entity.HasOne(x => x.Service)
                .WithMany(x => x.Incidents)
                .HasForeignKey(x => x.ServiceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Alerts
        modelBuilder.Entity<Alert>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.Title)
                .IsRequired()
                .HasMaxLength(250);

            entity.Property(x => x.Message)
                .IsRequired();

            entity.Property(x => x.Fingerprint)
                .IsRequired()
                .HasMaxLength(128);

            entity.HasIndex(x => new
            {
                x.ServiceId,
                x.Fingerprint,
                x.Status
            });

            entity.HasOne(x => x.Service)
                .WithMany(x => x.Alerts)
                .HasForeignKey(x => x.ServiceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Incident)
                .WithMany(x => x.Alerts)
                .HasForeignKey(x => x.IncidentId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Application Logs
        modelBuilder.Entity<ApplicationLog>(entity =>
        {
            entity.HasKey(x => x.Id);

            // SQL Server datetime2 stores the UTC clock value without DateTimeKind.
            entity.Property(x => x.LoggedAt)
                .HasConversion(
                    value => value,
                    value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

            entity.Property(x => x.ErrorFingerprint)
                .HasMaxLength(64).IsUnicode(false).IsConcurrencyToken();

            entity.HasIndex(x => new { x.ErrorFingerprint, x.LoggedAt })
                .HasFilter("[ErrorFingerprint] IS NOT NULL");

            // Match the pending work query. Include the null-tested column in the index.
            entity.HasIndex(x => new { x.CreatedAt, x.Id, x.ErrorFingerprint })
                .HasFilter("[ErrorFingerprint] IS NULL AND [Level] >= 5");

            entity.Property(x => x.Message)
                .IsRequired();

            entity.Property(x => x.TraceId)
                .HasMaxLength(128);

            entity.Property(x => x.CorrelationId)
                .HasMaxLength(128);

            entity.Property(x => x.Source)
                .HasMaxLength(250);

            entity.HasIndex(x => new
            {
                x.ServiceId,
                x.LoggedAt
            });

            entity.HasIndex(x => x.TraceId);

            entity.HasIndex(x => x.CorrelationId);

            entity.HasIndex(x => new
            {
                x.Level,
                x.LoggedAt
            });

            entity.HasOne(x => x.Service)
                .WithMany(x => x.Logs)
                .HasForeignKey(x => x.ServiceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Incident Timeline
        modelBuilder.Entity<IncidentTimeline>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.EventType)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(x => x.Description)
                .IsRequired();

            entity.HasIndex(x => new
            {
                x.IncidentId,
                x.OccurredAt
            });

            entity.HasOne(x => x.Incident)
                .WithMany(x => x.Timeline)
                .HasForeignKey(x => x.IncidentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Root Cause Analysis
        modelBuilder.Entity<RootCauseAnalysis>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.AnalysisMethod)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(x => x.Summary)
                .IsRequired();

            entity.Property(x => x.ConfidenceScore)
                .HasPrecision(5, 2);

            entity.Property(x => x.AnalysisKey).HasMaxLength(64).IsUnicode(false);
            entity.HasIndex(x => new { x.IncidentId, x.AnalysisKey })
                .IsUnique().HasFilter("[AnalysisKey] IS NOT NULL");
            entity.HasIndex(x => new { x.IncidentId, x.EvidenceCutoff });

            entity.HasIndex(x => new
            {
                x.IncidentId,
                x.AnalyzedAt
            });

            entity.HasOne(x => x.Incident)
                .WithMany()
                .HasForeignKey(x => x.IncidentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SuspectedService)
                .WithMany()
                .HasForeignKey(x => x.SuspectedServiceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
