// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace AutoCheck.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class CitizenRegistrationSchemaTests : DatabaseTest
{
    private const string BaseMigration = "20261123022135_TrackGeminiQuota";
    private const string DocumentMigration = "20261205024348_AddCitizenCedula";
    private readonly Guid legacyId = Guid.NewGuid();
    private readonly Guid legacyAuthId = Guid.NewGuid();

    protected override async Task BeforeMigrations(AutoCheckDb db)
    {
        await db.GetService<IMigrator>().MigrateAsync(BaseMigration);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO autocheck."UserAccount" ("Id", "AuthId", "Email", "Name", "Phone", "Role", "Permissions", "Active")
            VALUES ({legacyId}, {legacyAuthId}, 'legacy-cedula@example.test', 'Legado', '', 'Ciudadano', ARRAY[]::text[], true);
            """);
    }

    [IntegrationFact]
    public async Task UpgradePreservesLegacyIdentityAndWithholdsDestructiveRollback()
    {
        var legacy = await WithDb(db => db.Users.SingleAsync(x => x.Id == legacyId));
        Assert.Equal(legacyAuthId, legacy.AuthId);
        Assert.Null(legacy.Cedula);

        await WithDb(async db =>
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(BaseMigration);
            await migrator.MigrateAsync();

            var account = await db.Users.SingleAsync(x => x.Id == legacyId);
            Assert.Null(account.Cedula);
            account.Cedula = "900-0000007-6";
            await db.SaveChangesAsync();

            var failure = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(BaseMigration));
            Assert.Equal(PostgresErrorCodes.RaiseException, failure.SqlState);
            Assert.Contains("Preserve registered citizen documents", failure.MessageText);

            await migrator.MigrateAsync();
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO autocheck."PendingCitizenRegistration" ("Cedula", "Email", "CreatedAt", "Correlation")
                VALUES ('900-0000008-4', 'pending-upgrade@example.test', now(), 'synthetic');
                """);
            failure = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(DocumentMigration));
            Assert.Equal(PostgresErrorCodes.RaiseException, failure.SqlState);
            Assert.Contains("Reconcile pending citizen registrations", failure.MessageText);
            return true;
        });
    }
}
