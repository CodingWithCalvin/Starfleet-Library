using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Server.Data;

if (args.Length == 0)
{
    Console.WriteLine("Commands: migrate | grant-service <managed-identity-client-id> | list-members | grant-owner <member-id>");
    Console.WriteLine("Set STARFLEET_SQL_CONNECTION and STARFLEET_SQL_ACCESS_TOKEN in the process environment. Credentials are never printed.");
    return 1;
}
var connectionString = Environment.GetEnvironmentVariable("STARFLEET_SQL_CONNECTION") ?? throw new InvalidOperationException("Set STARFLEET_SQL_CONNECTION.");
await using var connection = new SqlConnection(connectionString) { AccessToken = Environment.GetEnvironmentVariable("STARFLEET_SQL_ACCESS_TOKEN") ?? throw new InvalidOperationException("Set STARFLEET_SQL_ACCESS_TOKEN.") };
await using var database = new LibraryDatabase(new DbContextOptionsBuilder<LibraryDatabase>().UseSqlServer(connection).Options);
switch (args[0])
{
    case "migrate":
        await database.Database.MigrateAsync(); Console.WriteLine("Database migrations applied."); break;
    case "grant-service" when args.Length == 2 && Guid.TryParse(args[1], out var clientId):
        await connection.OpenAsync();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'StarfleetLibraryService')
                BEGIN
                    DECLARE @sidText NVARCHAR(34) = CONVERT(VARCHAR(34), CONVERT(VARBINARY(16), @clientId), 1);
                    DECLARE @sql NVARCHAR(MAX) = N'CREATE USER [StarfleetLibraryService] WITH SID = ' + @sidText + N', TYPE = E';
                    EXEC (@sql);
                END;
                IF (SELECT sid FROM sys.database_principals WHERE name = N'StarfleetLibraryService') <> CONVERT(VARBINARY(16), @clientId)
                    THROW 51000, 'The service principal already exists with a different identity.', 1;
                GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [StarfleetLibraryService];
                """;
            command.Parameters.Add("@clientId", SqlDbType.UniqueIdentifier).Value = clientId;
            await command.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Granted the app data access without schema-administration privileges."); break;
    case "list-members":
        foreach (var member in await database.Members.AsNoTracking().OrderBy(x => x.CreatedAt).ToArrayAsync())
        {
            Console.WriteLine($"{member.Id} | {member.DisplayName} | {(member.IsOwner ? "Owner" : member.IsAdmin ? "Administrator" : "Member")}");
            foreach (var identity in await database.Identities.AsNoTracking().Where(x => x.MemberId == member.Id).ToArrayAsync())
                Console.WriteLine($"  {identity.Provider}: {identity.Subject}");
        }
        break;
    case "grant-owner" when args.Length == 2 && Guid.TryParse(args[1], out var memberId):
        var owner = await database.Members.FindAsync(memberId) ?? throw new InvalidOperationException("Member not found. Sign in through a provider first.");
        if (owner.Suspended) throw new InvalidOperationException("The member is suspended.");
        owner.IsOwner = true;
        database.Audit.Add(new() { ActorId = memberId, SubjectId = memberId, Action = "owner.granted", Reason = "Granted by the Azure SQL administrator through the deployment tool." });
        await database.SaveChangesAsync(); Console.WriteLine("Owner access granted to the selected existing member."); break;
    default: throw new ArgumentException("Unknown command or invalid identifier.");
}
return 0;
