using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using static FrightWorks.Skin;

namespace FrightWorks;

// The launcher's main screen, the same for every game: the games down the left (the rail, with the launcher itself at
// its foot) and the chosen one on the right (the pane): its name, how it stands, one big button (Play, Install) and a
// tile for each thing to open or do. Nothing here is drawn for one game; a game brings its name and a small picture.
//
// One item is selected at a time, in the rail or in the pane. Controller, keyboard and mouse all move that selection:
//   rail   up / down pick a game (the pane follows), right or A go into the pane
//   pane   the D-pad moves over the button and the tiles, left from the first column goes back to the rail, A does it,
//          B goes back to the rail
//   LB / RB (Q / E) show the previous or next game from anywhere, staying in the rail or the pane
// The mouse selects a pane item by moving over it and a game by clicking it.

// A game (or the launcher) in the rail.
sealed record HomeEntry(string Id, string Name, string Badge, Color BadgeColor, Color BadgeText, Bitmap? Icon, bool Dim);

// The big button or a tile of the pane. Enabled = false: shown dimmed, A does nothing (a job is running).
sealed record HomeAction(string Id, string Title, string? Sub, Color SubColor, Action Run, string Confirm = "Open", bool Enabled = true);

// What the pane shows for the chosen entry. Progress: 0 to 1 while a job runs, else null.
sealed record HomePane(string[] Title, string Status, Color StatusColor, double? Progress, HomeAction? Primary,
                       IReadOnlyList<HomeAction> Tiles, string About);

sealed class HomeItem : Control
{
    public enum Kinds { Game, Primary, Tile }

    public Kinds Kind { get; }
    public string Id { get; }
    string title = "";
    string? sub, badge;
    Color subColor = CreamDim, badgeColor, badgeText;
    Bitmap? icon;
    bool dim, shown, selected, active = true;
    public Action? Run;
    public string Confirm = "Select";
    readonly HomeScreen home;

    public HomeItem(HomeScreen home, Kinds kind, string id)
    {
        this.home = home;
        Kind = kind;
        Id = id;
        Focusable = true;
        FocusAdorner = null;  // the highlight is the focus mark
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public string Title { get => title; set { if (title == value) return; title = value; AutomationProperties.SetName(this, value); InvalidateVisual(); } }
    public string? Sub { get => sub; set { sub = value; InvalidateVisual(); } }
    public Color SubColor { get => subColor; set { subColor = value; InvalidateVisual(); } }
    public string? Badge { get => badge; set { badge = value; InvalidateVisual(); } }
    public Color BadgeColor { get => badgeColor; set { badgeColor = value; InvalidateVisual(); } }
    public Color BadgeText { get => badgeText; set { badgeText = value; InvalidateVisual(); } }
    public Bitmap? Icon { get => icon; set { icon = value; InvalidateVisual(); } }
    public bool Dim { get => dim; set { dim = value; InvalidateVisual(); } }
    // Enabled, the launcher's way: a dimmed item can still be selected (the grid keeps its shape) but does nothing.
    public bool Active { get => active; set { active = value; InvalidateVisual(); } }
    // The rail entry whose pane is showing.
    public bool Shown { get => shown; set { if (shown == value) return; shown = value; InvalidateVisual(); } }
    // The screen's selection (it keeps its mark while a menu or a dialog has the keyboard).
    public bool Selected { get => selected; internal set { if (selected == value) return; selected = value; InvalidateVisual(); } }

    public void Activate() { if (active) Run?.Invoke(); }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); home.ItemFocused(this); }
    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); InvalidateVisual(); }

    // Only a pointer that really moved selects (a pane redrawn under a resting pointer keeps the pad's selection); games
    // are picked with a click, or the pane would flicker through them on the way down the rail.
    static Point lastPointer = new(double.NaN, double.NaN);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var at = e.GetPosition(top);
        if (at == lastPointer) return;
        lastPointer = at;
        if (Kind != Kinds.Game && !selected) Focus(NavigationMethod.Pointer);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        Focus(NavigationMethod.Pointer);
        if (Kind != Kinds.Game) Activate();
    }

    public override void Render(DrawingContext g)
    {
        var r = new Rect(Bounds.Size);
        g.FillRectangle(Brushes.Transparent, r);  // the whole item takes the pointer, not only what is drawn on it
        switch (Kind)
        {
            case Kinds.Game: RenderGame(g, r); break;
            case Kinds.Primary: RenderPrimary(g, r); break;
            default: RenderTile(g, r); break;
        }
    }

    void RenderGame(DrawingContext g, Rect r)
    {
        if (shown)
            g.DrawGeometry(Brush(Argb(210, 72, 45, 118)), new Pen(Brush(selected ? Lime : WithAlpha(Lime, 110)), selected ? 2 : 1), Rounded(r.Deflate(1), 12));
        else if (selected)
            g.DrawGeometry(Brush(Argb(120, 72, 45, 118)), new Pen(Brush(Lime), 2), Rounded(r.Deflate(1), 12));
        else if (IsPointerOver)
            g.DrawGeometry(Brush(Argb(24, 255, 255, 255)), null, Rounded(r, 12));
        bool small = r.Width < 200;
        double size = Math.Min(small ? 40 : 54, r.Height - 16);
        var box = new Rect(10, Math.Round((r.Height - size) / 2), size, size);
        using (g.PushOpacity(dim ? 0.45 : 1))
        {
            if (icon != null)
            {
                using (g.PushGeometryClip(Rounded(box, 10))) g.DrawImage(icon, box);
            }
            else
            {
                // No picture for this game (a new one in the catalog): its initial on a plain tile.
                g.DrawGeometry(Brush(FieldHover), new Pen(Brush(WithAlpha(Purple, 200)), 1), Rounded(box, 10));
                var letter = MenuText.Display(title.Length > 0 ? title[..1].ToUpperInvariant() : "?", size * 0.6, Cream);
                g.DrawText(letter, new Point(box.X + (box.Width - letter.Width) / 2, box.Y + (box.Height - letter.Height) / 2 + 2));
            }
        }
        double x = box.Right + 12, width = Math.Max(1, r.Width - x - 8);
        var name = MenuText.Make(title, small ? 13 : 15, shown || selected ? Cream : CreamDim, FontWeight.SemiBold, width);
        bool hasBadge = !string.IsNullOrEmpty(badge);
        double top = Math.Round((r.Height - name.Height - (hasBadge ? 24 : 0)) / 2);
        g.DrawText(name, new Point(x, top));
        if (!hasBadge) return;
        var text = MenuText.Make(badge!, 11.5, badgeText, FontWeight.Bold, Math.Max(1, width - 18));
        var pill = new Rect(x, top + name.Height + 5, text.Width + 18, 19);
        g.DrawGeometry(Brush(badgeColor), null, Rounded(pill, 9.5));
        g.DrawText(text, new Point(pill.X + 9, pill.Y + Math.Round((pill.Height - text.Height) / 2)));
    }

    void RenderPrimary(DrawingContext g, Rect r)
    {
        var fill = !active ? WithAlpha(LimeDeep, 110) : selected ? Lime : LimeDeep;
        if (selected) g.DrawGeometry(Brush(Cream), null, Rounded(r, 15));
        g.DrawGeometry(Brush(fill), null, Rounded(selected ? r.Deflate(4) : r.Deflate(2), 12));
        double em = Math.Clamp(r.Height * 0.5, 20, 44);
        Skin.Text(g, title.ToUpperInvariant(), em, new Rect(0, r.Height * 0.06, r.Width, r.Height), Ink, default, 0);
    }

    void RenderTile(DrawingContext g, Rect r)
    {
        if (selected)
            g.DrawGeometry(Brush(Argb(225, 72, 45, 118)), new Pen(Brush(Lime), 2), Rounded(r.Deflate(1), 12));
        else
            g.DrawGeometry(Brush(Argb(IsPointerOver ? 235 : 205, 19, 10, 36)), new Pen(Brush(Argb(150, 110, 66, 172)), 1), Rounded(r.Deflate(0.5), 12));
        bool low = r.Height < 80;
        double pad = low ? 12 : 16, width = Math.Max(1, r.Width - 2 * pad);
        var name = MenuText.Display(title.ToUpperInvariant(), low ? 17 : 20, active ? Cream : WithAlpha(CreamDim, 120), width);
        g.DrawText(MenuText.Display(title.ToUpperInvariant(), low ? 17 : 20, Argb(170, 8, 4, 16), width), new Point(pad, pad + 2));
        g.DrawText(name, new Point(pad, pad));
        if (string.IsNullOrEmpty(sub)) return;
        var line = MenuText.Make(sub, 13, active ? subColor : WithAlpha(subColor, 110), FontWeight.Normal, width);
        g.DrawText(line, new Point(pad, pad + name.Height + (low ? 2 : 6)));
    }

    // Screen readers and UI automation: every item is a button.
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(HomeItem item) : ControlAutomationPeer(item), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        public void Invoke()
        {
            item.Focus(NavigationMethod.Directional);
            if (item.Kind != Kinds.Game) item.Activate();
        }
    }
}

sealed class HomeScreen : Panel
{
    public const string GamePrefix = "game:";
    readonly List<HomeItem> rail = new(), tiles = new();
    HomeItem? primary, selected;
    string? shownId;
    int columns = 3;
    readonly Backdrop backdrop;
    readonly TextBlock title, status, about;
    readonly ThemedBar bar;
    readonly PromptBar prompts;
    double railWidth = 290;

    // The pane was pointed at another entry (by the player): its id.
    public event Action<string>? ShownChanged;

    public HomeScreen(string buildId)
    {
        ClipToBounds = true;
        backdrop = new Backdrop(this);
        title = new TextBlock { FontFamily = Skin.Display, Foreground = Brush(Lime), TextWrapping = TextWrapping.Wrap };
        status = new TextBlock { FontFamily = BodyFamily, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        about = new TextBlock { FontFamily = BodyFamily, FontSize = 14.5, LineHeight = 21, Foreground = Brush(CreamDim), TextWrapping = TextWrapping.Wrap };
        bar = new ThemedBar { IsVisible = false, Maximum = 1000, Margin = default };
        prompts = new PromptBar { RightText = buildId };
        Children.Add(backdrop);
        Children.Add(title);
        Children.Add(status);
        Children.Add(bar);
        Children.Add(about);
        Children.Add(prompts);
        // The screen owns these keys, as the menus do theirs.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    void PromptsChanged() => prompts.InvalidateVisual();
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Prompts.Changed += PromptsChanged; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Prompts.Changed -= PromptsChanged; }

    // ----- What it shows -----
    public IReadOnlyList<HomeItem> Rail => rail;
    public IReadOnlyList<HomeItem> Tiles => tiles;
    public HomeItem? Primary => primary;
    public HomeItem? Selected => selected;
    public string? ShownId => shownId;
    public string SelectedId => selected?.Id ?? "";
    public bool InRail => selected is { Kind: HomeItem.Kinds.Game };
    public string[] TitleLines { get; private set; } = Array.Empty<string>();
    public string StatusText => status.Text ?? "";
    public double? Progress => bar.IsVisible ? bar.Value / 1000.0 : null;
    public IEnumerable<HomeItem> PaneItems => primary != null ? tiles.Prepend(primary) : tiles;
    public HomeItem? Item(string id) => rail.Concat(PaneItems).FirstOrDefault(i => i.Id == id);

    // The rail's entries, top to bottom; the one named last sits at the rail's foot (the launcher). Items are kept by
    // id, so the selection survives a refresh.
    public void SetEntries(IReadOnlyList<HomeEntry> entries, string shown, bool lastAtFoot)
    {
        var old = rail.ToDictionary(i => i.Id);
        rail.Clear();
        foreach (var e in entries)
        {
            string id = GamePrefix + e.Id;
            if (!old.Remove(id, out var item))
            {
                item = new HomeItem(this, HomeItem.Kinds.Game, id);
                Children.Add(item);
            }
            (item.Title, item.Badge, item.BadgeColor, item.BadgeText, item.Icon, item.Dim) = (e.Name, e.Badge, e.BadgeColor, e.BadgeText, e.Icon, e.Dim);
            rail.Add(item);
        }
        foreach (var gone in old.Values) Drop(gone);
        footEntry = lastAtFoot && rail.Count > 1;
        shownId = rail.Any(i => i.Id == GamePrefix + shown) ? shown : rail.FirstOrDefault()?.Id[GamePrefix.Length..];
        foreach (var item in rail) item.Shown = item.Id == GamePrefix + shownId;
        // The selection never stays on a game other than the shown one.
        if (selected is { Kind: HomeItem.Kinds.Game, Shown: false } && ShownItem is { } now)
        {
            if (selected.IsFocused) now.Focus(NavigationMethod.Directional); else Mark(now);
        }
        InvalidateArrange();  // Show, which always follows, settles a selection that lost its item
    }
    bool footEntry;

    public void Show(HomePane pane)
    {
        TitleLines = pane.Title;
        title.Text = string.Join("\n", pane.Title);
        status.Text = pane.Status;
        status.Foreground = Brush(pane.StatusColor);
        status.IsVisible = pane.Status.Length > 0;
        bar.IsVisible = pane.Progress != null;
        bar.Value = (int)Math.Round(Math.Clamp(pane.Progress ?? 0, 0, 1) * 1000);
        about.Text = pane.About;
        var old = PaneItems.ToDictionary(i => i.Id);
        HomeItem Make(HomeAction a, HomeItem.Kinds kind)
        {
            if (!old.Remove(a.Id, out var item) || item.Kind != kind)
            {
                if (item != null) Drop(item);
                item = new HomeItem(this, kind, a.Id);
                Children.Add(item);
            }
            (item.Title, item.Sub, item.SubColor, item.Run, item.Confirm, item.Active) = (a.Title, a.Sub, a.SubColor, a.Run, a.Confirm, a.Enabled);
            return item;
        }
        primary = pane.Primary != null ? Make(pane.Primary, HomeItem.Kinds.Primary) : null;
        tiles.Clear();
        foreach (var a in pane.Tiles) tiles.Add(Make(a, HomeItem.Kinds.Tile));
        foreach (var gone in old.Values) Drop(gone);
        Settle();
        InvalidateMeasure();
        InvalidateArrange();
        RefreshPrompts();
    }

    void Drop(HomeItem item)
    {
        bool focused = item.IsFocused;
        Children.Remove(item);
        if (selected != item) return;
        selected.Selected = false;
        selected = null;
        refocus |= focused;
    }
    bool refocus;

    // After a refresh: a selection whose item went away moves to the pane's first item, or the shown game.
    void Settle()
    {
        if (selected != null) return;
        var next = FirstInPane ?? ShownItem;
        if (next == null) return;
        if (refocus) next.Focus(NavigationMethod.Directional);
        else Mark(next);
        refocus = false;
    }

    HomeItem? FirstInPane => primary ?? tiles.FirstOrDefault();
    HomeItem? ShownItem => rail.FirstOrDefault(i => i.Shown) ?? rail.FirstOrDefault();

    void Mark(HomeItem item)
    {
        if (selected == item) return;
        if (selected != null) selected.Selected = false;
        selected = item;
        item.Selected = true;
        RefreshPrompts();
    }

    internal void ItemFocused(HomeItem item)
    {
        Mark(item);
        if (item.Kind == HomeItem.Kinds.Game) { lastColumn = 0; ShowEntry(item); }
    }

    void ShowEntry(HomeItem entry)
    {
        string id = entry.Id[GamePrefix.Length..];
        if (id == shownId) return;
        shownId = id;
        lastColumn = 0;
        foreach (var item in rail) item.Shown = item == entry;
        ShownChanged?.Invoke(id);
    }

    // Gives the keyboard back to the screen's selection (after a menu or a dialog closed).
    public void FocusSelected() => (selected ?? FirstInPane ?? ShownItem)?.Focus(NavigationMethod.Directional);

    public void Select(HomeItem item) => item.Focus(NavigationMethod.Directional);

    // The shown entry's first item (its big button), or its rail entry when its pane has nothing to select.
    public void SelectFirst() => (FirstInPane ?? ShownItem)?.Focus(NavigationMethod.Directional);

    void RefreshPrompts()
    {
        var items = new List<PromptBar.Item> { new(new[] { Prompts.Button.Move }, "Move", null) };
        if (selected is { Kind: HomeItem.Kinds.Game })
        {
            if (FirstInPane != null) items.Add(new(new[] { Prompts.Button.Confirm }, "Open", () => Handle(LauncherButtons.Confirm)));
        }
        else if (selected is { Active: true } item)
        {
            items.Add(new(new[] { Prompts.Button.Confirm }, item.Confirm, () => Handle(LauncherButtons.Confirm)));
            items.Add(new(new[] { Prompts.Button.Back }, "Games", () => Handle(LauncherButtons.Back)));
        }
        if (rail.Count > 1) items.Add(new(new[] { Prompts.Button.Previous, Prompts.Button.Next }, "Game", null));
        prompts.Items = items;
    }

    // ----- Input: a pad or key action -----
    public void Handle(LauncherButtons action)
    {
        if (selected == null) { FocusSelected(); if (selected == null) return; }
        switch (action)
        {
            case LauncherButtons.Previous or LauncherButtons.Next:
            {
                int at = rail.FindIndex(i => i.Shown), to = Math.Clamp(at + (action == LauncherButtons.Next ? 1 : -1), 0, rail.Count - 1);
                if (to == at || rail.Count == 0) return;
                bool inRail = InRail;
                ShowEntry(rail[to]);
                Select(inRail ? rail[to] : FirstInPane ?? rail[to]);
                return;
            }
            case LauncherButtons.Confirm:
                if (InRail) { if (FirstInPane is { } first) Select(first); }
                else selected.Activate();
                return;
            case LauncherButtons.Back:
                if (!InRail && ShownItem is { } entry) Select(entry);
                return;
        }
        if (action is not (LauncherButtons.Up or LauncherButtons.Down or LauncherButtons.Left or LauncherButtons.Right)) return;
        if (InRail)
        {
            int at = rail.IndexOf(selected);
            if (action == LauncherButtons.Up && at > 0) Select(rail[at - 1]);
            else if (action == LauncherButtons.Down && at < rail.Count - 1) Select(rail[at + 1]);
            else if (action == LauncherButtons.Right && FirstInPane is { } first) Select(first);
            return;
        }
        if (selected == primary)
        {
            if (action == LauncherButtons.Down && tiles.Count > 0) Select(tiles[Math.Min(lastColumn, tiles.Count - 1)]);
            else if (action == LauncherButtons.Left && ShownItem is { } entry) Select(entry);
            return;
        }
        int index = tiles.IndexOf(selected), column = index % columns;
        switch (action)
        {
            case LauncherButtons.Left:
                if (column > 0) Select(tiles[index - 1]);
                else if (ShownItem is { } entry) Select(entry);
                break;
            case LauncherButtons.Right:
                if (column < columns - 1 && index + 1 < tiles.Count) Select(tiles[index + 1]);
                break;
            case LauncherButtons.Up:
                if (index >= columns) Select(tiles[index - columns]);
                else if (primary != null) { lastColumn = column; Select(primary); }
                break;
            case LauncherButtons.Down:
                if (index + columns < tiles.Count) Select(tiles[index + columns]);
                else if (index / columns < (tiles.Count - 1) / columns) Select(tiles[^1]);  // a shorter last row
                break;
        }
    }
    int lastColumn;  // the column Up left for the big button, so Down goes back to it (forgotten in the rail)

    void OnKey(object? sender, KeyEventArgs e)
    {
        LauncherButtons action = e.Key switch
        {
            Key.Up => LauncherButtons.Up, Key.Down => LauncherButtons.Down, Key.Left => LauncherButtons.Left, Key.Right => LauncherButtons.Right,
            Key.Enter or Key.Space => LauncherButtons.Confirm, Key.Escape or Key.Back => LauncherButtons.Back,
            Key.Q or Key.PageUp => LauncherButtons.Previous, Key.E or Key.PageDown => LauncherButtons.Next,
            _ => LauncherButtons.None,
        };
        if (action == LauncherButtons.None) return;
        e.Handled = true;
        Prompts.UsedKeyboard();
        Handle(action);
    }

    // ----- Layout -----
    const double PromptHeight = 40;

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(double.IsInfinity(availableSize.Width) ? 1180 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 830 : availableSize.Height);
        Place(size, arrange: false);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize, arrange: true);
        return finalSize;
    }

    internal double RailWidth => railWidth;

    void Place(Size size, bool arrange)
    {
        void Put(Control c, Rect r)
        {
            if (arrange) c.Arrange(r); else c.Measure(r.Size);
        }
        Put(backdrop, new Rect(size));
        bool low = size.Height < 700;
        railWidth = Math.Round(Math.Clamp(size.Width * 0.25, 150, 290));
        double railPad = railWidth < 200 ? 8 : 14, entryHeight = low ? 62 : 76;
        double y = BrandHeight(railWidth) + 14;
        for (int i = 0; i < rail.Count; i++)
        {
            bool foot = footEntry && i == rail.Count - 1;
            double top = foot ? Math.Max(y, size.Height - entryHeight - 14) : y;
            Put(rail[i], new Rect(railPad, top, railWidth - 2 * railPad, entryHeight));
            y += entryHeight + 8;
        }

        double side = size.Width >= 1100 ? 36 : size.Width >= 700 ? 24 : 12;
        double left = railWidth + side, width = Math.Max(60, size.Width - left - side);
        var promptRect = new Rect(left, size.Height - PromptHeight - 8, width, PromptHeight);
        Put(prompts, promptRect);
        double bottom = promptRect.Y - 12;
        y = low ? 16 : 28;
        title.FontSize = width < 420 ? 30 : low ? 38 : 50;
        title.LineHeight = title.FontSize * 1.02;
        title.Measure(new Size(width, double.PositiveInfinity));
        Put(title, new Rect(left, y, width, title.DesiredSize.Height));
        y += title.DesiredSize.Height + 4;
        if (status.IsVisible)
        {
            status.Measure(new Size(width, double.PositiveInfinity));
            Put(status, new Rect(left, y, width, status.DesiredSize.Height));
            y += status.DesiredSize.Height;
        }
        if (bar.IsVisible)
        {
            Put(bar, new Rect(left, y + 8, Math.Min(420, width), 12));
            y += 20;
        }
        y += low ? 12 : 20;
        if (primary != null)
        {
            double h = low ? 60 : 84;
            Put(primary, new Rect(left, y, Math.Min(360, width), h));
            y += h + (low ? 14 : 26);
        }
        columns = width >= 560 ? 3 : width >= 250 ? 2 : 1;
        int rows = (tiles.Count + columns - 1) / columns;
        const double gap = 14;
        // The tiles take what height there is, between a line of text and the full tile.
        double tileHeight = rows == 0 ? 0 : Math.Clamp((bottom - y - gap * (rows - 1)) / rows, 44, low ? 84 : 112);
        double tileWidth = (width - gap * (columns - 1)) / columns;
        for (int i = 0; i < tiles.Count; i++)
            Put(tiles[i], new Rect(left + (i % columns) * (tileWidth + gap), y + (i / columns) * (tileHeight + gap), tileWidth, tileHeight));
        y += rows * (tileHeight + gap) + (rows > 0 ? 8 : 0);
        about.Measure(new Size(Math.Min(width, 720), double.PositiveInfinity));
        bool room = y + about.DesiredSize.Height <= bottom;
        about.Opacity = room ? 1 : 0;  // not hidden: a hidden block would not be measured again
        Put(about, new Rect(left, y, Math.Min(width, 720), about.DesiredSize.Height));
    }

    static double BrandSize(double railWidth) => railWidth >= 260 ? 25 : railWidth >= 200 ? 20 : 15;
    static double BrandHeight(double railWidth) => 18 + BrandSize(railWidth) * 2.1;

    // The night behind everything, the rail's panel and the launcher's name on it (a Panel can't draw itself).
    sealed class Backdrop : Control
    {
        readonly HomeScreen home;
        public Backdrop(HomeScreen home) => this.home = home;

        public override void Render(DrawingContext g)
        {
            var r = new Rect(Bounds.Size);
            g.FillRectangle(Vertical(BoardTop, Field), r);
            var glow = new RadialGradientBrush
            {
                Center = new RelativePoint(0.78, 0, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.78, 0, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.7, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.6, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Argb(120, 74, 46, 126), 0), new GradientStop(Argb(0, 74, 46, 126), 1) },
            };
            g.FillRectangle(glow, r);
            // A few stars, always the same ones.
            var random = new Random(419);
            for (int i = 0; i < 46; i++)
            {
                double x = random.NextDouble() * r.Width, y = random.NextDouble() * r.Height * 0.55, size = 0.6 + random.NextDouble() * 0.9;
                g.DrawEllipse(Brush(Argb(60 + random.Next(110), 255, 255, 255)), null, new Point(x, y), size, size);
            }
            double w = home.railWidth;
            g.FillRectangle(Brush(Argb(216, 19, 10, 36)), new Rect(0, 0, w, r.Height));
            g.DrawLine(new Pen(Brush(Argb(150, 110, 66, 172)), 1), new Point(w - 0.5, 0), new Point(w - 0.5, r.Height));
            double em = BrandSize(w), x0 = w < 200 ? 10 : 22;
            MenuText.DrawDisplay(g, "FRIGHTWORKS", em, Argb(255, 201, 169, 255), new Point(x0, 18), w - x0 - 4);
            MenuText.DrawDisplay(g, "LAUNCHER", em, Lime, new Point(x0, 18 + em * 1.02), w - x0 - 4);
            // The line over the prompts, as in the menus.
            double side = r.Width >= 1100 ? 36 : r.Width >= 700 ? 24 : 12, lineY = Math.Round(r.Height - PromptHeight - 14) + 0.5;
            g.DrawLine(new Pen(Brush(Argb(110, 110, 66, 172)), 1), new Point(w + side, lineY), new Point(r.Width - side, lineY));
        }
    }
}
