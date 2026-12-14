using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace StarfleetLibrary.Server.Data;

internal static class DevelopmentDatabase
{
    public static async Task InitializeAsync(LibraryDatabase db)
    {
        // Fresh SQLite databases get the full current model. Production runs versioned SQL Server migrations.
        if (await db.Database.EnsureCreatedAsync() || !db.Database.IsSqlite())
            return;

        // Older development databases were created without an EF migration history.
        // Add tables from the SQLite model without rebuilding existing library data.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var tables = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type='table'").ToListAsync();
        var missing = new HashSet<string>
        {
            nameof(db.PasswordAccounts), nameof(db.EmailTickets), nameof(db.SpreadsheetCandidates), nameof(db.SpreadsheetCopies),
            nameof(db.SharingProfiles), nameof(db.Friendships), nameof(db.MemberProfiles), nameof(db.EditionWorkLinks),
            nameof(db.WorkCoverPreferences), nameof(db.WorkCoverChoices), nameof(db.Authors), nameof(db.EditionAuthors),
            nameof(db.Series), nameof(db.StoryArcs), nameof(db.ArcSeries)
        };
        missing.ExceptWith(tables);
        if (missing.Count != 0)
        {
            var model = db.GetService<IDesignTimeModel>().Model;
            var changes = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel());
            var additions = changes.Where(operation => operation switch
            {
                CreateTableOperation table => missing.Contains(table.Name),
                CreateIndexOperation index => missing.Contains(index.Table),
                _ => false
            }).ToArray();
            foreach (var command in db.GetService<IMigrationsSqlGenerator>().Generate(additions, model))
                await db.Database.ExecuteSqlRawAsync(command.CommandText);
        }
        if (tables.Contains(nameof(db.SharingProfiles)))
        {
            var columns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('SharingProfiles')").ToListAsync();
            if (!columns.Contains(nameof(SharingProfile.PublicHandle)))
            {
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE SharingProfiles ADD COLUMN PublicHandle TEXT NULL");
                await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IX_SharingProfiles_PublicHandle ON SharingProfiles (PublicHandle) WHERE PublicHandle IS NOT NULL");
            }
        }
        if (tables.Contains(nameof(db.MemberProfiles)))
        {
            var columns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('MemberProfiles')").ToListAsync();
            if (!columns.Contains(nameof(MemberProfile.ShareBio)))
                await db.Database.ExecuteSqlRawAsync("""
                    ALTER TABLE MemberProfiles ADD COLUMN ShareBio INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE MemberProfiles ADD COLUMN ShareLocation INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE MemberProfiles ADD COLUMN ShareFavoriteSeries INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE MemberProfiles ADD COLUMN ShareAvatar INTEGER NOT NULL DEFAULT 0;
                    """);
            if (!columns.Contains(nameof(MemberProfile.UseTitanNumbering)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN UseTitanNumbering INTEGER NOT NULL DEFAULT 0");
            if (!columns.Contains(nameof(MemberProfile.PreferredPublisherOnly)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN PreferredPublisherOnly INTEGER NOT NULL DEFAULT 0");
            if (!columns.Contains(nameof(MemberProfile.CompleteSeries)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN CompleteSeries TEXT NULL");
            if (!columns.Contains(nameof(MemberProfile.IncludeNumberedGaps)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN IncludeNumberedGaps INTEGER NULL");
            if (!columns.Contains(nameof(MemberProfile.IncludeStoryGaps)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN IncludeStoryGaps INTEGER NULL");
            if (!columns.Contains(nameof(MemberProfile.IncludeComics)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN IncludeComics INTEGER NULL");
            if (!columns.Contains(nameof(MemberProfile.CollectionFormat)))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN CollectionFormat TEXT NULL");
        }
        var proposalColumns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('Proposals')").ToListAsync();
        if (!proposalColumns.Contains(nameof(Proposal.BaseMetadata)))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Proposals ADD COLUMN BaseMetadata TEXT");
        var memberColumns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('Members')").ToListAsync();
        if (!memberColumns.Contains(nameof(Member.IsHistoricalContributor)))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Members ADD COLUMN IsHistoricalContributor INTEGER NOT NULL DEFAULT 0");
        if (tables.Contains("Imports") && tables.Contains("ImportSelections"))
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER IF NOT EXISTS DeleteMemberImportArchive BEFORE DELETE ON Members BEGIN
                    DELETE FROM ImportSelections WHERE ImportId IN (SELECT Id FROM Imports WHERE MemberId = OLD.Id);
                    DELETE FROM Imports WHERE MemberId = OLD.Id;
                END
                """);
        await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS NativeLogins");
        await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS Sessions");
        await transaction.CommitAsync();
    }
}
