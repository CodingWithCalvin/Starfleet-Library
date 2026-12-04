using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class ScannerChecks
{
    public static async Task Run(LibraryDatabase db, HttpClient visitor, HttpClient shopper, Guid member, HttpClient anotherMember)
    {
        var work = new Work { Title = "Scanner fixture" };
        db.Works.Add(work);
        Definition Edition(string title, string isbn = "", string upc = "", BookFormat format = BookFormat.Paperback, bool withdrawn = false,
            TrekSeries series = TrekSeries.Other)
        {
            var metadata = new EditionMetadata { Title = title, Authors = "Test author", Isbn = isbn, PublisherIdentifier = upc, Format = format, Series = series };
            var item = new Definition { Title = title, WorkId = work.Id, Isbn13 = isbn.Length == 0 ? null : isbn, Version = 1,
                ApprovedMetadata = JsonSerializer.Serialize(metadata, CatalogService.Json), Withdrawn = withdrawn };
            db.Definitions.Add(item);
            return item;
        }
        var print = Edition("Scanner print", "9780306406157");
        var digital = Edition("Scanner digital", format: BookFormat.Ebook, series: TrekSeries.NextGeneration);
        Edition("Scanner comic 1", upc: "UPC: 012345678905 00111");
        Edition("Scanner comic 2", upc: "0012345678905+00211");
        Edition("Scanner withdrawn", upc: "012345678905", withdrawn: true);
        Edition("Scanner compressed", upc: "042100005264");
        void Copy(Definition edition, OwnershipStatus shelf, bool deleted = false)
        {
            var c = new CollectionCopy { EditionId = edition.Id, Ownership = shelf, Deleted = deleted, Notes = "Private scanner fixture" };
            db.Copies.Add(new() { Id = c.Id, MemberId = member, EditionId = edition.Id, Revision = 1, Data = JsonSerializer.Serialize(c, CatalogService.Json) });
        }
        Copy(print, OwnershipStatus.Wishlist);
        Copy(print, OwnershipStatus.Owned, deleted: true);
        Copy(digital, OwnershipStatus.Owned);
        Copy(digital, OwnershipStatus.Owned);
        await db.SaveChangesAsync();

        static async Task<JsonElement> Scan(HttpClient reader, string query) =>
            await reader.GetFromJsonAsync<JsonElement>("/api/scan?code=" + query);
        static void Check(bool match, string message) { if (!match) throw new InvalidOperationException(message); }
        var matched = await Scan(shopper, "0-306-40615-2");
        var item = matched.GetProperty("matches").EnumerateArray().Single();
        Check(matched.GetProperty("code").GetString() == print.Isbn13 && matched.GetProperty("kind").GetString() == "isbn", "ISBN-10 normalization failed");
        Check(item.GetProperty("owned").GetInt32() == 0 && item.GetProperty("wishlist").GetInt32() == 1, "Scanner included a deleted copy or lost the wishlist entry");
        var related = item.GetProperty("related").EnumerateArray().Single();
        Check(related.GetProperty("edition").GetProperty("id").GetGuid() == digital.Id && related.GetProperty("owned").GetInt32() == 2, "Scanner lost linked ebook copies");
        Check(!matched.GetRawText().Contains("Private scanner fixture"), "Scanner exposed copy notes");
        foreach (var reader in new[] { visitor, anotherMember })
        {
            var response = await Scan(reader, print.Isbn13!);
            item = response.GetProperty("matches").EnumerateArray().Single();
            Check(response.GetProperty("signedIn").GetBoolean() == (reader == anotherMember), "Wrong sign-in state");
            Check(item.GetProperty("wishlist").GetInt32() == 0 && item.GetProperty("related").GetArrayLength() == 0, "Another reader saw someone else's library");
        }
        var issues = await Scan(visitor, "012345678905&format=upc_a");
        Check(issues.GetProperty("kind").GetString() == "retail" && issues.GetProperty("matches").GetArrayLength() == 2, "Retail code did not return both available issues");
        var oneIssue = await Scan(visitor, "0012345678905&format=ean_13&supplement=00211");
        Check(oneIssue.GetProperty("matches").EnumerateArray().Single().GetProperty("edition").GetProperty("metadata").GetProperty("title").GetString() == "Scanner comic 2", "Wrong comic supplement");
        Check((await Scan(visitor, "04252614&format=upc_e")).GetProperty("matches").GetArrayLength() == 1, "Compressed UPC did not match UPC-A");
        Check((await Scan(visitor, ScannerIsbnHandler.MissingPrint)).GetProperty("matches").GetArrayLength() == 0, "Unknown ISBN produced an edition");
        using var invalid = await shopper.GetAsync("/api/scan?code=9780306406158");
        Check(invalid.StatusCode == HttpStatusCode.BadRequest, "Invalid check digit was accepted");

        const string lookup = "/api/scan/other-editions?code=";
        using var unauthenticated = await visitor.GetAsync(lookup + ScannerIsbnHandler.MissingPrint);
        Check(unauthenticated.StatusCode == HttpStatusCode.Unauthorized, "Signed-out visitors could check private shelves");
        var hints = await shopper.GetFromJsonAsync<JsonElement>(lookup + ScannerIsbnHandler.MissingPrint);
        Check(hints.GetProperty("code").GetString() == ScannerIsbnHandler.MissingPrint
            && hints.GetProperty("title").GetString() == digital.Title && hints.GetProperty("authors").GetString() == "Test author",
            "Other-edition lookup lost the scanned ISBN or its externally supplied details");
        var suggestion = hints.GetProperty("related").EnumerateArray().Single();
        Check(suggestion.GetProperty("edition").GetProperty("id").GetGuid() == digital.Id
            && suggestion.GetProperty("owned").GetInt32() == 2 && suggestion.GetProperty("wishlist").GetInt32() == 0,
            "A missing print ISBN should identify the shopper's two ebooks by title and author");
        Check(!hints.GetRawText().Contains("Private scanner fixture"), "Other-edition lookup exposed private copy notes");
        var otherShelf = await anotherMember.GetFromJsonAsync<JsonElement>(lookup + ScannerIsbnHandler.MissingPrint);
        Check(otherShelf.GetProperty("related").GetArrayLength() == 0, "Other-edition lookup exposed another member's copies");
        var differentAuthor = await shopper.GetFromJsonAsync<JsonElement>(lookup + ScannerIsbnHandler.DifferentAuthor);
        Check(differentAuthor.GetProperty("related").GetArrayLength() == 0, "A shared title with a different author was matched");
        const string catalogLookup = "/api/lookup/";
        var metadata = await anotherMember.GetFromJsonAsync<JsonElement>(catalogLookup + ScannerIsbnHandler.MissingPrint);
        Check(metadata.GetProperty("title").GetString() == digital.Title && metadata.GetProperty("metadataSource").GetString() == "Open Library" &&
            metadata.GetProperty("suggestedFormat").ValueKind == JsonValueKind.Null && metadata.GetProperty("officialSourceUrl").ValueKind == JsonValueKind.Null,
            "Catalog lookup lost title metadata or presented an unverified format or publisher source");
        using var unsourced = await anotherMember.GetAsync(catalogLookup + "9781234567866");
        Check(unsourced.StatusCode == HttpStatusCode.NotFound, "An unknown catalog ISBN should return 404");
        using var providerError = await anotherMember.GetAsync(catalogLookup + ScannerIsbnHandler.Unavailable);
        Check(providerError.StatusCode == HttpStatusCode.BadGateway, "Provider failure was reported as an unknown ISBN");
    }
}

internal sealed class ScannerIsbnHandler : HttpMessageHandler
{
    public const string MissingPrint = "9781234567897";
    public const string DifferentAuthor = "9781234567880";
    public const string Unavailable = "9781234567873";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = request.RequestUri!;
        if (uri.Host == "sru.k10plus.de")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """<searchRetrieveResponse xmlns="http://www.loc.gov/zing/srw/"><numberOfRecords>0</numberOfRecords></searchRetrieveResponse>""") });
        if (uri.Host != "openlibrary.org" || uri.AbsolutePath != "/api/books")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        var key = QueryHelpers.ParseQuery(uri.Query)["bibkeys"].ToString();
        if (key == "ISBN:" + Unavailable)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var books = new Dictionary<string, object>();
        if (key is "ISBN:" + MissingPrint or "ISBN:" + DifferentAuthor)
        {
            var author = key == "ISBN:" + MissingPrint ? "Test author" : "Different author";
            books[key] = new { title = "Scanner digital", authors = new[] { new { name = author } } };
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(books) });
    }
}
