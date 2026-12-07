using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Server.Data;
using StarfleetLibrary.Admin;

if (args.Length == 0)
{
    Console.WriteLine("Commands: migrate | grant-service <managed-identity-client-id> | grant-migrator <managed-identity-client-id> | list-members | grant-owner <member-id> | reserve-email <existing-member-id> <address> | standardize-catalog-credits [--apply]");
    Console.WriteLine("Set STARFLEET_SQL_CONNECTION and STARFLEET_SQL_ACCESS_TOKEN in the process environment. Credentials are never printed.");
    return 1;
}
var connectionString = Environment.GetEnvironmentVariable("STARFLEET_SQL_CONNECTION") ?? throw new InvalidOperationException("Set STARFLEET_SQL_CONNECTION.");
await using var connection = new SqlConnection(connectionString) { AccessToken = Environment.GetEnvironmentVariable("STARFLEET_SQL_ACCESS_TOKEN") ?? throw new InvalidOperationException("Set STARFLEET_SQL_ACCESS_TOKEN.") };
await using var database = new LibraryDatabase(new DbContextOptionsBuilder<LibraryDatabase>().UseSqlServer(connection).Options);
switch (args[0])
{
    case "standardize-catalog-credits" when args.Length == 1 || args is [_, "--apply"]:
        var apply = args.Length == 2;
        var summary = await CatalogCreditMaintenance.RunAsync(database, apply, Console.Out);
        Console.WriteLine($"{(apply ? "Applied" : "Preview")} | {summary.Examined} approved editions examined | {summary.Editions} editions | {summary.Publishers} publishers | {summary.Authors} author lists | {summary.Held} held");
        break;
    case "migrate":
        await database.Database.MigrateAsync(); Console.WriteLine("Database migrations applied."); break;
    case "grant-service" or "grant-migrator" when args.Length == 2 && Guid.TryParse(args[1], out var clientId):
        var migrator = args[0] == "grant-migrator";
        await connection.OpenAsync();
        await using (var grant = (SqlTransaction)await connection.BeginTransactionAsync())
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = grant;
            command.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @name)
                BEGIN
                    DECLARE @sidText NVARCHAR(34) = CONVERT(VARCHAR(34), CONVERT(VARBINARY(16), @clientId), 1);
                    DECLARE @sql NVARCHAR(MAX) = N'CREATE USER ' + QUOTENAME(@name) + N' WITH SID = ' + @sidText + N', TYPE = E';
                    EXEC (@sql);
                END;
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @name AND type = 'E' AND sid = CONVERT(VARBINARY(16), @clientId))
                    THROW 51000, 'The database user already exists with a different identity.', 1;
                """ + Environment.NewLine + (migrator ? """
                GRANT CREATE TABLE TO [StarfleetLibraryMigrator];
                GRANT ALTER, REFERENCES ON SCHEMA::dbo TO [StarfleetLibraryMigrator];
                GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.[__EFMigrationsHistory] TO [StarfleetLibraryMigrator];
                """ : "GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [StarfleetLibraryService];");
            command.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = migrator ? "StarfleetLibraryMigrator" : "StarfleetLibraryService";
            command.Parameters.Add("@clientId", SqlDbType.UniqueIdentifier).Value = clientId;
            await command.ExecuteNonQueryAsync();
            await grant.CommitAsync();
        }
        Console.WriteLine(migrator ? "Granted deployment access to the application schema and migration history." : "Granted the app data access without schema-administration privileges."); break;
    case "list-members":
        foreach (var member in await database.Members.AsNoTracking().OrderBy(x => x.CreatedAt).ToArrayAsync())
        {
            Console.WriteLine($"{member.Id} | {member.DisplayName} | {(member.IsOwner ? "Owner" : member.IsAdmin ? "Administrator" : "Member")}");
            foreach (var identity in await database.Identities.AsNoTracking().Where(x => x.MemberId == member.Id).ToArrayAsync())
                Console.WriteLine($"  {identity.Provider}: {identity.Subject}");
        }
        break;
    case "reserve-email" when args.Length == 3 && Guid.TryParse(args[1], out var reservedId):
        var email = PasswordAccount.NormalizeEmail(args[2]) ?? throw new ArgumentException("Enter a valid mailbox.");
        await using (var reservation = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var member = await database.Members.FindAsync(reservedId) ?? throw new InvalidOperationException("Member not found.");
            if (member.Suspended) throw new InvalidOperationException("The member is suspended.");
            var matches = await database.PasswordAccounts.Where(x => x.Email == email || x.MemberId == reservedId).ToListAsync();
            if (matches.Count == 0)
            {
                database.PasswordAccounts.Add(new() { MemberId = reservedId, Email = email });
                database.Audit.Add(new() { ActorId = reservedId, SubjectId = reservedId, Action = "account.email-reserved",
                    Reason = "The SQL administrator designated a mailbox for password enrollment on this existing member." });
                await database.SaveChangesAsync();
            }
            else if (matches.Count != 1 || matches[0].MemberId != reservedId || matches[0].Email != email || matches[0].PasswordHash != null)
                throw new InvalidOperationException("An account already has this address or this member already has an enrollment. No accounts were changed.");
            await reservation.CommitAsync();
        }
        Console.WriteLine("Mailbox reserved. Use Create account with this address and follow the verification email to set the existing member's password.");
        break;
    case "grant-owner" when args.Length == 2 && Guid.TryParse(args[1], out var memberId):
        var owner = await database.Members.FindAsync(memberId) ?? throw new InvalidOperationException("Member not found. Create and verify an account first.");
        if (owner.Suspended) throw new InvalidOperationException("The member is suspended.");
        owner.IsOwner = true;
        database.Audit.Add(new() { ActorId = memberId, SubjectId = memberId, Action = "owner.granted", Reason = "Granted by the Azure SQL administrator through the deployment tool." });
        await database.SaveChangesAsync(); Console.WriteLine("Owner access granted to the selected existing member."); break;
    default: throw new ArgumentException("Unknown command or invalid identifier.");
}
return 0;
