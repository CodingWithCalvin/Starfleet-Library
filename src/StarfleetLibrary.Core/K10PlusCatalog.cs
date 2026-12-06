using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace StarfleetLibrary.Core;

public static class K10PlusCatalog
{
    private static readonly XNamespace Sru = "http://www.loc.gov/zing/srw/";
    private static readonly XNamespace Mods = "http://www.loc.gov/mods/v3";
    private const int MaxRecordBytes = 512 * 1024;

    private sealed record CatalogRecord(string[] Isbns, IsbnEditionMetadata Edition, string Subtitle);

    internal static async Task<IsbnEditionMetadata?> FindByIsbnAsync(HttpClient client, string canonical, CancellationToken ct)
    {
        if (IsbnUtility.Canonical(canonical) is not { } isbn) return null;
        var records = await SearchAsync(client, $"pica.isb={isbn}", 5, ct);
        return records.Where(r => r.Isbns.Contains(isbn)).OrderBy(r => r.Isbns.Length).FirstOrDefault()?.Edition;
    }

    public static async Task<TitleLookupEdition[]> FindByTitleAsync(HttpClient client, string title, string authors, CancellationToken ct)
    {
        // Treat punctuation as separators and keep CQL operators out of quoted search terms.
        static string Words(string text) => Regex.Replace(text, @"[^\p{L}\p{M}\p{N}]+", " ").Trim();
        var titleWords = Words(title);
        if (titleWords.Length == 0) return [];
        var query = $"pica.tit=\"{titleWords}\"";
        var author = Words(authors);
        if (author.Length > 0)
        {
            // The personal-name index also uses family-name-first order.
            var split = author.LastIndexOf(' ');
            query += split < 0 ? $" and pica.per=\"{author}\""
                : $" and (pica.per=\"{author}\" or pica.per=\"{author[(split + 1)..]}, {author[..split]}\")";
        }
        var records = await SearchAsync(client, query, 12, ct);
        var editions = new List<TitleLookupEdition>();
        var seenIsbns = new HashSet<string>();
        foreach (var record in records.OrderBy(r => r.Isbns.Length > 1))
        {
            var edition = record.Edition;
            var fullTitle = record.Subtitle.Length > 0 ? $"{edition.Title}: {record.Subtitle}" : edition.Title;
            foreach (var isbn in record.Isbns.DefaultIfEmpty(""))
            {
                if (isbn.Length > 0 && !seenIsbns.Add(isbn)) continue;
                editions.Add(new(fullTitle, edition.Authors, isbn, edition.Publisher, edition.PublicationYear, edition.Format, "K10plus"));
            }
        }
        return editions.ToArray();
    }

    private static async Task<List<CatalogRecord>> SearchAsync(HttpClient client, string query, int limit, CancellationToken ct)
    {
        var url = $"https://sru.k10plus.de/opac-de-627?version=1.2&operation=searchRetrieve&query={Uri.EscapeDataString(query)}&maximumRecords={limit}&recordSchema=mods";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/xml");
        request.Headers.UserAgent.ParseAdd("StarfleetLibrary/1.0");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxRecordBytes, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxRecordBytes
        });
        XDocument document;
        try { document = await XDocument.LoadAsync(reader, LoadOptions.None, ct); }
        catch (XmlException ex) { throw new HttpRequestException("K10plus returned unreadable records.", ex); }
        var result = document.Root;
        if (result?.Name != Sru + "searchRetrieveResponse" || result.Descendants(Sru + "diagnostics").Any()
            || !int.TryParse((string?)result.Element(Sru + "numberOfRecords"), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            throw new HttpRequestException("K10plus could not complete the search.");
        if (count == 0) return [];
        var records = result.Element(Sru + "records")?.Elements(Sru + "record").Elements(Sru + "recordData").Elements(Mods + "mods").ToArray();
        if (records is not { Length: > 0 }) throw new HttpRequestException("K10plus returned no readable records.");
        var parsed = new List<CatalogRecord>();
        foreach (var record in records)
        {
            ct.ThrowIfCancellationRequested();
            var isbns = record.Elements(Mods + "identifier")
                .Where(id => (string?)id.Attribute("type") == "isbn" && (string?)id.Attribute("invalid") != "yes")
                .Select(id => IsbnUtility.Canonical(id.Value)).OfType<string>().Distinct().ToArray();
            var titleInfo = record.Elements(Mods + "titleInfo").FirstOrDefault(element => element.Attribute("type") is null);
            if (titleInfo?.Element(Mods + "title")?.Value.Trim() is not { Length: > 0 } title) continue;
            if (titleInfo.Element(Mods + "nonSort")?.Value.Trim() is { Length: > 0 } article) title = $"{article} {title}";
            var authors = string.Join(", ", record.Elements(Mods + "name").Where(IsAuthor).Select(AuthorName).Where(name => name.Length > 0));
            // Some MODS records describe several national editions together. Only their work-level fields are shared.
            var edition = isbns.Length > 1 ? new IsbnEditionMetadata(title, authors, "", "", 0, null, null, null)
                : ReadEdition(record, title, authors);
            parsed.Add(new(isbns, edition, (string?)titleInfo.Element(Mods + "subTitle")?.Value.Trim() ?? ""));
        }
        return parsed;
    }

    private static bool IsAuthor(XElement name)
    {
        var roles = name.Elements(Mods + "role").Elements(Mods + "roleTerm").Select(term => term.Value.Trim());
        return roles.Any(role => role is "aut" or "author") || (!roles.Any() && (string?)name.Attribute("usage") == "primary");
    }

    private static string AuthorName(XElement name)
    {
        if (name.Element(Mods + "displayForm")?.Value.Trim() is { Length: > 0 } display) return display;
        var parts = name.Elements(Mods + "namePart").ToArray();
        var given = parts.FirstOrDefault(part => (string?)part.Attribute("type") == "given")?.Value.Trim();
        var family = parts.FirstOrDefault(part => (string?)part.Attribute("type") == "family")?.Value.Trim();
        if (family is not null) return $"{given} {family}".Trim();
        var label = parts.FirstOrDefault(part => part.Attribute("type") is null)?.Value.Trim() ?? "";
        var pieces = label.Split(',', StringSplitOptions.TrimEntries);
        return (string?)name.Attribute("type") == "personal" && pieces.Length == 2 ? $"{pieces[1]} {pieces[0]}" : label;
    }

    private static IsbnEditionMetadata ReadEdition(XElement record, string title, string authors)
    {
        var origins = record.Elements(Mods + "originInfo").ToArray();
        var publication = origins.FirstOrDefault(origin => (string?)origin.Attribute("eventType") == "publication")
            ?? origins.FirstOrDefault(origin => origin.Attribute("eventType") is null);
        var publisher = publication?.Element(Mods + "publisher")?.Value.Trim() ?? publication?.Elements(Mods + "agent")
            .FirstOrDefault(agent => agent.Elements(Mods + "role").Elements(Mods + "roleTerm").Any(term => term.Value is "publisher" or "pbl"))
            ?.Element(Mods + "namePart")?.Value.Trim() ?? "";
        var date = publication?.Element(Mods + "dateIssued")?.Value.Trim() ?? "";
        var year = Regex.Match(date, @"^\[?([0-9]{4})(?:\]?$|-)").Groups[1].Value;
        var physical = record.Element(Mods + "physicalDescription");
        var extent = physical?.Element(Mods + "extent")?.Value.Trim() ?? "";
        var pageText = Regex.Match(extent, @"^(\d{1,5})\s+(?:pages\b|Seiten\b|S\.|p\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value;
        int.TryParse(pageText, NumberStyles.None, CultureInfo.InvariantCulture, out var pages);
        var binding = origins.Elements(Mods + "edition").Concat(physical?.Elements(Mods + "form") ?? [])
            .Select(value => value.Value.Trim().ToLowerInvariant() switch
            {
                "hardback" or "hardcover" or "hardcover edition" => BookFormat.Hardcover,
                "paperback" or "paperback edition" => BookFormat.Paperback,
                "ebook" or "e-book" => BookFormat.Ebook,
                "audiobook" => BookFormat.Audiobook,
                _ => (BookFormat?)null
            }).FirstOrDefault(value => value.HasValue);
        return new(title, authors, publisher, year, pages, binding, null, null);
    }
}
