using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class PublisherDirectory
{
    internal static async Task<string[]> ApprovedNamesAsync(LibraryDatabase db, CancellationToken ct)
    {
        var names = db.Database.IsSqlite()
            ? db.Database.SqlQuery<string>($"""
                SELECT DISTINCT COALESCE(json_extract(ApprovedMetadata, '$.publisher'), '') AS Value
                FROM Definitions WHERE Version > 0 AND Withdrawn = 0 AND ApprovedMetadata IS NOT NULL
                """)
            : db.Database.SqlQuery<string>($"""
                SELECT DISTINCT COALESCE(JSON_VALUE(ApprovedMetadata, '$.publisher'), '') COLLATE Latin1_General_100_BIN2 AS Value
                FROM Definitions WHERE Version > 0 AND Withdrawn = 0 AND ApprovedMetadata IS NOT NULL
                """);
        return (await names.ToListAsync(ct)).Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(PublisherNames.Standardize).Order(StringComparer.Ordinal)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string Resolve(string submitted, IReadOnlyList<string> approved)
    {
        var name = PublisherNames.Standardize(submitted);
        return approved.FirstOrDefault(p => p.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
    }
}
