using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace StarfleetLibrary.Server.Tests;

internal static class TitleLookupChecks
{
    public static async Task Run(HttpClient guest, HttpClient member)
    {
        const string search = "/api/lookup/title?title=";
        static void Check(bool condition) { if (!condition) throw new Exception("Unexpected catalog title lookup response."); }
        Check((await guest.GetAsync(search + "Test")).StatusCode == HttpStatusCode.Unauthorized);
        foreach (var query in new[] { "", "-", new string('x', 201), "Test&author=" + new string('x', 201) })
            Check((await member.GetAsync(search + query)).StatusCode == HttpStatusCode.BadRequest);

        var result = await member.GetFromJsonAsync<JsonElement>(search + "Q+Space&author=Test+Author");
        var exact = result.GetProperty("editions").EnumerateArray().Single();
        Check(exact.GetProperty("title").GetString() == "Q-Space: A Novel" && exact.GetProperty("isbn").GetString() == "9780306406157");
        Check(exact.GetProperty("metadataSource").GetString() == "Open Library" && result.GetProperty("notice").ValueKind == JsonValueKind.Null);
        Check(!exact.TryGetProperty("officialSourceUrl", out _));

        result = await member.GetFromJsonAsync<JsonElement>(search + "Star+Trek+Timelines");
        var editions = result.GetProperty("editions").EnumerateArray().ToArray();
        Check(editions.Length == 2 && editions[0].GetProperty("metadataSource").GetString() == "K10plus"
            && editions[0].GetProperty("isbn").GetString() == "9798217305872"
            && editions[1].GetProperty("title").GetString() == "Q-Space: A Novel");
        result = await member.GetFromJsonAsync<JsonElement>(search + "Fallback+offline");
        Check(result.GetProperty("editions").GetArrayLength() == 1 && result.GetProperty("notice").GetString()!.Contains("could not be loaded"));
        result = await member.GetFromJsonAsync<JsonElement>(search + "Missing");
        Check(result.GetProperty("editions").GetArrayLength() == 0 && result.GetProperty("notice").ValueKind == JsonValueKind.Null);
        Check((await member.GetAsync(search + "Offline")).StatusCode == HttpStatusCode.BadGateway);
    }
}

internal sealed class TitleLookupFixture : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        var query = QueryHelpers.ParseQuery(uri.Query);
        var response = new HttpResponseMessage(HttpStatusCode.OK);
        if (uri.Host == "openlibrary.org" && uri.AbsolutePath == "/search.json")
        {
            var title = query["title"].ToString();
            if (title == "Offline") response.StatusCode = HttpStatusCode.ServiceUnavailable;
            else if (title == "Missing") response.Content = JsonContent.Create(new { docs = Array.Empty<object>() });
            else if (title != "Q Space" || query["author"].ToString() == "Test Author")
                response.Content = JsonContent.Create(new { docs = new[] { new { key = "/works/OL5W", title = "Q-Space", author_name = new[] { "Test Author" } } } });
            else throw new Exception("The title lookup lost its author filter.");
        }
        else if (uri.Host == "openlibrary.org" && uri.AbsolutePath == "/works/OL5W/editions.json")
            response.Content = JsonContent.Create(new { entries = new[] { new { key = "/books/OL6M", title = "Q-Space: A Novel", isbn_10 = new[] { "0306406152" } } } });
        else if (uri.Host == "sru.k10plus.de")
        {
            var cql = query["query"].ToString();
            if (cql.Contains("offline", StringComparison.OrdinalIgnoreCase)) response.StatusCode = HttpStatusCode.ServiceUnavailable;
            else if (cql.Contains("Timelines", StringComparison.OrdinalIgnoreCase))
                response.Content = new StringContent("""
                    <searchRetrieveResponse xmlns="http://www.loc.gov/zing/srw/"><numberOfRecords>1</numberOfRecords><records>
                    <record><recordData><mods xmlns="http://www.loc.gov/mods/v3"><titleInfo><title>Star Trek Timelines</title></titleInfo>
                    <name type="personal"><namePart>Test Author</namePart><role><roleTerm>aut</roleTerm></role></name>
                    <identifier type="isbn">9798217305872</identifier></mods></recordData></record>
                    </records></searchRetrieveResponse>
                    """);
            else if (cql.Contains("Missing", StringComparison.OrdinalIgnoreCase))
                response.Content = new StringContent("""<searchRetrieveResponse xmlns="http://www.loc.gov/zing/srw/"><numberOfRecords>0</numberOfRecords></searchRetrieveResponse>""");
            else throw new Exception("A precise title match should not contact the fallback catalog.");
        }
        else throw new Exception("Unrecognized title-lookup request.");
        return Task.FromResult(response);
    }
}
