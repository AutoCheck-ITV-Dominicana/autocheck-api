// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

// AutoCheck academic prototype, SRS 1.1; RD-04, RF-INS-01, RS-03.
using AutoCheck.Api.Features.Auth.RegistrarCiudadano;

namespace AutoCheck.Api.Infrastructure.Data;

public sealed class AutoCheckDb(DbContextOptions<AutoCheckDb> options, IHttpContextAccessor? accessor = null) : DbContext(options)
{
    public DbSet<UserAccount> Users => Set<UserAccount>();
    internal DbSet<PendingCitizenRegistration> PendingCitizenRegistrations => Set<PendingCitizenRegistration>();
    public DbSet<AccountLock> AccountLocks => Set<AccountLock>();
    public DbSet<AppSession> Sessions => Set<AppSession>();
    public DbSet<PasswordResetOperation> PasswordResets => Set<PasswordResetOperation>();
    public DbSet<CatalogItem> Catalog => Set<CatalogItem>();
    public DbSet<CatalogRequest> CatalogRequests => Set<CatalogRequest>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Center> Centers => Set<Center>();
    public DbSet<Ramp> Ramps => Set<Ramp>();
    public DbSet<CenterSchedule> Schedules => Set<CenterSchedule>();
    public DbSet<BookingBlock> Blocks => Set<BookingBlock>();
    public DbSet<PaymentAttempt> Payments => Set<PaymentAttempt>();
    public DbSet<PaymentEvent> PaymentEvents => Set<PaymentEvent>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<InspectionRule> Rules => Set<InspectionRule>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<Certificate> Certificates => Set<Certificate>();
    public DbSet<AuditEvent> Audit => Set<AuditEvent>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> Idempotency => Set<IdempotencyRecord>();
    public DbSet<DailyMetric> Metrics => Set<DailyMetric>();
    public DbSet<AnomalyAlert> Alerts => Set<AnomalyAlert>();
    public DbSet<AggregationState> Aggregation => Set<AggregationState>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var address = accessor?.HttpContext?.Connection.RemoteIpAddress;
        foreach (var entry in ChangeTracker.Entries<AuditEvent>().Where(x => x.State == EntityState.Added && x.Entity.Ip == null))
        {
            entry.Entity.Ip = address;
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("autocheck");
        modelBuilder.Entity<Features.Chatbot.Common.GeminiQuotaReservation>().HasIndex(x => x.ReservedAt);
        modelBuilder.Entity<UserAccount>().Property(x => x.Version).IsConcurrencyToken().HasDefaultValue(1L);
        modelBuilder.Entity<Vehicle>().Property(x => x.Version).IsConcurrencyToken().HasDefaultValue(1L);
        modelBuilder.Entity<AuditEvent>().Property(x => x.Before).HasColumnType("jsonb");
        modelBuilder.Entity<AuditEvent>().Property(x => x.After).HasColumnType("jsonb");
        modelBuilder.Entity<Vehicle>().HasIndex(x => new { x.OwnerId, x.ArchivedAt, x.Id });
        modelBuilder.Entity<Certificate>().HasIndex(x => new { x.OwnerId, x.Issued, x.Id });
        modelBuilder.Entity<AuditEvent>().HasIndex(x => new { x.At, x.Id });
        modelBuilder.Entity<UserAccount>().HasIndex(x => x.AuthId).IsUnique();
        modelBuilder.Entity<UserAccount>().HasIndex(x => x.Email).IsUnique();
        modelBuilder.Entity<PendingCitizenRegistration>(registration =>
        {
            registration.ToTable("PendingCitizenRegistration");
            registration.HasKey(x => x.Cedula);
            registration.Property(x => x.Cedula).HasMaxLength(13);
            registration.Property(x => x.Email).HasMaxLength(254);
            registration.HasIndex(x => x.Email).IsUnique();
        });
        modelBuilder.Entity<UserAccount>().HasIndex(x => x.Cedula).IsUnique().HasFilter("\"Cedula\" IS NOT NULL");
        modelBuilder.Entity<UserAccount>().Property(x => x.Cedula).HasMaxLength(13);
        modelBuilder.Entity<UserAccount>().ToTable(table => table.HasCheckConstraint("valid_cedula",
            """ "Cedula" ~ '^[0-9]{3}-[0-9]{7}-[0-9]$' """.Trim()));
        modelBuilder.Entity<UserAccount>().Property(x => x.Email).HasMaxLength(254);
        modelBuilder.Entity<UserAccount>().HasOne<Center>().WithMany().HasForeignKey(x => x.CenterId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AccountLock>().HasKey(x => x.Email);
        modelBuilder.Entity<AppSession>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PasswordResetOperation>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PasswordResetOperation>().HasIndex(x => x.UserId).IsUnique().HasFilter("\"State\" = 'PENDING'");
        modelBuilder.Entity<PasswordResetOperation>().Property(x => x.State).HasMaxLength(24);
        modelBuilder.Entity<PasswordResetOperation>().ToTable(table => table.HasCheckConstraint("valid_password_reset_state",
            "(\"State\" = 'PENDING' AND \"Finished\" IS NULL) OR (\"State\" IN ('COMPLETED', 'REJECTED', 'REVOKED_UNCERTAIN') AND \"Finished\" IS NOT NULL)"));
        modelBuilder.Entity<CatalogItem>(catalog =>
        {
            catalog.Property(x => x.Active).HasDefaultValue(true);
            catalog.Property(x => x.SearchName).HasMaxLength(160);
            catalog.HasIndex(x => new { x.Type, x.ParentId, x.SearchName })
                .IsUnique().AreNullsDistinct(false).HasFilter("\"SearchName\" IS NOT NULL");
        });
        modelBuilder.Entity<CatalogRequest>(request =>
        {
            request.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            request.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Restrict);
            request.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
            request.HasIndex(x => new { x.OwnerId, x.CreatedAt, x.Id });
            request.HasIndex(x => new { x.OwnerId, x.Type, x.SearchName, x.BrandKey })
                .IsUnique().HasFilter("\"Status\" = 'PENDIENTE'");
        });
        modelBuilder.Entity<Vehicle>().HasIndex(x => x.Vin).IsUnique();
        modelBuilder.Entity<Vehicle>().HasIndex(x => x.Plate).IsUnique();
        modelBuilder.Entity<Vehicle>().HasIndex(x => x.OwnerId);
        modelBuilder.Entity<Vehicle>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Vehicle>().HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.ModelId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Vehicle>().HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.ColorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Ramp>().HasOne<Center>().WithMany().HasForeignKey(x => x.CenterId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CenterSchedule>().HasKey(x => new { x.CenterId, x.Day });
        modelBuilder.Entity<CenterSchedule>().HasOne<Center>().WithMany().HasForeignKey(x => x.CenterId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<BookingBlock>().HasKey(x => new { x.RampId, x.Starts });
        modelBuilder.Entity<BookingBlock>().HasIndex(x => new { x.State, x.Expires });
        modelBuilder.Entity<BookingBlock>().HasOne<Ramp>().WithMany().HasForeignKey(x => x.RampId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PaymentAttempt>().HasIndex(x => x.UserId);
        modelBuilder.Entity<PaymentAttempt>().Property(x => x.Amount).HasPrecision(12, 2).HasDefaultValue(1000m);
        modelBuilder.Entity<PaymentAttempt>().Property(x => x.Currency).HasMaxLength(3).HasDefaultValue("DOP");
        modelBuilder.Entity<PaymentAttempt>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PaymentEvent>().HasKey(x => x.Id);
        modelBuilder.Entity<PaymentEvent>().HasOne<PaymentAttempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Appointment>().HasIndex(x => x.AttemptId).IsUnique();
        modelBuilder.Entity<Appointment>().HasIndex(x => new { x.CenterId, x.Starts });
        modelBuilder.Entity<Appointment>().HasOne<PaymentAttempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Appointment>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.InspectorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<InspectionRule>().HasIndex(x => x.Version).IsUnique();
        modelBuilder.Entity<InspectionRule>().HasIndex(x => x.Effective).IsUnique();
        modelBuilder.Entity<Inspection>().HasIndex(x => x.AppointmentId).IsUnique();
        modelBuilder.Entity<Inspection>().HasIndex(x => new { x.VehicleId, x.Closed });
        modelBuilder.Entity<Inspection>().HasIndex(x => new { x.VehicleId, x.Started, x.Closed });
        modelBuilder.Entity<Inspection>().HasIndex(x => new { x.Started, x.Id }).IsDescending(true, false);
        modelBuilder.Entity<Inspection>().HasIndex(x => new { x.OwnerId, x.Started, x.Id }).IsDescending(false, true, false);
        modelBuilder.Entity<Inspection>().HasIndex(x => new { x.InspectorId, x.CenterId, x.Started, x.Id }).IsDescending(false, false, true, false);
        modelBuilder.Entity<Inspection>().HasIndex(x => new { x.InspectorId, x.CenterId, x.Closed, x.Id });
        modelBuilder.Entity<Inspection>().HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Inspection>().HasOne<Inspection>().WithMany().HasForeignKey(x => x.PreviousId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Inspection>().Property(x => x.Defects).HasColumnType("jsonb");
        modelBuilder.Entity<Inspection>().Property(x => x.MongoId).HasMaxLength(24);
        modelBuilder.Entity<Inspection>().Property(x => x.Revision).IsConcurrencyToken();
        modelBuilder.Entity<Certificate>().HasIndex(x => x.InspectionId).IsUnique();
        modelBuilder.Entity<Certificate>().HasOne<Inspection>().WithMany().HasForeignKey(x => x.InspectionId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Certificate>().Property(x => x.ManifestHash).HasMaxLength(64);
        modelBuilder.Entity<Certificate>().Property(x => x.PdfHash).HasMaxLength(64);
        modelBuilder.Entity<AuditEvent>().HasIndex(x => x.At);
        modelBuilder.Entity<OutboxMessage>().HasIndex(x => new { x.Kind, x.AggregateId }).IsUnique();
        modelBuilder.Entity<OutboxMessage>().HasIndex(x => new { x.Completed, x.Available });
        modelBuilder.Entity<IdempotencyRecord>().HasKey(x => x.Key);
        modelBuilder.Entity<DailyMetric>().HasKey(x => new { x.Day, x.CenterId, x.RampId, x.InspectorId });
        modelBuilder.Entity<AnomalyAlert>().HasIndex(x => new { x.InspectorId, x.CenterId, x.FinalInspectionId }).IsUnique();
        modelBuilder.Entity<AnomalyAlert>().HasIndex(x => new { x.Day, x.Id });
        modelBuilder.Entity<InspectionRule>().HasData(new InspectionRule { Id = Guid.Parse("10000000-0000-0000-0000-000000000001"), Version = "V1", MaxMinor = 3, Effective = DateTimeOffset.UnixEpoch });
        modelBuilder.Entity<CatalogItem>().HasData(new CatalogItem { Id = Guid.Parse("20000000-0000-0000-0000-000000000001"), Type = "marcas", Name = "Toyota" }, new CatalogItem { Id = Guid.Parse("20000000-0000-0000-0000-000000000002"), Type = "modelos", Name = "Corolla", ParentId = Guid.Parse("20000000-0000-0000-0000-000000000001") }, new CatalogItem { Id = Guid.Parse("20000000-0000-0000-0000-000000000003"), Type = "colores", Name = "Blanco" }, new CatalogItem { Id = Guid.Parse("20000000-0000-0000-0000-000000000004"), Type = "categorias", Name = "Liviano" });
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            entity.SetTableName(entity.ClrType.Name);
        }
    }
}
