using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PrintServer.Core.Queue;
using PrintServer.Queue.Accounts;

namespace PrintServer.Queue;

public sealed class QueueDbContext(DbContextOptions<QueueDbContext> options) : DbContext(options)
{
    public DbSet<JobEntity> Jobs => Set<JobEntity>();

    public DbSet<UserEntity> Users => Set<UserEntity>();

    public DbSet<ExternalUserEntity> ExternalUsers => Set<ExternalUserEntity>();

    public DbSet<SentNotificationEntity> SentNotifications => Set<SentNotificationEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var ticks = new ValueConverter<DateTimeOffset, long>(
            value => value.UtcTicks,
            value => new DateTimeOffset(value, TimeSpan.Zero));
        var state = new ValueConverter<JobState, string>(
            value => JobStateNames.ToDatabase(value),
            value => JobStateNames.FromDatabase(value));

        modelBuilder.Entity<UserEntity>(user =>
        {
            user.ToTable("users");
            user.HasKey(u => u.Id);

            user.Property(u => u.Id).HasColumnName("id");
            user.Property(u => u.Name).HasColumnName("name").UseCollation("NOCASE").IsRequired();
            user.Property(u => u.PasswordHash).HasColumnName("password_hash").IsRequired();
            user.Property(u => u.Permissions).HasColumnName("permissions");
            user.Property(u => u.CreatedAt).HasColumnName("created_at").HasConversion(ticks);
            user.Property(u => u.LastLoginAt).HasColumnName("last_login_at").HasConversion(ticks);
            user.Property(u => u.FailedAttempts).HasColumnName("failed_attempts");
            user.Property(u => u.LockedUntil).HasColumnName("locked_until").HasConversion(ticks);
            user.Property(u => u.Disabled).HasColumnName("disabled");

            user.HasIndex(u => u.Name).HasDatabaseName("ux_users_name").IsUnique();
        });

        modelBuilder.Entity<SentNotificationEntity>(sent =>
        {
            sent.ToTable("sent_notifications");
            sent.HasKey(s => s.Key);

            sent.Property(s => s.Key).HasColumnName("key");
            sent.Property(s => s.SentAt).HasColumnName("sent_at").HasConversion(ticks);
        });

        modelBuilder.Entity<ExternalUserEntity>(user =>
        {
            user.ToTable("external_users");
            user.HasKey(u => u.Id);

            user.Property(u => u.Id).HasColumnName("id");
            user.Property(u => u.Issuer).HasColumnName("issuer").IsRequired();
            user.Property(u => u.Subject).HasColumnName("subject").IsRequired();
            user.Property(u => u.Name).HasColumnName("name").UseCollation("NOCASE").IsRequired();
            user.Property(u => u.TokenPermissions).HasColumnName("token_permissions");
            user.Property(u => u.ExtraPermissions).HasColumnName("extra_permissions");
            user.Property(u => u.Disabled).HasColumnName("disabled");
            user.Property(u => u.FirstSeenAt).HasColumnName("first_seen_at").HasConversion(ticks);
            user.Property(u => u.LastSeenAt).HasColumnName("last_seen_at").HasConversion(ticks);

            user.HasIndex(u => new { u.Issuer, u.Subject }).HasDatabaseName("ux_external_users_subject").IsUnique();
        });

        modelBuilder.Entity<JobEntity>(job =>
        {
            job.ToTable("jobs");
            job.HasKey(j => j.Id);

            job.Property(j => j.Id).HasColumnName("id");
            job.Property(j => j.OriginDirectory).HasColumnName("origin_directory").IsRequired();
            job.Property(j => j.FileName).HasColumnName("file_name").IsRequired();
            job.Property(j => j.SourcePath).HasColumnName("source_path").IsRequired();
            job.Property(j => j.DocumentPath).HasColumnName("document_path").IsRequired();
            job.Property(j => j.PrinterName).HasColumnName("printer_name");
            job.Property(j => j.FileCreatedAt).HasColumnName("file_created_at").HasConversion(ticks);
            job.Property(j => j.FileHash).HasColumnName("file_hash").IsRequired();
            job.Property(j => j.FileSize).HasColumnName("file_size");
            job.Property(j => j.SourceFormat).HasColumnName("source_format").IsRequired();
            job.Property(j => j.DocumentFormat).HasColumnName("document_format").IsRequired();
            job.Property(j => j.OptionsJson).HasColumnName("options").IsRequired();
            job.Property(j => j.State).HasColumnName("state").HasConversion(state).IsRequired();
            job.Property(j => j.Attempts).HasColumnName("attempts");
            job.Property(j => j.NextAttemptAt).HasColumnName("next_attempt_at").HasConversion(ticks);
            job.Property(j => j.LastError).HasColumnName("last_error");
            job.Property(j => j.BackendJobId).HasColumnName("backend_job_id");
            job.Property(j => j.CreatedAt).HasColumnName("created_at").HasConversion(ticks);
            job.Property(j => j.StartedAt).HasColumnName("started_at").HasConversion(ticks);
            job.Property(j => j.FinishedAt).HasColumnName("finished_at").HasConversion(ticks);
            job.Property(j => j.LastBlockedAt).HasColumnName("last_blocked_at").HasConversion(ticks);

            job.Property(j => j.DuplexPhase).HasColumnName("duplex_phase").HasDefaultValue(ManualDuplexPhase.None);

            job.Property(j => j.QueueRoot).HasColumnName("queue_root").HasDefaultValue(string.Empty).IsRequired();

            job.HasIndex(j => new { j.OriginDirectory, j.FileName, j.FileCreatedAt, j.FileHash })
                .HasDatabaseName("ux_jobs_active_file")
                .IsUnique()
                .HasFilter("state IN ('pending', 'converting', 'printing', 'awaiting-flip')");
            job.HasIndex(j => new { j.OriginDirectory, j.FileName }).HasDatabaseName("ix_jobs_origin_file");
            job.HasIndex(j => new { j.State, j.NextAttemptAt, j.CreatedAt }).HasDatabaseName("ix_jobs_state_next");
        });
    }
}
