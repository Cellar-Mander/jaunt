using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Jaunt.Core.Browser;
using Jaunt.Core.Display;
using Jaunt.Core.Images;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;
using Jaunt.Listings;
using Jaunt.Travel;

namespace Jaunt.Windows;

/// <summary>
/// The listing browser: the day-grouped list of listings on the left and the selected listing's
/// details on the right, or one column showing either when the window is narrow. Lists in-game and xivpf Party Finder ads with an address, FFXIV Venues venues
/// with an address, Partake events and FFXIV RP Event Calendar events with an address or location, on
/// worlds in the region picked (<see cref="RegionFilter"/>), at the openings <see cref="Schedules.Listed"/> picks. Listings at
/// one address with overlapping openings, and ads with identical text, show as one entry
/// (<see cref="Duplicates"/>). Search and
/// filter chips above the list narrow it (<see cref="ListingFilters"/>).
/// </summary>
internal sealed class ListingsWindow : Window
{
    /// <summary>Shown when there is nothing to list; one is picked each time the list becomes empty.</summary>
    private static readonly string[] EmptyLines =
    [
        "No one here but us chickens.",
        "The wards are quiet. Too quiet.",
        "Even the bartenders have gone home.",
        "Nothing on tonight. Perhaps host something?",
        "Tumbleweeds roll through the plaza.",
    ];

    /// <summary>Lines of About shown before "Read more".</summary>
    private const int AboutLines = 6;

    private readonly ListingCache cache;
    private readonly Lifestream lifestream;
    private readonly GamePartyFinder partyFinder;
    private readonly HousingMap housingMap;
    private readonly INotificationManager notifications;
    private readonly Configuration configuration;
    private readonly CalendarOpener calendar;
    private readonly Action fetchSources;
    private readonly Action saveCache;
    private readonly HeldFont titleFont;
    private readonly HeldFont iconFont;
    private readonly ImageStore images;
    private readonly ForwarderLookups forwarderLookups;
    private readonly ITextureProvider textures;

    // Each icon's drawn shape (top left and bottom right) in the icon font at a size, or null if it lacks the icon,
    // with its text, as ToIconString makes a new string on every call
    private static readonly Dictionary<(FontAwesomeIcon, float), (Vector2 Min, Vector2 Max, string Text)?> IconShapes = [];

    // The list itself, and the frame it was last warmed on, as the window and the visit check both warm it
    private readonly RegionFilter regions;
    private readonly BrowserList browserList;
    private int warmFrame = -1;
    private const int WarmMillisecondsPerFrame = 4;

    private int emptyLine = -1;
    private bool aboutExpanded;

    // Whether the list's next draw scrolls it to the top, set once another region is listed
    private bool scrollListToTop;

    // In the single-column layout, whether the selected listing's details show in place of the list
    private bool showingDetail;

    // Texts cut to a width, worked out once per text and width rather than every frame
    private readonly Dictionary<(string Text, int Width, int FontSize), string> fitted = [];
    private readonly Dictionary<(string Text, int Width), string> aboutCuts = [];

    // The selected listing's About, whole and cut, and its location as text, as UTF-8: Dalamud copies
    // a string of 511 bytes or more into a buffer rented from ArrayPool, which can allocate
    private readonly Utf8Slot aboutText = new();
    private readonly Utf8Slot aboutCutText = new();
    private readonly Utf8Slot freeLocationText = new();
    private readonly Utf8Slot titleLineText = new();

    // Worked out once each time the list is worked out (see BrowserList.Stale) rather than every
    // frame, as formatting allocates: each day's heading, each row's status line on its first draw,
    // the count, and what the detail pane shows of the selected entry
    private readonly List<(string Main, string Dimmed)> headings = [];
    private readonly Dictionary<BrowserEntry<BrowserRow>, (string Text, bool Open)> statuses = new(ReferenceEqualityComparer.Instance);
    private string countText = "0 listings";
    private DetailView? detail;
    // Where Map opens the map for each of the detail's addresses, if anywhere: a housing address's plot or building
    private MapSpot?[] detailSpots = [];

    // Each row's icon and splash image slots, worked out on its first draw after the list is, as
    // finding their sources allocates; and each kept image's texture, found once per file
    private readonly Dictionary<BrowserRow, (ImageSlot Icon, ImageSlot Splash, string? Backdrop)> imageSlots = new(ReferenceEqualityComparer.Instance);
    // Each entry's xiv.fyi codes not yet looked up, from its calendar members, worked out on its first draw after the list is
    private readonly Dictionary<BrowserRow, IReadOnlyList<string>> forwarderCodes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, KeptTexture> imageTextures = new(StringComparer.Ordinal);

    // The game art standing in for missing splash images, and each loading screen's texture once first drawn, by its path
    private readonly Backdrops backdrops;
    private readonly Dictionary<string, KeptTexture> backdropTextures = new(StringComparer.Ordinal);

    // The part of a loading screen shown, leaving out its dark top edge and the fade along its bottom
    private static readonly Vector2 BackdropMin = new(0, 0.05f);
    private static readonly Vector2 BackdropMax = new(1, 0.85f);

    /// <summary>A texture drawn when kept or shown as a placeholder, and the wrapper Dalamud last gave for drawing it.</summary>
    private sealed class KeptTexture(ISharedImmediateTexture texture)
    {
        public ISharedImmediateTexture Texture { get; } = texture;

        public IDalamudTextureWrap? Wrap { get; set; }
    }

    // The removable chip for each tag picked, as ListingFilters.Labels lists them
    private static readonly string[] TagChipLabels = [.. ListingFilters.Labels.Select(l => $"{l.Label} ×")];
    private static readonly string[] TagChipTips = [.. ListingFilters.Labels.Select(l => $"Stop requiring {l.Label}")];

    // On the chip and in the Filters menu
    private const string SfwOnlyTip = "Leave out NSFW and adults-only listings";

    // The single-column layout's Filters button for each count of filters on, the region among them, so drawing it doesn't allocate
    private static readonly string[] FilterButtonLabels =
        [.. Enumerable.Range(0, ListingFilters.MaxOnCount + 2).Select(n => (n == 0 ? "Filters" : $"Filters · {n}") + "##filtersMenu")];

    // Below this many font heights of width the list and details share one column; in font heights, so a raised font scale switches at a wider window
    private const float TwoColumnFontHeights = 45;

    /// <summary>What <see cref="Draw"/> allocates, for the self-test; see "Per-frame code" in CONTRIBUTING.md.</summary>
    internal AllocationWatch DrawAllocations { get; } = new();

    /// <param name="gazetteer">Worlds, for the address parser and to correct venues' and events' worlds when shown.</param>
    /// <param name="places">The zones outside housing that ads and locations name, for Location.</param>
    /// <param name="partyFinder">Opens Party Finder ads in the game, from the footer's Party Finder.</param>
    /// <param name="fetchSources">Fetches each fetched source whose cooldown has passed; called on opening and when another region is picked.</param>
    /// <param name="saveCache">Saves the listing cache, after a mark changes.</param>
    /// <param name="regions">The region to list, which the Region chip picks.</param>
    /// <param name="blacklist">The players blacklisted (<see cref="Blacklist.Players"/>), whose ads and shouts aren't shown.</param>
    /// <param name="openSettings">Opens the Settings window, from the title bar's cog.</param>
    /// <param name="titleFont">The larger font listing titles are drawn in; owned by the caller.</param>
    /// <param name="iconFont">Dalamud's icon font, for the marks; owned by the caller.</param>
    /// <param name="images">Fetches and keeps icons and splash images; owned by the caller.</param>
    /// <param name="forwarderLookups">Looks up where calendar events' xiv.fyi links lead as they come into view; owned by the caller.</param>
    /// <param name="textures">Loads the kept images and the district art for drawing.</param>
    /// <param name="backdrops">The loading screens standing in for missing splash images (<see cref="PlaceholderArt.Backdrops"/>).</param>
    /// <param name="calendar">Adds an opening to the user's calendar, from the detail pane's calendar button.</param>
    public ListingsWindow(
        ListingCache cache, Gazetteer gazetteer, GamePlaces places, Lifestream lifestream, GamePartyFinder partyFinder, HousingMap housingMap, INotificationManager notifications, Configuration configuration, Action fetchSources,
        Action saveCache, RegionFilter regions, Func<IReadOnlySet<string>> blacklist, Action openSettings, HeldFont titleFont, HeldFont iconFont, ImageStore images, ForwarderLookups forwarderLookups, ITextureProvider textures,
        Backdrops backdrops, CalendarOpener calendar)
        : base("Jaunt###JauntListings")
    {
        this.calendar = calendar;
        this.titleFont = titleFont;
        this.iconFont = iconFont;
        this.images = images;
        this.forwarderLookups = forwarderLookups;
        this.textures = textures;
        this.backdrops = backdrops;
        this.fetchSources = fetchSources;
        this.saveCache = saveCache;
        this.cache = cache;
        this.lifestream = lifestream;
        this.partyFinder = partyFinder;
        this.housingMap = housingMap;
        this.notifications = notifications;
        this.configuration = configuration;
        this.regions = regions;
        browserList = new BrowserList(
            cache, gazetteer, places, configuration, regions, blacklist, saveCache, configuration.Save, ShownText.Fold,
            e => Plugin.Log.Warning(e, "Parsing cached listings failed; listing them without what couldn't be parsed"),
            TimeZoneInfo.Local);
        Size = new Vector2(900, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 320), MaximumSize = new Vector2(2400, 1600) };
        TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Cog,
            IconOffset = new Vector2(2, 1),
            Click = _ => openSettings(),
            ShowTooltip = () => ImGui.SetTooltip("Settings"),
        });
    }

    public override void OnOpen()
    {
        fetchSources();
        browserList.Invalidate();
        aboutExpanded = false;
        showingDetail = false;
    }

    public override void OnClose()
    {
        titleFont.Release();
        iconFont.Release();
    }

    public override void Draw()
    {
        DrawAllocations.Start();
        try
        {
            DrawContents();
        }
        finally
        {
            DrawAllocations.Stop();
        }
    }

    private void DrawContents()
    {
        titleFont.BeginFrame();
        iconFont.BeginFrame();
        var now = DateTimeOffset.UtcNow;
        // What lookups found is recorded before the list is worked out, so it shows their sites this frame
        if (forwarderLookups.Apply(cache.Forwards, now))
        {
            // Recording a site and saving allocate, as a fetch's recording does
            AllocationWatch.Filled();
            saveCache();
        }
        // A region just picked keeps the last one's list up for the few frames it takes to warm
        if (Warm(now))
        {
            Refresh(now);
        }
        else if (!browserList.Built)
        {
            ImGui.TextUnformatted("Loading listings...");
            return;
        }

        if (browserList.LoggedOut)
        {
            ImGui.TextWrapped("Log in to a character to see its region's venues.");
            return;
        }

        if (ImGui.GetContentRegionAvail().X < TwoColumnFontHeights * ImGui.GetFontSize())
        {
            DrawSingleColumn(now);
            return;
        }

        DrawFilters(now);

        var listWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.4f, 240 * ImGuiHelpers.GlobalScale, 420 * ImGuiHelpers.GlobalScale);
        using (var list = ImRaii.Child("##list", new Vector2(listWidth, 0), true))
        {
            if (list.Success)
                DrawList(now);
        }

        ImGui.SameLine();
        using (var detail = ImRaii.Child("##detail", Vector2.Zero, true))
        {
            if (detail.Success)
                DrawDetail(now);
        }
    }

    /// <summary>
    /// The narrow window's layout: the list under the search box and a Filters button, or the selected
    /// listing's details under a Back to listings button once one is picked.
    /// </summary>
    private void DrawSingleColumn(DateTimeOffset now)
    {
        if (showingDetail && browserList.Groups.Count > 0 && SelectedKey is { } key && browserList.Lists(key))
        {
            if (IconButton("##back", FontAwesomeIcon.ChevronLeft, "Back to listings"))
                showingDetail = false;
            using var detailChild = ImRaii.Child("##detail", Vector2.Zero, true);
            if (detailChild.Success)
                DrawDetail(now);
            return;
        }

        // With nothing to show, such as the listing no longer being listed, it goes back to the list for good
        showingDetail = false;
        DrawFilterButton(now);
        ImGui.TextDisabled(countText);
        using var list = ImRaii.Child("##list", Vector2.Zero, true);
        if (list.Success)
            DrawList(now);
    }

    /// <summary>The search box, then a "Filters · n" button at the end of the line, opening a menu of every filter.</summary>
    private void DrawFilterButton(DateTimeOffset now)
    {
        var filters = configuration.Filters;
        var style = ImGui.GetStyle();
        var label = FilterButtonLabels[ListingFilters.OnCount(filters) + (regions.Changed ? 1 : 0)];
        var buttonWidth = ImGui.CalcTextSize(label, true).X + (style.FramePadding.X * 2);
        ImGui.SetNextItemWidth(Math.Max(1, ImGui.GetContentRegionAvail().X - buttonWidth - style.ItemSpacing.X));
        DrawSearch(now);
        ImGui.SameLine();
        if (ImGui.Button(label))
            ImGui.OpenPopup("##filters");

        var changed = false;
        using (var popup = ImRaii.Popup("##filters"))
        {
            if (popup.Success)
            {
                var on = filters.SfwOnly;
                if (FilterCheckbox("SFW only", ref on, SfwOnlyTip))
                    (changed, filters.SfwOnly) = (true, on);
                on = filters.Favourites;
                if (FilterCheckbox("Favourites", ref on, "List only favourites"))
                    (changed, filters.Favourites) = (true, on);
                on = filters.HideVisited;
                if (FilterCheckbox("Hide visited", ref on, "Leave out places and events marked visited"))
                    (changed, filters.HideVisited) = (true, on);
                on = filters.ShowHidden;
                if (FilterCheckbox("Show hidden", ref on, "List hidden venues too"))
                    (changed, filters.ShowHidden) = (true, on);
                ImGui.Separator();
                ImGui.TextDisabled("Region");
                DrawRegionButtons();
                ImGui.Separator();
                ImGui.TextDisabled("Tags");
                changed |= DrawTagCheckboxes(filters);
            }
        }

        if (changed)
        {
            configuration.Save();
            ApplyFilters(now);
        }
    }

    private static bool FilterCheckbox(string label, ref bool on, string tip)
    {
        var clicked = ImGui.Checkbox(label, ref on);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tip);
        return clicked;
    }

    /// <summary>A checkbox per interest, ticked when the filters require it; returns whether one changed.</summary>
    private static bool DrawTagCheckboxes(BrowserFilters filters)
    {
        var changed = false;
        for (var i = 0; i < ListingFilters.Labels.Count; i++)
        {
            var (interest, label) = ListingFilters.Labels[i];
            var on = (filters.Tags & interest) != 0;
            if (ImGui.Checkbox(label, ref on))
                (changed, filters.Tags) = (true, filters.Tags ^ interest);
        }

        return changed;
    }

    /// <summary>A radio button per region, the one listed filled; picking another lists it and fetches what is due there.</summary>
    /// <returns>Whether one was picked.</returns>
    private bool DrawRegionButtons()
    {
        var current = regions.Current;
        var home = regions.Home;
        var changed = false;
        for (var i = 0; i < regions.Regions.Count; i++)
        {
            var (region, label, homeLabel) = regions.Regions[i];
            if (!ImGui.RadioButton(ReferenceEquals(region, home) ? homeLabel : label, ReferenceEquals(region, current)) || ReferenceEquals(region, current))
                continue;
            // Not saved: it lasts until logout
            regions.Pick(region);
            fetchSources();
            changed = true;
        }

        return changed;
    }

    /// <summary>The search box at the next item's width; a change applies at once and is saved once the box loses focus.</summary>
    private void DrawSearch(DateTimeOffset now)
    {
        var filters = configuration.Filters;
        var search = filters.Search;
        if (ImGui.InputTextWithHint("##search", "Search", ref search, 200))
        {
            filters.Search = search;
            ApplyFilters(now);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
            configuration.Save();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Every word must match a name, text or tag.\n-word leaves out listings with it.\n\"two words\" matches the phrase.");
    }

    /// <summary>
    /// The search box and filter chips, wrapping onto more lines when the window is narrow, with the
    /// count of entries listed at the right. A change applies at once and is saved; search text is
    /// saved once the box loses focus.
    /// </summary>
    private void DrawFilters(DateTimeOffset now)
    {
        var filters = configuration.Filters;
        var changed = false;

        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        DrawSearch(now);

        if (Chip("SFW only", filters.SfwOnly, SfwOnlyTip))
            (changed, filters.SfwOnly) = (true, !filters.SfwOnly);
        if (Chip("Favourites", filters.Favourites, "List only favourites"))
            (changed, filters.Favourites) = (true, !filters.Favourites);
        if (Chip("Hide visited", filters.HideVisited, "Leave out places and events marked visited"))
            (changed, filters.HideVisited) = (true, !filters.HideVisited);
        if (Chip("Show hidden", filters.ShowHidden, "List hidden venues too"))
            (changed, filters.ShowHidden) = (true, !filters.ShowHidden);

        if (MenuChip("##regionMenu", regions.CurrentLabel, regions.Changed, "List another region's listings until you log out"))
            ImGui.OpenPopup("##region");
        if (MenuChip("##tagsMenu", "Tags", false, "List only listings with every tag picked"))
            ImGui.OpenPopup("##tags");

        // Indexed, as enumerating through the list's interface allocates
        for (var i = 0; i < ListingFilters.Labels.Count; i++)
        {
            var interest = ListingFilters.Labels[i].Interest;
            if ((filters.Tags & interest) != 0 && Chip(TagChipLabels[i], true, TagChipTips[i]))
                (changed, filters.Tags) = (true, filters.Tags & ~interest);
        }

        // At the right of the last line, or alone on the next when it doesn't fit
        var count = countText;
        var countWidth = ImGui.CalcTextSize(count).X;
        FlowNext(countWidth);
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetContentRegionMax().X - countWidth));
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(count);

        // Last, so its items don't count as the line's last item for the chips' wrapping
        using (var popup = ImRaii.Popup("##region"))
        {
            // One can be picked, so the menu is done with then
            if (popup.Success && DrawRegionButtons())
                ImGui.CloseCurrentPopup();
        }

        using (var popup = ImRaii.Popup("##tags"))
        {
            if (popup.Success)
                changed |= DrawTagCheckboxes(filters);
        }

        if (changed)
        {
            configuration.Save();
            ApplyFilters(now);
        }
    }

    /// <summary>A rounded toggle on the filter line, filled while on; returns whether it was clicked.</summary>
    private static bool Chip(string label, bool on, string tip)
    {
        var style = ImGui.GetStyle();
        FlowNext(ImGui.CalcTextSize(label).X + (style.FramePadding.X * 2));
        bool clicked;
        using (Scoped.Style(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2))
        using (Scoped.Style(ImGuiStyleVar.FrameBorderSize, Math.Max(1, ImGuiHelpers.GlobalScale)))
        using (Scoped.Color(ImGuiCol.Button, on ? style.Colors[(int)ImGuiCol.Header] : Vector4.Zero))
        using (Scoped.Color(ImGuiCol.Text, style.Colors[on ? (int)ImGuiCol.Text : (int)ImGuiCol.TextDisabled]))
            clicked = ImGui.Button(label);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tip);
        return clicked;
    }

    /// <summary>A <see cref="Chip"/> that opens a menu, with a downward caret after its label to say so.</summary>
    /// <param name="id">The button's ID, hidden ("##tagsMenu").</param>
    private bool MenuChip(string id, string label, bool on, string tip)
    {
        var style = ImGui.GetStyle();
        var labelWidth = ImGui.CalcTextSize(label).X;
        var caretSize = ImGui.GetFontSize() * 0.6f;
        var width = labelWidth + style.ItemInnerSpacing.X + caretSize + (style.FramePadding.X * 2);
        FlowNext(width);
        bool clicked;
        using (Scoped.Style(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2))
        using (Scoped.Style(ImGuiStyleVar.FrameBorderSize, Math.Max(1, ImGuiHelpers.GlobalScale)))
        using (Scoped.Color(ImGuiCol.Button, on ? style.Colors[(int)ImGuiCol.Header] : Vector4.Zero))
            clicked = ImGui.Button(id, new Vector2(width, ImGui.GetFrameHeight()));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tip);
        var min = ImGui.GetItemRectMin();
        var drawList = ImGui.GetWindowDrawList();
        var colour = ImGui.GetColorU32(on ? ImGuiCol.Text : ImGuiCol.TextDisabled);
        drawList.AddText(min + style.FramePadding, colour, label);
        var caretX = min.X + style.FramePadding.X + labelWidth + style.ItemInnerSpacing.X + (caretSize / 2);
        DrawIcon(drawList, FontAwesomeIcon.CaretDown, new Vector2(caretX, (min.Y + ImGui.GetItemRectMax().Y) / 2), caretSize, colour);
        return clicked;
    }

    /// <summary>Keeps the next item on the line when <paramref name="width"/> more fits, else lets it start a new line.</summary>
    private static void FlowNext(float width)
    {
        var lineEnd = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X;
        if (lineEnd + ImGui.GetStyle().ItemSpacing.X + width <= ImGui.GetContentRegionMax().X)
            ImGui.SameLine();
    }

    private void DrawList(DateTimeOffset now)
    {
        if (scrollListToTop)
        {
            ImGui.SetScrollY(0);
            scrollListToTop = false;
        }

        var groups = browserList.Groups;
        if (groups.Count == 0)
        {
            if (browserList.UnfilteredCount == 0)
            {
                ImGui.TextWrapped(EmptyLines[emptyLine]);
            }
            else
            {
                ImGui.TextWrapped("No listings match these filters.");
                ImGui.TextDisabled("Try removing some, or clearing the search.");
            }

            return;
        }

        var locale = CultureInfo.CurrentCulture;
        var style = ImGui.GetStyle();
        float titleHeight;
        using (titleFont.Push())
            titleHeight = ImGui.GetTextLineHeight();
        var rowHeight = (ImGui.GetTextLineHeight() * 2) + titleHeight + (style.ItemSpacing.Y * 2);
        var selected = SelectedKey;
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            var (main, dimmed) = headings[g];
            ImGui.TextUnformatted(main);
            if (dimmed.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(dimmed);
            }

            ImGui.Separator();
            for (var i = 0; i < group.Entries.Count; i++)
            {
                // FFXIV Venues alone lists hundreds of venues, so rows out of view are only spaced, not drawn
                if (!ImGui.IsRectVisible(new Vector2(1, rowHeight)))
                {
                    ImGui.Dummy(new Vector2(1, rowHeight));
                    continue;
                }

                DrawRow(group.Entries[i], selected, rowHeight, now, locale);
            }

            ImGui.Spacing();
        }
    }

    /// <summary>The icon, then the status line, the title cut to fit and the world.</summary>
    /// <remarks>The status line is worked out on the row's first draw after the list is, which happens whenever it could change (<see cref="ListChanges"/>).</remarks>
    private void DrawRow(BrowserEntry<BrowserRow> entry, (ListingSource, string)? selected, float rowHeight, DateTimeOffset now, CultureInfo locale)
    {
        var row = entry.Item;
        var start = ImGui.GetCursorScreenPos();
        using var id = Scoped.Id($"{(int)row.Listing.Source}:{row.Listing.Id}:{entry.When.Start?.UtcTicks ?? 0}");
        var isSelected = selected is { } key && browserList.TryGetRow(key, out var selectedRow) && ReferenceEquals(selectedRow, row);
        if (ImGui.Selectable("##row", isSelected, ImGuiSelectableFlags.None, new Vector2(0, rowHeight)))
        {
            Select(row);
            showingDetail = true;
        }

        var rowHovered = ImGui.IsItemHovered();

        // The highlighted area, which reaches half the item spacing past the row on each side
        var highlight = (Min: ImGui.GetItemRectMin(), Max: ImGui.GetItemRectMax());
        var after = ImGui.GetCursorScreenPos();

        // A rounded square level with the status line; a pictogram of its leading interest until the icon is fetched, or if there is none
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var iconSize = Math.Min(rowHeight, 32 * ImGuiHelpers.GlobalScale);
        WantForwards(row);
        if (!DrawImage(SlotsOf(row).Icon, start, start + new Vector2(iconSize), 6 * ImGuiHelpers.GlobalScale))
        {
            var icon = PlaceholderArt.Icon(Placeholders.IconInterest(row.Tagging));
            DrawIcon(ImGui.GetWindowDrawList(), icon, start + new Vector2(iconSize / 2), iconSize * 0.55f, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        }

        var textLeft = start.X + iconSize + spacing;
        var width = ImGui.GetContentRegionMax().X + ImGui.GetWindowPos().X - textLeft;

        // Favourite and visited show as icons in the highlight's top right corner, and the status line is cut to leave room
        var marksLeft = DrawRowMarks(row, highlight.Min, highlight.Max);
        var statusWidth = Math.Min(width, marksLeft - spacing - textLeft);
        ImGui.SetCursorScreenPos(new Vector2(textLeft, start.Y));
        if (!statuses.TryGetValue(entry, out var status))
        {
            AllocationWatch.Filled();
            status = (StatusText.Row(entry.When, entry.AlwaysOpen, now, TimeZoneInfo.Local, configuration.TimeFormat, configuration.DateFormat, locale),
                entry.AlwaysOpen || entry.When.IsOpen(now));
            statuses[entry] = status;
        }

        if (status.Open)
            ImGui.TextColored(ImGuiColors.HealerGreen, Fit(status.Text, statusWidth));
        else
            ImGui.TextUnformatted(Fit(status.Text, statusWidth));
        ImGui.SetCursorScreenPos(new Vector2(textLeft, ImGui.GetCursorScreenPos().Y));
        using (titleFont.Push())
            ImGui.TextUnformatted(Fit(ShownText.Title(entry.Title), width));
        // The text is over the row's selectable, which holds the hover, so the title's own rectangle is checked
        if (row.TitleLine is { } line && rowHovered && ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax()))
            DrawTitleLine(line);
        ImGui.SetCursorScreenPos(new Vector2(textLeft, ImGui.GetCursorScreenPos().Y));
        ImGui.TextDisabled(Fit(row.World ?? "", width));

        ImGui.SetCursorScreenPos(after);
    }

    /// <summary>
    /// The favourite star and visited tick, inset from the top and right of the row's highlight by the
    /// same gap; returns their left edge, or the highlight's right edge for none.
    /// </summary>
    private float DrawRowMarks(BrowserRow row, Vector2 min, Vector2 max)
    {
        var favourite = EntryMarks.Has(row.Marks, row.Place, EntryMark.Favourite);
        var visited = EntryMarks.Has(row.Marks, row.Place, EntryMark.Visited);
        if (!favourite && !visited)
            return max.X;

        var size = ImGui.GetFontSize();
        var gap = ImGui.GetStyle().ItemSpacing.Y;
        var drawList = ImGui.GetWindowDrawList();
        var right = max.X - gap;
        if (visited)
        {
            DrawIcon(drawList, FontAwesomeIcon.Check, new Vector2(right - (size / 2), min.Y + gap + (size / 2)), size, ImGui.GetColorU32(ImGuiColors.HealerGreen));
            right -= size + gap;
        }

        if (favourite)
        {
            DrawIcon(drawList, FontAwesomeIcon.Star, new Vector2(right - (size / 2), min.Y + gap + (size / 2)), size, ImGui.GetColorU32(ImGuiColors.DalamudYellow));
            right -= size + gap;
        }

        return right + gap;
    }

    /// <summary>
    /// The entry's icon and splash image slots, and the game art standing in for its splash image, worked out on
    /// its first draw after the list is.
    /// </summary>
    private (ImageSlot Icon, ImageSlot Splash, string? Backdrop) SlotsOf(BrowserRow row)
    {
        if (!imageSlots.TryGetValue(row, out var slots))
        {
            AllocationWatch.Filled();
            var listings = row.Members.Select(m => m.Listing).ToList();
            var links = row.Details.Links.Select(l => l.Uri).ToList();
            var locations = row.Members.SelectMany(m => new[] { m.CalendarEvent?.Location, m.Event?.Location });
            slots = (images.Slot(ImageKind.Icon, ImageSources.For(ImageKind.Icon, listings, links)),
                images.Slot(ImageKind.Splash, ImageSources.For(ImageKind.Splash, listings, links)),
                backdrops.For(row.Details.Addresses, locations));
            imageSlots[row] = slots;
        }

        return slots;
    }

    /// <summary>
    /// Asks for the entry's xiv.fyi codes to be looked up, as it is in view, with the setting on; the store
    /// paces them (<see cref="Forwarders.Want"/>).
    /// </summary>
    private void WantForwards(BrowserRow row)
    {
        if (!configuration.ResolveForwarders)
            return;
        if (!forwarderCodes.TryGetValue(row, out var codes))
        {
            AllocationWatch.Filled();
            codes = [.. row.Members.SelectMany(m => m.CalendarEvent?.ForwarderCodes ?? []).Distinct()];
            forwarderCodes[row] = codes;
        }

        if (codes.Count == 0)
            return;
        var now = DateTimeOffset.UtcNow;
        foreach (var code in codes)
        {
            if (!cache.Forwards.Want(code, now))
                continue;
            // Starting a lookup allocates its task
            AllocationWatch.Filled();
            _ = forwarderLookups.Start(code, now);
        }
    }

    /// <summary>
    /// A plain rounded box, with the slot's image over it once kept, cropped to the box's shape about its
    /// middle. Asks for the image, as it is in view.
    /// </summary>
    /// <returns>Whether the image was drawn; false while it is fetched or loaded, or if there is none.</returns>
    private bool DrawImage(ImageSlot slot, Vector2 min, Vector2 max, float rounding)
    {
        // Starting a fetch allocates its queue entry
        if (images.Want(slot))
            AllocationWatch.Filled();
        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(ImGuiCol.FrameBg), rounding);
        if (slot.Path is not { } path)
            return false;

        if (!imageTextures.TryGetValue(path, out var kept))
        {
            AllocationWatch.Filled();
            kept = new KeptTexture(textures.GetFromFileAbsolute(path));
            imageTextures[path] = kept;
        }

        return DrawCover(kept, min, max, Vector2.Zero, Vector2.One, Vector4.One, rounding);
    }

    /// <summary>
    /// A loading screen, dimmed so it reads as a backdrop rather than the entry's own image, over the box
    /// <see cref="DrawImage"/> left. Nothing for no path.
    /// </summary>
    private void DrawBackdrop(string? path, Vector2 min, Vector2 max, float rounding)
    {
        if (path is null)
            return;
        if (!backdropTextures.TryGetValue(path, out var kept))
        {
            AllocationWatch.Filled();
            kept = new KeptTexture(textures.GetFromGame(path));
            backdropTextures[path] = kept;
        }

        DrawCover(kept, min, max, BackdropMin, BackdropMax, new Vector4(0.7f, 0.7f, 0.7f, 1), rounding);
    }

    /// <summary>
    /// The texture's region from <paramref name="regionMin"/> to <paramref name="regionMax"/> (in texture
    /// coordinates) covering the box: the region's middle part with the box's shape fills it.
    /// </summary>
    /// <returns>Whether it was drawn; false while Dalamud loads it, or if loading failed.</returns>
    private static bool DrawCover(KeptTexture kept, Vector2 min, Vector2 max, Vector2 regionMin, Vector2 regionMax, Vector4 tint, float rounding)
    {
        if (!kept.Texture.TryGetWrap(out var wrap, out var failed) || wrap.Width <= 0 || wrap.Height <= 0)
        {
            // Dalamud loads the file over the next frames, which may allocate; a failed load stays failed
            if (failed is null)
                AllocationWatch.Filled();
            return false;
        }

        // Dalamud makes a new wrapper the first frame a texture is ready, and again once it reloads after a while out of view
        if (!ReferenceEquals(wrap, kept.Wrap))
        {
            AllocationWatch.Filled();
            kept.Wrap = wrap;
        }

        var box = max - min;
        var region = regionMax - regionMin;
        var image = wrap.Size * region;
        var scale = Math.Max(box.X / image.X, box.Y / image.Y);
        var shown = box / scale / image * region;
        var uvMin = regionMin + ((region - shown) / 2);
        ImGui.GetWindowDrawList().AddImageRounded(wrap.Handle, min, max, uvMin, uvMin + shown, ImGui.GetColorU32(tint), rounding);
        return true;
    }

    /// <summary>
    /// An icon centred on <paramref name="centre"/> by its drawn shape rather than its advance, which
    /// for FontAwesome glyphs is wider than the shape and leaves it off centre.
    /// </summary>
    /// <param name="size">The size of the box it fits in; the icon's larger side is drawn this long.</param>
    private void DrawIcon(ImDrawListPtr drawList, FontAwesomeIcon icon, Vector2 centre, float size, uint colour)
    {
        // Held rather than UiBuilder.IconFont, which locks the font anew, allocating, on every use
        if (iconFont.Font is not { } font)
            return;
        if (!IconShapes.TryGetValue((icon, font.FontSize), out var bounds))
        {
            // Found once per icon and font size, as the icon font holds over a thousand glyphs
            AllocationWatch.Filled();
            bounds = null;
            var glyphs = font.Glyphs;
            for (var i = 0; i < glyphs.Size; i++)
            {
                var glyph = glyphs[i];
                if (glyph.Codepoint == (uint)icon)
                {
                    bounds = (new Vector2(glyph.X0, glyph.Y0), new Vector2(glyph.X1, glyph.Y1), icon.ToIconString());
                    break;
                }
            }

            IconShapes[(icon, font.FontSize)] = bounds;
        }

        if (bounds is not var (min, max, text))
            return;
        var shape = max - min;
        var scale = size / Math.Max(shape.X, shape.Y);
        drawList.AddText(font, font.FontSize * scale, centre - ((min + max) * (scale / 2)), colour, text);
    }

    /// <summary>
    /// A button with an icon before its label, both drawn over it, as Dalamud's
    /// <c>ImGuiComponents.IconButtonWithText</c> allocates on every call. Dimmed with the button when disabled.
    /// </summary>
    /// <param name="id">The button's ID, hidden ("##travel").</param>
    private bool IconButton(string id, FontAwesomeIcon icon, string label)
    {
        var style = ImGui.GetStyle();
        var iconSize = ImGui.GetFontSize();
        var labelX = style.FramePadding.X + iconSize + style.ItemInnerSpacing.X;
        var clicked = ImGui.Button(id, new Vector2(labelX + ImGui.CalcTextSize(label).X + style.FramePadding.X, ImGui.GetFrameHeight()));
        var min = ImGui.GetItemRectMin();
        var drawList = ImGui.GetWindowDrawList();
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        DrawIcon(drawList, icon, new Vector2(min.X + style.FramePadding.X + (iconSize / 2), (min.Y + ImGui.GetItemRectMax().Y) / 2), iconSize * 0.85f, colour);
        drawList.AddText(new Vector2(min.X + labelX, min.Y + style.FramePadding.Y), colour, label);
        return clicked;
    }

    /// <summary>A square button the height of a line of text with only an icon, drawn over it like <see cref="IconButton"/>.</summary>
    /// <param name="id">The button's ID, hidden ("##copy").</param>
    private bool SmallIconButton(string id, FontAwesomeIcon icon)
    {
        var size = ImGui.GetFrameHeight();
        var clicked = ImGui.Button(id, new Vector2(size));
        var min = ImGui.GetItemRectMin();
        DrawIcon(ImGui.GetWindowDrawList(), icon, min + new Vector2(size / 2), ImGui.GetFontSize() * 0.85f, ImGui.GetColorU32(ImGuiCol.Text));
        return clicked;
    }

    private void DrawDetail(DateTimeOffset now)
    {
        // With nothing listed, or nothing the filters let through, the list's own line says so and the help text would only add noise
        if (browserList.Groups.Count == 0)
            return;

        if (SelectedKey is not { } key || !browserList.TryGetRow(key, out var row))
        {
            ImGui.TextDisabled("Select a listing on the left to see its details.");
            return;
        }

        if (!ReferenceEquals(detail?.Row, row))
        {
            AllocationWatch.Filled();
            detail = browserList.DetailOf(row, now, CultureInfo.CurrentCulture, partyFinder.CurrentDataCentre);
            detailSpots = [.. detail.Addresses.Select(a => a.Address is { } address ? housingMap.SpotOf(address) : null)];
        }

        var view = detail!;
        var width = ImGui.GetContentRegionAvail().X;

        // Its district's or zone's art until the splash image is fetched, or if there is none; a plain band without either
        var top = ImGui.GetCursorScreenPos();
        var splashHeight = Math.Min(width * 0.3f, 140 * ImGuiHelpers.GlobalScale);
        var splashMax = top + new Vector2(width, splashHeight);
        var slots = SlotsOf(row);
        if (!DrawImage(slots.Splash, top, splashMax, 4 * ImGuiHelpers.GlobalScale))
            DrawBackdrop(slots.Backdrop, top, splashMax, 4 * ImGuiHelpers.GlobalScale);
        ImGui.Dummy(new Vector2(width, splashHeight));

        // The mark buttons sit at the right of the title, which wraps short of them
        var titleTop = ImGui.GetCursorPos();
        var buttonsWidth = DrawMarkButtons(view);
        ImGui.SetCursorPos(titleTop);
        using (titleFont.Push())
        {
            ImGui.PushTextWrapPos(ImGui.GetContentRegionMax().X - buttonsWidth - ImGui.GetStyle().ItemSpacing.X);
            ImGui.TextUnformatted(ShownText.Title(row.Title));
            ImGui.PopTextWrapPos();
        }

        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), titleTop.Y + ImGui.GetFrameHeightWithSpacing()));
        if (view.Status is { } status)
        {
            if (view.Open)
                ImGui.TextColored(ImGuiColors.HealerGreen, status);
            else
                ImGui.TextUnformatted(status);
        }

        if (row.World is { } world)
            ImGui.TextDisabled(world);

        ImGui.Spacing();
        DrawActions(view);

        DrawLocation(view);
        DrawAbout(view, width);
        DrawRatingAndTags(view);
        DrawFooter(view);
    }

    /// <summary>
    /// Add to calendar, then Favourite, Visited and Hide as square icon buttons at the top right, each mark lit
    /// while the entry shows it; returns their width. Hide takes the entry out of the list at once.
    /// </summary>
    private float DrawMarkButtons(DetailView view)
    {
        var row = view.Row;
        var size = new Vector2(ImGui.GetFrameHeight());
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var width = (size.X * 4) + (spacing * 3);
        ImGui.SetCursorPosX(ImGui.GetContentRegionMax().X - width);
        DrawCalendarButton(view, size);
        ImGui.SameLine();
        var changed = MarkButton(row, EntryMark.Favourite, FontAwesomeIcon.Star, ImGuiColors.DalamudYellow, size, "Remove from favourites");
        ImGui.SameLine();
        changed |= MarkButton(row, EntryMark.Visited, FontAwesomeIcon.Check, ImGuiColors.HealerGreen, size, "Mark not visited");
        ImGui.SameLine();
        if (MarkButton(row, EntryMark.Hidden, FontAwesomeIcon.EyeSlash, ImGuiColors.DalamudGrey, size, "Un-hide"))
        {
            changed = true;
            // As Hidden venues lists it, by the venue's name rather than its event's
            Notify($"Hid {row.Marks.Title}. Un-hide it in Settings under Hidden venues.", NotificationType.Info, $"Hid {row.Marks.Title}");
        }

        if (changed)
        {
            // Other entries at the same place show the change too, and a hidden one leaves the list
            browserList.Invalidate();
            saveCache();
        }

        return width;
    }

    /// <summary>
    /// Marks visited each entry open now at the player's address (<see cref="AutoVisits.Check"/>) in the
    /// list last built, rebuilding it first only if it is out of date (<see cref="BrowserList.Stale"/>). Call inside
    /// an ImGui frame, as rebuilding fits titles to the current font.
    /// </summary>
    /// <returns>Whether it checked; false while there are listings to warm first.</returns>
    internal bool CheckVisits(AutoVisits visits, DateTimeOffset now)
    {
        if (!Warm(now))
            return false;
        Refresh(now);
        return browserList.CheckVisits(visits, now);
    }

    /// <summary>
    /// Adds the entry's next opening with a start to the calendar in the format chosen in Settings; right-click
    /// for the others. Disabled, saying why, when no listed opening says when it starts.
    /// </summary>
    private void DrawCalendarButton(DetailView view, Vector2 size)
    {
        const string menuId = "##calendarMenu";
        var calendarEvent = view.Calendar;
        bool clicked;
        using (Scoped.Disabled(calendarEvent is null))
            clicked = ImGui.Button("##calendar", size);
        var centre = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        DrawIcon(ImGui.GetWindowDrawList(), FontAwesomeIcon.Calendar, centre, size.Y * 0.55f, ImGui.GetColorU32(calendarEvent is null ? ImGuiCol.TextDisabled : ImGuiCol.Text));
        if (calendarEvent is null)
        {
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(view.Row.Schedule.AlwaysOpen ? "Open around the clock, so there's no opening to add to a calendar" : "No listed opening says when it starts, so there's nothing to add to a calendar");
            return;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Add the opening at {view.CalendarWhen} to {CalendarOpener.Label(configuration.CalendarFormat)}\nRight-click for other calendars");
        if (clicked)
            calendar.Add(calendarEvent, configuration.CalendarFormat);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup(menuId);

        using var popup = ImRaii.Popup(menuId);
        if (!popup)
            return;
        ImGui.TextDisabled("Add to");
        foreach (var (format, label) in CalendarOpener.Formats)
        {
            if (ImGui.Selectable(label))
                calendar.Add(calendarEvent, format);
        }
    }

    /// <summary>One mark's button: its icon in <paramref name="on"/> while the entry shows the mark; returns whether it was clicked.</summary>
    /// <param name="clearTip">The tooltip while marked; while unmarked it says what the mark goes on (<see cref="SetTip"/>).</param>
    private bool MarkButton(BrowserRow row, EntryMark mark, FontAwesomeIcon icon, Vector4 on, Vector2 size, string clearTip)
    {
        var marked = EntryMarks.Has(row.Marks, row.Place, mark);
        bool clicked;
        using (Scoped.Id((int)mark))
            clicked = ImGui.Button("##mark", size);
        // Drawn over the button, centred by shape and a little over half its height
        var centre = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        DrawIcon(ImGui.GetWindowDrawList(), icon, centre, size.Y * 0.55f, marked ? ImGui.GetColorU32(on) : ImGui.GetColorU32(ImGuiCol.Text));
        if (ImGui.IsItemHovered())
        {
            if (marked)
                ImGui.SetTooltip(clearTip);
            else
                SetTip(row, mark);
        }
        if (!clicked)
            return false;

        var place = row.Place;
        EntryMarks.Toggle(cache, row.Marks, ref place, mark);
        row.Place = place;
        return true;
    }

    /// <summary>
    /// The ad's first line whole, as the title's tooltip, since the title may be only the name it
    /// leads with. Through a <see cref="Utf8Slot"/>, as a line of Japanese can pass the 511 bytes the
    /// bindings convert without allocating.
    /// </summary>
    private void DrawTitleLine(string line)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 35f);
        ImGui.TextUnformatted(titleLineText.Of(ShownText.Fold(line)));
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    /// <summary>
    /// What a button will mark, as its tooltip, so it is clear which later listings will carry it:
    /// everything at an address names the address, an event or ads the entry's title. Formatted straight into the tooltip, as building a
    /// string would allocate on every frame the button is hovered.
    /// </summary>
    private static void SetTip(BrowserRow row, EntryMark mark)
    {
        var (verb, after) = mark switch
        {
            EntryMark.Favourite => ("Favourite", ""),
            EntryMark.Visited => ("Mark", " visited"),
            _ => ("Hide", ""),
        };
        if (EntryMarks.Target(row.Marks, mark) == MarkTarget.Place)
            ImGui.SetTooltip($"{verb} {row.Marks.ShownAddress}{after}: every listing there, from any source, now or later");
        else
            ImGui.SetTooltip($"{verb} {ShownText.Title(row.Title)}{after}");
    }

    /// <summary>Travel to the first address, and open the first link that isn't a Discord invite.</summary>
    private void DrawActions(DetailView view)
    {
        var row = view.Row;
        var address = row.Details.Addresses.Count > 0 ? row.Details.Addresses[0] : null;
        if (address is not null)
        {
            var request = view.Travel;
            var whyNot = !lifestream.Available ? "Install and enable Lifestream to travel from Jaunt."
                : request is null ? "This address is missing a world, district, plot or apartment, so Lifestream can't travel there."
                : view.OutOfReach ? "Your character can't travel to this region."
                : null;

            using (Scoped.Disabled(whyNot is not null))
            {
                if (IconButton("##travel", FontAwesomeIcon.Compass, "Travel") && request is not null && lifestream.Travel(request) is { } error)
                    Notify(error, NotificationType.Warning, "Couldn't travel");
            }

            if (whyNot is not null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(whyNot);
        }

        if (view.Page is var page and >= 0)
        {
            if (address is not null)
                ImGui.SameLine();
            var link = row.Details.Links[page];
            if (IconButton("##openPage", FontAwesomeIcon.ExternalLinkAlt, "Open page"))
                Util.OpenLink(LinkAddress(link.Uri));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(ShownLinkAddress(link.Uri));
        }

        // Copy link: the entry's own website, else an event or venue page, its address in the tooltip
        if (view.Copy.Uri is { } uri)
        {
            if (address is not null || view.Page >= 0)
                ImGui.SameLine();
            if (IconButton("##copyLink", FontAwesomeIcon.Clone, "Copy link"))
            {
                ImGui.SetClipboardText(LinkAddress(uri));
                Notify($"Copied {ShownLinkAddress(uri)}", NotificationType.Success, "Copied the link");
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Copy {ShownLinkAddress(uri)}");
        }
    }

    /// <summary>
    /// Each address and place outside housing with Copy and Map, and a location the parser couldn't read as
    /// an address or a place as text. Never links: Location is only for where in the game the listing is.
    /// </summary>
    private void DrawLocation(DetailView view)
    {
        var row = view.Row;
        var freeText = view.LocationPlaced ? null : BrowserList.FreeLocation(row);
        if (view.Addresses.Length == 0 && freeText is null)
            return;

        Section("Location");
        for (var i = 0; i < view.Addresses.Length; i++)
        {
            using var id = Scoped.Id($"a{i}");
            var line = view.Addresses[i];
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(line.Shown);
            if (line.ListedWorld)
            {
                ImGui.SameLine();
                ImGui.TextDisabled("(world the ad is listed on)");
            }

            ImGui.SameLine();
            if (SmallIconButton("##copy", FontAwesomeIcon.Clone))
            {
                ImGui.SetClipboardText(line.Copied);
                Notify($"Copied {line.Copied}", NotificationType.Success, "Copied the address");
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Copy {line.Copied}");

            // A housing address needs one plot or apartment building to flag; a place always has its zone's map
            var spot = detailSpots[i];
            if (spot is not null || line.Place is not null)
            {
                ImGui.SameLine();
                if (SmallIconButton("##map", FontAwesomeIcon.MapMarkerAlt) && !ShowOnMap(line, spot))
                    Notify("The game couldn't open the map there.", NotificationType.Warning, "Couldn't open the map");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(line.Place is { Point: null } ? "Show the zone's map" : "Show on the map");
            }
        }

        if (freeText is not null)
            ImGui.TextWrapped(freeLocationText.Of(ShownText.Fold(freeText)));
    }

    private bool ShowOnMap(AddressLine line, MapSpot? at) =>
        at is { } spot ? housingMap.Show(spot) : line.Place is { } place && housingMap.Show(place.Zone, place.Point);

    /// <summary>
    /// An ad's text or a description, cut to <see cref="AboutLines"/> lines with "Read more" when longer.
    /// Once a description cut short is shown in full, a link to the page follows, when there is one.
    /// </summary>
    private void DrawAbout(DetailView view, float width)
    {
        var row = view.Row;
        if (row.About is not { Length: > 0 } about)
            return;

        Section("About");
        var cut = aboutExpanded ? about : CutToLines(about, width);
        var whole = ReferenceEquals(cut, about);
        ImGui.TextWrapped(whole ? aboutText.Of(about) : aboutCutText.Of(cut));
        if (whole && row.AboutCut && view.Page is var page and >= 0)
            DrawLinkText("Read the rest on the website", row.Details.Links[page].Uri);
        if (!whole || aboutExpanded)
        {
            if (ImGui.SmallButton(aboutExpanded ? "Show less" : "Read more"))
                aboutExpanded = !aboutExpanded;
        }
    }

    /// <summary>The age or rating with SFW or NSFW, then the entry's interests as chips, when it has any.</summary>
    private static void DrawRatingAndTags(DetailView view)
    {
        Section("Age / rating");
        ImGui.TextUnformatted(view.Rating);
        if (view.Tags.Length == 0)
            return;

        Section("Tags");
        for (var i = 0; i < view.Tags.Length; i++)
            TagChip(view.Tags[i], i == 0);
    }

    /// <summary>A rounded, outlined label like an unlit filter chip, but not clickable; wraps to a new line when it doesn't fit.</summary>
    private static void TagChip(string label, bool first)
    {
        var padding = ImGui.GetStyle().FramePadding;
        var size = ImGui.CalcTextSize(label) + (padding * 2);
        if (!first)
            FlowNext(size.X);
        var min = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRect(min, min + size, ImGui.GetColorU32(ImGuiCol.Border), size.Y / 2, ImDrawFlags.None, Math.Max(1, ImGuiHelpers.GlobalScale));
        drawList.AddText(min + padding, ImGui.GetColorU32(ImGuiCol.Text), label);
    }

    /// <summary>
    /// The Discord invite, then where the listing came from, with the credits its source needs.
    /// "Listed by" (the ad's poster) goes first once d12eb2c4 keeps it.
    /// </summary>
    private void DrawFooter(DetailView view)
    {
        var row = view.Row;
        ImGui.Spacing();
        ImGui.Separator();
        if (view.Discord is var discord and >= 0)
        {
            DrawLinkText("Discord", row.Details.Links[discord].Uri);
            ImGui.SameLine();
            ImGui.TextDisabled("·");
            ImGui.SameLine();
        }

        // Every source on one line, each linking to its site, with the calendar's licence after. The in-game
        // Party Finder has none, so it opens the ad there instead, while the game can
        var sources = view.Sources;
        ImGui.TextDisabled("Sources:");
        for (var i = 0; i < sources.Length; i++)
        {
            ImGui.SameLine(0, 0);
            ImGui.TextDisabled(i == 0 ? " " : ", ");
            ImGui.SameLine(0, 0);
            if (sources[i] == ListingSource.InGamePartyFinder && view.PartyFinderAd is { } ad)
            {
                if (LinkText(SourceName(sources[i])))
                    ImGui.SetTooltip("Open this ad in the game's Party Finder");
                if (ImGui.IsItemClicked() && !partyFinder.Open(ad))
                    Notify("The game couldn't open the Party Finder just now. Try again in a moment.", NotificationType.Warning, "Couldn't open the ad");
            }
            else if (SiteUrl(sources[i]) is { } site)
                DrawLinkText(SourceName(sources[i]), site);
            else
                ImGui.TextDisabled(SourceName(sources[i]));
        }

        if (Array.IndexOf(sources, ListingSource.RpEventCalendar) >= 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("·");
            ImGui.SameLine();
            DrawLinkText(RpEventCalendar.LicenceName, RpEventCalendar.LicenceUrl);
        }
    }

    private static void Section(string name)
    {
        ImGui.Spacing();
        ImGui.TextDisabled(name);
    }

    /// <summary>
    /// Text that looks like a link (link colour, underlined), shows its address and a hand cursor on
    /// hover, and opens it when clicked.
    /// </summary>
    internal static void DrawLinkText(string text, Uri uri)
    {
        if (LinkText(text))
            ImGui.SetTooltip(ShownLinkAddress(uri));
        if (ImGui.IsItemClicked())
            Util.OpenLink(LinkAddress(uri));
    }

    /// <summary>Text that looks like a link (link colour, underlined), with a hand cursor on hover; returns whether it is hovered.</summary>
    private static bool LinkText(string text)
    {
        ImGui.TextColored(ImGuiColors.TankBlue, text);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddLine(new Vector2(min.X, max.Y), max, ImGui.GetColorU32(ImGuiColors.TankBlue), Math.Max(1, ImGuiHelpers.GlobalScale));
        if (!ImGui.IsItemHovered())
            return false;
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return true;
    }

    /// <summary>A link's address to show or open; the first read of each allocates, so counts as a fill.</summary>
    private static string LinkAddress(Uri uri)
    {
        var address = Core.Text.WebLinks.Address(uri, out var filled);
        if (filled)
            AllocationWatch.Filled();
        return address;
    }

    /// <summary>A link's address cut to fit a tooltip under 511 UTF-8 bytes; the first read of each allocates, so counts as a fill.</summary>
    private static string ShownLinkAddress(Uri uri)
    {
        var shown = Core.Text.WebLinks.ShownAddress(uri, out var filled);
        if (filled)
            AllocationWatch.Filled();
        return shown;
    }

    private (ListingSource, string)? SelectedKey => browserList.SelectedKey;

    private void Select(BrowserRow row)
    {
        if (SelectedKey is { } key && row.Members.Any(m => m.Key == key))
            return;
        configuration.SelectedSource = row.Listing.Source;
        configuration.SelectedId = row.Listing.Id;
        configuration.Save();
        aboutExpanded = false;
    }

    /// <summary>The text cut with "…" to fit <paramref name="width"/> pixels.</summary>
    private string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;

        // The title font is larger, so a cut fits one font only
        var key = (text, (int)width, (int)ImGui.GetFontSize());
        if (fitted.TryGetValue(key, out var shown))
            return shown;

        // The longest prefix that fits with the ellipsis, by binary search over its length
        AllocationWatch.Filled();
        int low = 0, high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid].TrimEnd() + "…").X <= width)
                low = mid;
            else
                high = mid - 1;
        }

        shown = text[..low].TrimEnd() + "…";
        Remember(fitted, key, shown);
        return shown;
    }

    /// <summary>The About text cut with "…" to <see cref="AboutLines"/> wrapped lines, or the text itself when it fits.</summary>
    private string CutToLines(string text, float width)
    {
        var maxHeight = ImGui.GetTextLineHeight() * AboutLines;
        if (ImGui.CalcTextSize(aboutText.Of(text), false, width).Y <= maxHeight + 1)
            return text;

        var key = (text, (int)width);
        if (aboutCuts.TryGetValue(key, out var cut))
            return cut;

        AllocationWatch.Filled();
        int low = 0, high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid].TrimEnd() + "…", false, width).Y <= maxHeight + 1)
                low = mid;
            else
                high = mid - 1;
        }

        cut = text[..low].TrimEnd() + "…";
        Remember(aboutCuts, key, cut);
        return cut;
    }

    private static void Remember<TKey>(Dictionary<TKey, string> memo, TKey key, string value)
        where TKey : notnull
    {
        // Enough for every row at a few widths; past it the memo starts again rather than grow
        if (memo.Count >= 8192)
            memo.Clear();
        memo[key] = value;
    }

    /// <summary>
    /// Works the list out again if it is out of date (<see cref="BrowserList.Stale"/>), then what is drawn
    /// of it: the empty line, image slots, headings and count.
    /// </summary>
    private void Refresh(DateTimeOffset now)
    {
        if (!browserList.Refresh(now))
            return;
        // Another region's listings are another list, so it starts at its top
        scrollListToTop |= browserList.ListedAnotherRegion;
        imageSlots.Clear();
        forwarderCodes.Clear();
        if (browserList.LoggedOut)
            return;

        if (browserList.UnfilteredCount == 0)
        {
            if (emptyLine < 0)
                emptyLine = Random.Shared.Next(EmptyLines.Length);
        }
        else
        {
            emptyLine = -1;
        }

        Shown();
    }

    /// <summary>Lists the entries the search and filters let through (<see cref="BrowserList.ApplyFilters"/>), then what is drawn of them.</summary>
    private void ApplyFilters(DateTimeOffset now)
    {
        browserList.ApplyFilters(now);
        Shown();
    }

    /// <summary>
    /// Each day's heading and the count for the list last worked out, forgetting the status lines and
    /// detail worked out for the one before.
    /// </summary>
    private void Shown()
    {
        AllocationWatch.Filled();
        var locale = CultureInfo.CurrentCulture;
        headings.Clear();
        foreach (var group in browserList.Groups)
            headings.Add(DayGroups.Heading(group, configuration.DateFormat, locale));
        statuses.Clear();
        detail = null;
        var count = browserList.ListingCount;
        countText = count == 1 ? "1 listing" : $"{count.ToString(locale)} listings";
    }

    /// <summary>
    /// Whether the list can be worked out without a frame long enough to stall the game
    /// (<see cref="BrowserList.WarmStep"/>), warming it a few milliseconds a frame.
    /// </summary>
    /// <remarks>
    /// Call every frame until true, inside an ImGui frame: from the window, and from the visit check even
    /// while the window is closed, so the list is warm by the time it opens.
    /// </remarks>
    internal bool Warm(DateTimeOffset now) => browserList.Warmed || FirstBuildReady(now);

    private bool FirstBuildReady(DateTimeOffset now)
    {
        // Called from the window and the visit check, but warming only once a frame
        var frame = ImGui.GetFrameCount();
        if (frame == warmFrame)
            return false;
        warmFrame = frame;
        return browserList.WarmStep(now, WarmMillisecondsPerFrame);
    }


    /// <param name="minimized">
    /// The one line shown once the toast shrinks; without it Dalamud cuts <paramref name="text"/> to fit,
    /// so keep it short with the gist first.
    /// </param>
    private void Notify(string text, NotificationType type, string minimized) =>
        notifications.AddNotification(new Notification { Title = "Jaunt", Content = text, MinimizedText = minimized, Type = type });

    private static Uri? SiteUrl(ListingSource source) => source switch
    {
        ListingSource.FfxivVenues => FfxivVenues.SiteUrl,
        ListingSource.Xivpf => Xivpf.SiteUrl,
        ListingSource.Partake => Partake.SiteUrl,
        ListingSource.RpEventCalendar => RpEventCalendar.SiteUrl,
        _ => null,
    };

    private static string SourceName(ListingSource source) => source switch
    {
        ListingSource.FfxivVenues => "FFXIV Venues",
        ListingSource.Xivpf => "xivpf",
        ListingSource.Partake => "Partake",
        ListingSource.RpEventCalendar => "FFXIV RP Event Calendar",
        ListingSource.Shout => "Shout chat",
        _ => "Party Finder",
    };
}
