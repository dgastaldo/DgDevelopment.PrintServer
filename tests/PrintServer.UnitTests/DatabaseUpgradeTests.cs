using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PrintServer.Core.Accounts;
using PrintServer.Core.Queue;
using PrintServer.Queue;
using PrintServer.Queue.Accounts;

namespace PrintServer.UnitTests;

/// <summary>A queue database made by an older version, with data in it, must come out of the migrations of the current one with the data intact.</summary>
public sealed class DatabaseUpgradeTests : IDisposable
{
    private const string FirstMigration = "20261119135017_InitialCreate";
    private const string ReleaseWithUsers = "20261130163234_LocalUsers";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"printserver-upgrade-{Guid.NewGuid():N}");

    public DatabaseUpgradeTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private string DatabasePath => Path.Combine(_directory, "queue.db");

    private QueueDbContext Open()
    {
        var options = new DbContextOptionsBuilder<QueueDbContext>().UseSqlite($"Data Source={DatabasePath}").Options;
        return new QueueDbContext(options);
    }

    private static void MigrateTo(QueueDbContext db, string? target) => db.GetService<IMigrator>().Migrate(target);

    private void InsertOldJob(string id, string state, string name)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO jobs (id, origin_directory, file_name, source_path, document_path, printer_name, file_created_at, file_hash, file_size,
                              source_format, document_format, options, state, attempts, created_at)
            VALUES ($id, '/inbox/Office', $name, '/inbox/Office/x', '/inbox/Office/processing/x', 'Office', 1, $hash, 10, 'pdf', 'pdf', '{}', $state, 0, 1)
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$hash", "hash-" + name);
        command.Parameters.AddWithValue("$state", state);
        command.ExecuteNonQuery();
    }

    [Fact]
    public void ADatabaseOfTheFirstVersionKeepsItsJobsWithTheNewStateNamesAndColumns()
    {
        using (var db = Open())
        {
            MigrateTo(db, FirstMigration);
        }

        var pending = Guid.NewGuid();
        var done = Guid.NewGuid();
        var failed = Guid.NewGuid();
        InsertOldJob(pending.ToString(), "in_attesa", "a.pdf");
        InsertOldJob(done.ToString(), "completato", "b.pdf");
        InsertOldJob(failed.ToString(), "fallito", "c.pdf");

        using var upgraded = Open();
        upgraded.Database.Migrate();

        var jobs = upgraded.Jobs.AsNoTracking().ToDictionary(job => job.Id);
        Assert.Equal(3, jobs.Count);
        Assert.Equal(JobState.Pending, jobs[pending].State);
        Assert.Equal(JobState.Completed, jobs[done].State);
        Assert.Equal(JobState.Failed, jobs[failed].State);
        Assert.All(jobs.Values, job => Assert.Equal(ManualDuplexPhase.None, job.DuplexPhase));
        Assert.All(jobs.Values, job => Assert.Equal(string.Empty, job.QueueRoot));
        Assert.Equal("Office", jobs[pending].PrinterName);
        Assert.Empty(upgraded.Users);
        Assert.Empty(upgraded.ExternalUsers);
    }

    [Fact]
    public void ADatabaseWithJobsAndUsersFromTheLastReleaseKeepsThemAndGainsTheNewTables()
    {
        var job = new JobEntity
        {
            Id = Guid.NewGuid(),
            OriginDirectory = "/inbox/Office",
            FileName = "a.pdf",
            SourcePath = "/inbox/Office/a.pdf",
            DocumentPath = "/inbox/Office/processing/a.pdf",
            PrinterName = "Office",
            FileCreatedAt = DateTimeOffset.UtcNow,
            FileHash = "hash",
            FileSize = 10,
            SourceFormat = "pdf",
            DocumentFormat = "pdf",
            State = JobState.AwaitingFlip,
            DuplexPhase = ManualDuplexPhase.Back,
            QueueRoot = "/inbox",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var user = new UserEntity { Id = Guid.NewGuid(), Name = "daniele", PasswordHash = "hash", Permissions = UserPermissions.View | UserPermissions.Admin, CreatedAt = DateTimeOffset.UtcNow };
        using (var db = Open())
        {
            MigrateTo(db, ReleaseWithUsers);
            db.Jobs.Add(job);
            db.Users.Add(user);
            db.SaveChanges();
        }

        using var upgraded = Open();
        upgraded.Database.Migrate();
        upgraded.ExternalUsers.Add(new ExternalUserEntity { Id = Guid.NewGuid(), Issuer = "https://id", Subject = "u1", Name = "Mario", FirstSeenAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow });
        upgraded.SaveChanges();

        var kept = upgraded.Jobs.AsNoTracking().Single();
        Assert.Equal(job.Id, kept.Id);
        Assert.Equal(JobState.AwaitingFlip, kept.State);
        Assert.Equal(ManualDuplexPhase.Back, kept.DuplexPhase);
        Assert.Equal("/inbox", kept.QueueRoot);
        var keptUser = upgraded.Users.AsNoTracking().Single();
        Assert.Equal("daniele", keptUser.Name);
        Assert.Equal(UserPermissions.View | UserPermissions.Admin, keptUser.Permissions);
        Assert.Single(upgraded.ExternalUsers);
    }

    [Fact]
    public void MigratingAnUpToDateDatabaseAgainChangesNothing()
    {
        using (var db = Open())
        {
            db.Database.Migrate();
        }

        using var again = Open();
        again.Database.Migrate();

        Assert.Empty(again.Database.GetPendingMigrations());
    }

    [Fact]
    public void TheMigrationsMatchTheModel()
    {
        using var db = Open();

        Assert.False(db.Database.HasPendingModelChanges(), "The model changed without a migration: run 'dotnet ef migrations add'.");
    }

    [Fact]
    public void TheMigrationsKeepTheirOrderAndTheOldOnesAreStillThere()
    {
        using var db = Open();

        var migrations = db.Database.GetMigrations().ToList();

        Assert.Equal(migrations.Order(StringComparer.Ordinal), migrations);
        Assert.Equal(FirstMigration, migrations[0]);
        Assert.Contains(ReleaseWithUsers, migrations);
    }
}
