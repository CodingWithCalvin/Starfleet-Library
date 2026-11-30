using System.Net;
using System.Text;

namespace StarfleetLibrary.Core;

public sealed record ShoppingPrintRow(string Title, string Authors, string Identification, string Format, string Isbn);
public sealed record ShoppingPrintDocument(string Title, string Scope, ShoppingPrintRow[] Rows, string[] Notes)
{
    public string ToHtml(bool interactive = true)
    {
        static string E(string value) => WebUtility.HtmlEncode(value);
        using var stream = typeof(ShoppingPrintDocument).Assembly.GetManifestResourceStream("StarfleetLibrary.Print.css")!;
        using var reader = new StreamReader(stream);
        var html = new StringBuilder("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>");
        html.Append(E(Title)).Append(" · Starfleet Library</title><style>").Append(reader.ReadToEnd()).Append("</style></head><body>");
        if (interactive) html.Append("<nav class=\"print-tools\"><button onclick=\"window.print()\">Print / Save as PDF</button><span>Choose a printer or Save as PDF. Close this tab to return to the app.</span></nav>");
        html.Append("<main class=\"shopping-print\"><div class=\"print-brand\">STARFLEET LIBRARY</div><h1>").Append(E(Title)).Append("</h1><p class=\"scope\">").Append(E(Scope))
            .Append("</p><p class=\"prepared\">").Append(Rows.Length).Append(Rows.Length == 1 ? " item" : " items").Append(" · Prepared ").Append(E(DateTime.Now.ToString("d"))).Append("</p>");
        if (Rows.Length == 0) html.Append("<p class=\"empty\">No books match these filters.</p>");
        else
        {
            html.Append("<table><thead><tr><th class=\"print-check\" scope=\"col\" aria-label=\"Found\"></th><th class=\"print-book\" scope=\"col\">Book / author</th><th class=\"print-identification\" scope=\"col\">Series / part</th><th class=\"print-format\" scope=\"col\">Format</th><th class=\"print-isbn\" scope=\"col\">ISBN</th></tr></thead><tbody>");
            foreach (var row in Rows)
                html.Append("<tr><td><span class=\"tick\"></span></td><td><strong>").Append(E(row.Title)).Append("</strong><span class=\"author\">").Append(E(row.Authors))
                    .Append("</span></td><td>").Append(E(row.Identification)).Append("</td><td>").Append(E(row.Format)).Append("</td><td class=\"isbn-value\">").Append(E(row.Isbn.Length == 0 ? "—" : row.Isbn)).Append("</td></tr>");
            html.Append("</tbody></table>");
        }
        if (Notes.Length > 0) { html.Append("<aside class=\"notes\">"); foreach (var note in Notes) html.Append("<p>").Append(E(note)).Append("</p>"); html.Append("</aside>"); }
        return html.Append("</main></body></html>").ToString();
    }
}

public static class ShoppingPrint
{
    private const string ReferenceNote = "ISBNs for missing books are reference editions; check the format and ISBN of the copy you find. Blank authors or ISBNs are unknown.";
    public static ShoppingPrintDocument Wishlist(IEnumerable<Book> filteredBooks, string scope) => new("Wishlist", scope,
        filteredBooks.Where(b => b.Ownership == OwnershipStatus.Wishlist).Select(b => new ShoppingPrintRow(b.Title, b.Authors,
            string.Join(" · ", new[] { b.CatalogLabel(), string.IsNullOrWhiteSpace(b.BookNumber) ? "" : "#" + b.BookNumber.Trim().TrimStart('#'), StoryArcs.Label(b) }.Where(s => s.Length > 0)), b.Format.DisplayName(), b.Isbn)).ToArray(),
        ["Each row is a saved wishlist edition. Check off a row when found."]);

    public static ShoppingPrintDocument Missing(IEnumerable<Book> catalog, string mode, TrekSeries? series, BookFormat? format,
        int first, int last, bool physicalOnly, bool startedArcsOnly, string? arcId)
    {
        var books = catalog.ToArray();
        var formatLabel = physicalOnly ? "Print books" : format?.DisplayName() ?? "Any format";
        var scope = string.Join(" · ", new[] { series?.DisplayName() ?? "All series", StoryArcs.Reference.FirstOrDefault(a => a.Id == arcId)?.Name ?? "All story arcs", formatLabel });
        var rows = new List<ShoppingPrintRow>(); var notes = new List<string> { ReferenceNote };
        if (mode == "buying")
        {
            var guide = BuyingGuide.Build(books, series, format, first, last, physicalOnly, startedArcsOnly, arcId);
            rows.AddRange(guide.Items.Select(item => new ShoppingPrintRow(item.Title,
                books.FirstOrDefault(b => b.Ownership == OwnershipStatus.Wishlist && b.Title.Equals(item.Title, StringComparison.OrdinalIgnoreCase))?.Authors ?? "",
                item.Identification, item.FormatLabel, item.Isbn)));
            notes.AddRange(guide.Warnings);
        }
        else if (mode == "arcs")
        {
            foreach (var arc in StoryArcs.Reference.Where(a => (series is null || a.Series.Contains(series.Value)) && (string.IsNullOrEmpty(arcId) || a.Id == arcId)))
            {
                var report = StoryArcs.Analyze(books, arc, format, physicalOnly, series);
                if (string.IsNullOrEmpty(arcId) && startedArcsOnly && report.OwnedCount == 0 && report.Unmatched.Length == 0) continue;
                rows.AddRange(report.Slots.Where(s => s.Missing).Select(s => new ShoppingPrintRow(s.Part.Title, "", arc.Name + " · " + StoryArcs.PartLabel(s.Part), formatLabel,
                    s.Part.Isbns.Select(IsbnUtility.Canonical).FirstOrDefault(isbn => isbn is not null) ?? "")));
                if (report.Unmatched.Length > 0) notes.Add($"{arc.Name}: review {report.Unmatched.Length} unmatched owned titles.");
            }
        }
        else if (mode == "numbers")
        {
            if (series is null) throw new InvalidOperationException("Choose a main series before printing missing numbers.");
            var report = NumberedBooks.Analyze(books, series.Value, format, first, last, physicalOnly, arcId);
            foreach (var slot in report.Slots.Where(s => s.Missing))
            {
                var reference = NumberedBooks.Reference.FirstOrDefault(n => n.Series == series && n.Number == slot.Number);
                rows.Add(new(reference?.Title ?? "Title unknown", "", $"{series.Value.ShortName()} #{slot.Number}", formatLabel, reference?.Isbn ?? ""));
            }
            notes.Add($"Based on saved book numbers; {report.NeedsNumber.Length} owned editions have blank or invalid numbers. Review numbering before shopping.");
        }
        else throw new ArgumentException("Unknown print view.", nameof(mode));
        if (mode != "arcs" && series is not null) scope += $" · Range #{first}–#{last}";
        if (mode != "numbers" && string.IsNullOrEmpty(arcId)) scope += startedArcsOnly ? " · Started story arcs only" : " · All supported story arcs";
        return new(mode == "buying" ? "Buying guide" : mode == "arcs" ? "Missing story-arc books" : "Missing numbered books", scope, rows.ToArray(), notes.ToArray());
    }
}
