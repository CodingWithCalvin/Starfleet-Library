using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Controls;

public sealed partial class StoryArcEditor : StackPanel
{
    private readonly string[] ids;
    private readonly ComboBox arc, part;
    private readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private int?[] partValues = [null];
    public string ArcId => ids[Math.Max(0, arc.SelectedIndex)];
    public int? Part => partValues[Math.Clamp(part.SelectedIndex, 0, partValues.Length - 1)];

    public StoryArcEditor(Book book)
    {
        Spacing = 10;
        ids = new[] { "", "none" }.Concat(StoryArcs.Reference.Select(a => a.Id)).ToArray();
        if (!ids.Contains(book.StoryArcId)) ids = ids.Append(book.StoryArcId).ToArray();
        arc = new() { Header = "Story arc / collection", ItemsSource = ids.Select(id => id == "" ? "Automatic from ISBN / title" : id == "none" ? "No story arc" : StoryArcs.Reference.FirstOrDefault(a => a.Id == id)?.Name ?? id).ToArray(), SelectedIndex = Array.IndexOf(ids, book.StoryArcId), HorizontalAlignment = HorizontalAlignment.Stretch };
        part = new() { Header = "Arc book / part", HorizontalAlignment = HorizontalAlignment.Stretch };
        AppAppearance.StylePicker(arc); AppAppearance.StylePicker(part);
        Children.Add(arc); Children.Add(part); Children.Add(hint);
        FillParts(book.StoryArcPart); UpdateSuggestion(book);
        arc.SelectionChanged += (_, _) => FillParts(null);
    }
    private void FillParts(int? selected)
    {
        var reference = StoryArcs.Reference.FirstOrDefault(a => a.Id == ArcId);
        partValues = reference is null ? new int?[] { null } : new int?[] { null, 0 }.Concat(reference.Parts.Select(p => (int?)p.Number)).ToArray();
        part.ItemsSource = reference is null ? new[] { "Automatic / not set" } : new[] { "Match part from ISBN / title", "Complete arc omnibus" }.Concat(reference.Parts.Select(p => StoryArcs.PartLabel(p) + ": " + p.Title)).ToArray();
        if (reference is null && ArcId is not ("" or "none") && selected is not null)
        {
            partValues = [null, selected]; part.ItemsSource = new[] { "Automatic / not set", $"Saved part {selected} (reference unavailable)" };
        }
        part.SelectedIndex = Math.Max(0, Array.IndexOf(partValues, selected)); part.IsEnabled = reference is not null;
    }
    public void UpdateSuggestion(Book book)
    {
        var inferred = StoryArcs.Label(book with { StoryArcId = "", StoryArcPart = null });
        hint.Text = (inferred.Length > 0 ? "Recognized: " + inferred + ". " : "No arc recognized yet. ") + "Arc position is separate from the main series book number.";
    }
}
