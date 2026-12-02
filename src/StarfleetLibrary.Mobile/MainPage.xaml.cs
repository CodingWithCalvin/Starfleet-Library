using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using StarfleetLibrary.Core;
using StarfleetLibrary.Sync;
using StarfleetLibrary.Controls;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage : Page
{
    private readonly MobileStore store;
    private readonly HttpClient http;
    private readonly CoverImageCache coverCache;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(45) };
    private OwnershipStatus shelf;
    private string query = "";
    private int type = 1, format, shelfSeries, shelfArc;
    private bool covers, syncing, editing, detail;
    private ListViewBase? list;
    private TextBlock? count;
    private TextBlock? empty;

    public MainPage()
    {
        InitializeComponent();
        AppAppearance.Attach(this);
        store = new();
        http = new() { Timeout = TimeSpan.FromSeconds(25) };
        coverCache = new(http, store.CoverCacheDirectory, accountCover: book => store.Accounts.Library?.CoverFile(book));
        Loaded += async (_,_) =>
        {
            ShowShelf();
            if (Environment.GetEnvironmentVariable("STARFLEET_CI_SMOKE") == "1")
            {
                Console.WriteLine("STARFLEET_UI_READY");
#if APPEARANCE_SMOKE_TEST
                await RunAppearanceSmokeAsync();
                return;
#endif
            }
            await InitializeAccountAsync();
            ShowShelf();
            await SyncAsync();
            timer.Start();
        };
        timer.Tick += async (_,_) => { if (!editing && !scanning) await SyncAsync(); };
    }

    private async Task SyncAsync()
    {
        if (pairing || accountConnecting || syncing || store.LoadError is not null) { if (store.LoadError is not null) SyncStatus.Content = store.LoadError; return; }
        syncing = true;
        SyncStatus.Content = "Syncing your library…";
        try
        {
            if (store.Accounts.IsEnabled) { await SyncAccountAsync(); return; }
            var settings=await Services.PrivateConnection.ReadAsync();
            if(settings is null){SyncStatus.Content="Connect your library · Tap to scan a QR code";return;}
            using var privateHttp=settings.CreateClient();
            await store.SyncAsync(privateHttp, coverCache);
            SyncStatus.Content = store.Conflicts.Length > 0 ? $"{store.Conflicts.Length} changes need review · Tap here" : $"Synced {DateTime.Now:t} · Catalog saved here";
            if (!editing && !detail && !scanning) { if (numbering) RefreshNumbering(); else Refresh(); }
        }
        catch (Exception error) { SyncStatus.Content = (error is StarfleetLibrary.Accounts.AccountRequestException ? error.Message : ConnectionCode.ConnectionError(error)) + " · Tap to retry"; }
        finally { syncing = false; }
    }
    private async void SyncClicked(object sender,RoutedEventArgs e)
    {
        if (store.Accounts.IsEnabled) { await ShowAccountMenuAsync(); return; }
        try { if(await Services.PrivateConnection.ReadAsync() is null){await PairLibraryAsync();return;} }
        catch(Exception ex){await Message(ex.Message);return;}
        if (store.Conflicts.Length == 0) { await SyncAsync(); return; }
        foreach (var conflict in store.Conflicts.ToArray())
        {
            var local = conflict.Local is { } l ? $"{l.Title} · {l.Ownership.DisplayName()} · {l.Format.DisplayName()}\n{l.Notes}" : "Removed on this phone";
            var remote = conflict.Remote.Book is { } r ? $"{r.Title} · {r.Ownership.DisplayName()} · {r.Format.DisplayName()}\n{r.Notes}" : "Removed on another device";
            var dialog = new ContentDialog { RequestedTheme=AppAppearance.Theme, XamlRoot=XamlRoot,Title="Both devices changed this edition",Content=Txt($"THIS PHONE\n{local}\n\nOTHER DEVICE\n{remote}"),PrimaryButtonText="Keep phone version",SecondaryButtonText="Use other version",CloseButtonText="Later" };
            var answer = await dialog.ShowAsync();
            if (answer == ContentDialogResult.None) return;
            await store.ResolveAsync(conflict,answer == ContentDialogResult.Primary);
        }
        await SyncAsync();
    }
    private async void CollectionClicked(object sender,RoutedEventArgs e) { if (await LeaveEditor()) { shelf=OwnershipStatus.Owned;query="";ShowShelf(); } }
    private async void WishlistClicked(object sender,RoutedEventArgs e) { if (await LeaveEditor()) { shelf=OwnershipStatus.Wishlist;query="";ShowShelf(); } }
    private async void AddClicked(object sender,RoutedEventArgs e) { if (await LeaveEditor()) { if (store.Accounts.IsEnabled) await AddAccountBookAsync(); else ShowEditor(new Book { Ownership=shelf },true); } }
    private async Task<bool> LeaveEditor() => !editing || await Confirm("Discard this draft?","Your unsaved changes will be discarded.","Discard");

    private void ShowShelf()
    {
        editing=detail=numbering=false;
        Heading.Text=shelf == OwnershipStatus.Owned ? "Your collection" : "Your wishlist";
        CollectionNav.Background=Brush(shelf == OwnershipStatus.Owned ? "AccentSubtle" : "Surface");
        WishlistNav.Background=Brush(shelf == OwnershipStatus.Wishlist ? "AccentSubtle" : "Surface");
        Body.Children.Clear();Body.RowDefinitions.Clear();
        Body.RowDefinitions.Add(new() { Height=GridLength.Auto });Body.RowDefinitions.Add(new() { Height=new(1,GridUnitType.Star) });
        var controls=new StackPanel { Spacing=12,Margin=new(0,0,0,12) };
        var search=new TextBox { PlaceholderText="Search title, author or ISBN",Text=query,MinHeight=44 };
        AutomationProperties.SetName(search,"Search your library");
        search.TextChanged+=(_,_)=>{query=search.Text;Refresh();};
        var searchRow = new Grid { ColumnSpacing = 8 };
        searchRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        searchRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        searchRow.Children.Add(search);
        var scan = Btn("Scan", ScanClicked); AutomationProperties.SetName(scan, "Scan ISBN or barcode");
        Grid.SetColumn(scan, 1); searchRow.Children.Add(scan); controls.Children.Add(searchRow);
        shelfFilterButton = Btn("Filters", async (_, _) => await ShowShelfFiltersAsync());
        var layout = Btn(covers ? "List" : "Covers", (_, _) => { covers = !covers; ShowShelf(); });
        controls.Children.Add(ActionRow(shelfFilterButton, layout, Btn("Buying guide", (_, _) => ShowNumbering())));
        count=Txt("",12,"Muted");
        if (shelf == OwnershipStatus.Wishlist)
        {
            var totals = new Grid { ColumnSpacing = 8 };
            totals.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            totals.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            count.VerticalAlignment = VerticalAlignment.Center; totals.Children.Add(count);
            var print = Btn("Print", async (_, _) => await PrintShoppingAsync(() => ShoppingPrint.Wishlist(printableWishlist, WishlistPrintScope)));
            AutomationProperties.SetName(print, "Print wishlist"); Grid.SetColumn(print, 1); totals.Children.Add(print);
            controls.Children.Add(totals);
        }
        else controls.Children.Add(count);
        UpdateShelfFilterButton(); Body.Children.Add(controls);
        var content=new Grid();Grid.SetRow(content,1);Body.Children.Add(content);
        list=covers ? new GridView() : new ListView();
        list.SelectionMode=ListViewSelectionMode.None;list.IsItemClickEnabled=true;
        list.ItemTemplate=(DataTemplate)Resources[covers ? "ShelfCover" : "ShelfCard"];
        var style=new Style(covers ? typeof(GridViewItem) : typeof(ListViewItem));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty,covers ? new Thickness(0,0,10,14) : new Thickness(0,0,0,4)));
        list.ItemContainerStyle=style;
        list.ItemClick+=(_,e)=>ShowDetail(((MobileRow)e.ClickedItem).Book);
        content.Children.Add(list);
        empty=Txt("",18,"Muted");empty.Margin=new(10,32,10,0);empty.TextAlignment=TextAlignment.Center;empty.IsHitTestVisible=false;content.Children.Add(empty);
        Refresh();
    }
    private void Refresh()
    {
        if (list is null || editing || detail || numbering) return;
        var books=store.Books.Where(b=>b.Ownership==shelf).Where(b=>type==0 || b.Kind==(type==1 ? BookKind.Book : BookKind.Comic))
            .Where(b=>format==0 || (int)b.Format==format-1)
            .Where(b => BookClassification.Matches(b, shelfSeries == 0 ? null : (TrekSeries)(shelfSeries - 1), shelfArc == 0 ? null : StoryArcs.Reference[shelfArc - 1].Id))
            .Where(b=>query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(term=>$"{b.Title} {b.Authors} {b.Isbn} {BookClassification.MainSeries(b).DisplayName()} {b.CatalogLabel()} {StoryArcs.Label(b)}".Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderBy(b=>b.Title,StringComparer.OrdinalIgnoreCase).ThenBy(b=>b.Format).ToArray();
        var groups=covers ? CoverGroups.Group(books) : books.Select(book=>new[]{book}).ToArray();
        printableWishlist = books;
        list.ItemsSource=groups.Select(group=>new MobileRow(group[0],group.Select(CoverUrl).FirstOrDefault(url=>url is not null),group)).ToArray();
        count!.Text=(covers ? $"{groups.Length} {(groups.Length==1 ? "cover" : "covers")} · {books.Length} {(books.Length==1 ? "copy" : "copies")}" : $"{books.Length} {(books.Length==1 ? "edition" : "editions")}") + $" · {(shelf==OwnershipStatus.Owned ? "on your shelves" : "to look out for")}";
        empty!.Text=books.Length==0 ? query.Length>0 || format>0 || shelfSeries>0 || shelfArc>0 ? "No matching editions.\nTry another search or filter." : shelf==OwnershipStatus.Wishlist ? "Your next adventure starts here.\nTap + Add to save a book for later." : store.LastSync is null ? "Your library will appear after the first sync." : "No editions in this view.\nTap + Add or change the filters." : "";
    }
    private string? CoverUrl(Book book) => store.Accounts.IsEnabled ? store.CoverFile(book.Id) : coverCache.CachedUrl(book.CoverUrl) is { } path ? new Uri(path).AbsoluteUri : store.CoverFile(book.Id);
    private void ShowDetail(Book stale)
    {
        var book=store.Books.FirstOrDefault(x=>x.Id==stale.Id) ?? stale;
        Heading.Text="Edition details";
        detail=true;editing=false;
        var panel=PagePanel("Back to "+(numbering ? "missing books" : shelf==OwnershipStatus.Owned ? "collection" : "wishlist"),(_,_)=>ReturnToShelf());
        var image=new Image { Height=240,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center };
        if (CoverUrl(book) is { } cover) image.Source=new BitmapImage(new Uri(cover));panel.Children.Add(image);
        panel.Children.Add(Txt(book.CatalogLabel()+(book.BookNumber.Length>0 ? " · #"+book.BookNumber.TrimStart('#') : ""),12,"Accent",true));panel.Children.Add(Txt(book.Title,26,"Text",true));panel.Children.Add(Txt(book.Authors,16));
        if (StoryArcs.Label(book) is { Length: > 0 } arcLabel) panel.Children.Add(Txt(arcLabel,13,"Accent"));
        panel.Children.Add(Txt($"{book.Format.DisplayName()} · {book.Ownership.DisplayName()}",16,"Accent",true));
        var copies=CoverGroups.CopiesOf(book,store.Books).OrderBy(copy=>copy.AddedAt).ThenBy(copy=>copy.Id).ToArray();
        if(copies.Length>1)
        {
            var picker=Pick(copies.Select(CoverGroups.CopyLabel).ToArray(),Array.FindIndex(copies,copy=>copy.Id==book.Id));
            AutomationProperties.SetName(picker,"View a copy");
            picker.SelectionChanged+=(_,_)=>{if(picker.SelectedIndex>=0)ShowDetail(copies[picker.SelectedIndex]);};
            Label(panel,$"{copies.Length} copies · View a copy",picker);
        }
        if (book.Ownership==OwnershipStatus.Wishlist) panel.Children.Add(Btn("I bought this · Move to Collection",async (_,_)=>{if(await Save(book with { Ownership=OwnershipStatus.Owned },book)){shelf=OwnershipStatus.Owned;ShowDetail(book with { Ownership=OwnershipStatus.Owned });}},true));
        panel.Children.Add(Btn(store.Accounts.IsEnabled ? "Edit your copy" : "Edit edition",(_,_)=>ShowEditor(book,false)));
        if (store.Accounts.Library is { } account) panel.Children.Add(Btn("Propose book or cover correction", async (_, _) => await AccountDialogs.OpenDefinitionAsync(account, book.DefinitionId)));
        else panel.Children.Add(Btn("Find a cover",async (_,_)=>
        {
            if (XamlRoot is not { } root) return;
            var url = await CoverSearchDialog.ChooseAsync(root, http, coverCache, book);
            if (url is not null && await Save(book with { CoverUrl = url }, book)) ShowDetail(book with { CoverUrl = url });
        }));
        panel.Children.Add(Txt(string.Join("\n",new[]{book.Isbn.Length>0 ? "ISBN "+book.Isbn : "",book.Publisher,book.PublicationYear,book.Edition}.Where(x=>x.Length>0))));
        if(book.Notes.Length>0) {panel.Children.Add(Txt("Notes",16,"Text",true));panel.Children.Add(Txt(book.Notes));}
        panel.Children.Add(Btn("Remove this edition",async (_,_)=>{if(await Confirm("Remove this edition?",book.Title,"Remove")){try{await store.DeleteAsync(book.Id,book);ShowShelf();await SyncAsync();}catch(Exception ex){await Message(ex.Message);}}}));
    }
    private void ShowEditor(Book original,bool isNew)
    {
        if (store.Accounts.IsEnabled) { _ = EditAccountCopyAsync(original, isNew); return; }
        var expected = isNew ? null : original with { };
        editing=true;detail=false;Heading.Text=isNew ? "Add an edition" : "Edit edition";
        var panel=PagePanel("Cancel",async (_,_)=>{if(await LeaveEditor())ReturnToShelf();});
        var isbn=Field(panel,"ISBN (optional)",original.Isbn);var title=Field(panel,"Title",original.Title);var authors=Field(panel,"Author(s)",original.Authors);
        var number=Field(panel,"Book number (optional)",original.BookNumber);
        var series=Pick(Enum.GetValues<TrekSeries>().Select(x=>x.DisplayName()).ToArray(),(int)BookClassification.MainSeries(original));Label(panel,"Main series",series);
        var arcEditor = new StoryArcEditor(original); panel.Children.Add(arcEditor);
        var formatPicker=Pick(Enum.GetValues<BookFormat>().Select(x=>x.DisplayName()).ToArray(),(int)original.Format);
        var kind=Pick(["Book","COMIC"],(int)original.Kind);Label(panel,"Type",kind);
        void UpdateArcHint() => arcEditor.UpdateSuggestion(original with { Title = title.Text, Isbn = isbn.Text, Series = (TrekSeries)series.SelectedIndex, Kind = (BookKind)kind.SelectedIndex });
        title.TextChanged += (_, _) => UpdateArcHint(); isbn.TextChanged += (_, _) => UpdateArcHint();
        series.SelectionChanged += (_, _) => UpdateArcHint(); kind.SelectionChanged += (_, _) => UpdateArcHint();
        var ownership=Pick(["Collection","Wishlist"],(int)original.Ownership);Label(panel,"Save to",ownership);
        var notes=Field(panel,"Notes",original.Notes);notes.AcceptsReturn=true;notes.TextWrapping=TextWrapping.Wrap;notes.MinHeight=90;
        var status=Txt("",13,"Danger");panel.Children.Insert(3,status);
        var cover = Field(panel, "Cover image URL (optional)", original.CoverUrl ?? "");
        Book SearchDraft() => original with { Title = title.Text, Authors = authors.Text, Isbn = isbn.Text, Format = (BookFormat)formatPicker.SelectedIndex };
        var coverSearch = new EditionSearchPanel(http, coverCache, original, false, candidate => cover.Text = candidate.ImageUrl);
        formatPicker.SelectionChanged += (_, _) => coverSearch.SetQuery(SearchDraft());
        var coverExpander = new Expander { Header = "Find a replacement cover", Content = coverSearch, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        coverExpander.Expanding += (_, _) => coverSearch.SetQuery(SearchDraft()); panel.Children.Add(coverExpander);
        var isbnSearch = new EditionSearchPanel(http, coverCache, original, true, candidate => { isbn.Text = candidate.Isbn; status.Text = "ISBN selected. Review and save this edition."; });
        formatPicker.SelectionChanged += (_, _) => isbnSearch.SetQuery(SearchDraft());
        var isbnExpander = new Expander { Header = "Find ISBN by title / author", Content = isbnSearch, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        isbnExpander.Expanding += (_, _) => isbnSearch.SetQuery(SearchDraft()); panel.Children.Insert(3, isbnExpander);
        var lookup=Btn("Look up ISBN",async (_,_)=>
        {
            try
            {
                var matches=CatalogMatcher.ExactMatches(isbn.Text,store.Books);
                if(matches.Count>0)status.Text="Already in your library: "+string.Join(", ",matches.Select(b=>$"{b.Title} ({b.Format.DisplayName()}, {b.Ownership.DisplayName()})"));
                var found=await new ISBNLookup(http).FindAsync(isbn.Text);
                title.Text=found.Title;authors.Text=found.Authors;series.SelectedIndex=(int)found.Series;
                if(found.BookNumber.Length>0)number.Text=found.BookNumber;
                original=original with { Publisher=found.Publisher,PublicationYear=found.PublicationYear,PageCount=found.PageCount }; cover.Text = found.CoverUrl ?? "";
                if(matches.Count==0)status.Text=found.BookNumber.Length>0 ? $"Found {found.Series.ShortName()} #{found.BookNumber}. Check the edition before saving." : "Details found. No reliable book number was found; enter it from the cover if numbered.";
            }
            catch(Exception ex){status.Text=ex.Message;}
        });panel.Children.Insert(3,lookup);
        panel.Children.Insert(3, Txt("Your copy's format",13,"Muted",true)); panel.Children.Insert(4,formatPicker);
        panel.Children.Add(Btn("Save edition",async (_,_)=>
        {
            if (!string.IsNullOrWhiteSpace(cover.Text) && !BookCover.IsWebUrl(cover.Text)) { status.Text = "Use an http or https cover image URL, or leave it empty."; return; }
            var book=original with { Title=title.Text.Trim(),Authors=authors.Text.Trim(),Isbn=IsbnUtility.Normalize(isbn.Text),BookNumber=number.Text.Trim(),Series=(TrekSeries)series.SelectedIndex,StoryArcId=arcEditor.ArcId,StoryArcPart=arcEditor.Part,Format=(BookFormat)formatPicker.SelectedIndex,Kind=(BookKind)kind.SelectedIndex,Ownership=(OwnershipStatus)ownership.SelectedIndex,Notes=notes.Text.Trim(),CoverUrl=string.IsNullOrWhiteSpace(cover.Text) ? null : cover.Text.Trim() };
            if(book.ValidationError is { } error){status.Text=error;return;}
            var duplicates=CatalogMatcher.ExactMatches(book.Isbn,store.Books).Where(b=>b.Id!=book.Id).ToArray();
            if(duplicates.Length>0 && !await Confirm("Another copy is already saved",string.Join("\n",duplicates.Select(b=>$"{b.Title} · {b.Format.DisplayName()} · {b.Ownership.DisplayName()}")),"Save separate copy"))return;
            try{await store.SaveAsync(book,expected);editing=false;shelf=book.Ownership;ShowDetail(book);await SyncAsync();}catch(Exception ex){status.Text=ex.Message;}
        },true));
    }
    private async Task<bool> Save(Book book,Book expected){try{await store.SaveAsync(book,expected);await SyncAsync();return true;}catch(Exception ex){await Message(ex.Message);return false;}}
    private StackPanel PagePanel(string back,RoutedEventHandler action)
    {
        Body.Children.Clear();Body.RowDefinitions.Clear();var panel=new StackPanel { Spacing=14,Margin=new(0,0,0,24) };panel.Children.Add(Btn("‹  "+back,action));var scroll=new ScrollViewer { Content=panel,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };global::Uno.Toolkit.UI.SafeArea.SetInsets(scroll,global::Uno.Toolkit.UI.SafeArea.InsetMask.SoftInput);Body.Children.Add(scroll);return panel;
    }
    private async Task<bool> Confirm(string title,string text,string action)=>await new ContentDialog { RequestedTheme=AppAppearance.Theme, XamlRoot=XamlRoot,Title=title,Content=Txt(text),PrimaryButtonText=action,CloseButtonText="Cancel" }.ShowAsync()==ContentDialogResult.Primary;
    private async Task Message(string text)=>await new ContentDialog { RequestedTheme=AppAppearance.Theme, XamlRoot=XamlRoot,Title="Could not save",Content=Txt(text),CloseButtonText="OK" }.ShowAsync();
    private static TextBox Field(StackPanel panel,string name,string value){var box=new TextBox { Text=value,MinHeight=44 };AutomationProperties.SetName(box,name);Label(panel,name,box);return box;}
    private static void Label(StackPanel panel,string name,UIElement control){AutomationProperties.SetName(control,name);panel.Children.Add(Txt(name,13,"Muted",true));panel.Children.Add(control);}
    private static ComboBox Pick(string[] values,int selected)=>AppAppearance.StylePicker(new(){ItemsSource=values,SelectedIndex=selected,MinHeight=44,MinWidth=0,HorizontalAlignment=HorizontalAlignment.Stretch});
    private static Button Btn(string text,RoutedEventHandler click,bool primary=false){var button=new Button{Content=Txt(text,14,primary ? "OnFill" : "Text",true),MinHeight=46,Padding=new(14,10,14,10),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,Background=Brush(primary ? "AccentFill" : "Surface"),BorderBrush=Brush("Border"),CornerRadius=new(8)};if(primary)button.Style=(Style)Application.Current.Resources["AccentButtonStyle"];button.Click+=click;return button;}
    private static TextBlock Txt(string value,double size=14,string color="Muted",bool bold=false)=>new(){Text=value,FontSize=size,Foreground=Brush(color),TextWrapping=TextWrapping.Wrap,FontWeight=bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal};
    internal static SolidColorBrush Brush(string role) => AppAppearance.Brush(role);
}

public interface IShelfCard
{
    string Title { get; }
    string Authors { get; }
    string Label { get; }
    string Format { get; }
    string AccessibleName { get; }
    ImageSource? Cover { get; }
}

public sealed class MobileRow(Book book,string? cover,Book[] copies) : IShelfCard
{
    public Book Book=>book;
    public string Title=>book.Title;
    public string Authors=>book.Authors;
    public string Label=>book.CatalogLabel();
    public string Format=>book.Format.DisplayName();
    public CoverFormatBadge[] FormatBadges=>CoverFormatBadge.For(copies);
    public string AccessibleName=>$"{Title}, {Label}, {string.Join(", ", CoverGroups.FormatCounts(copies).Select(count=>count.Label))}";
    public ImageSource? Cover {get;}=cover is null ? null : new BitmapImage(new Uri(cover));
}
