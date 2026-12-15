namespace Jaunt.Core.Text;

/// <summary>
/// Reads housing addresses from Party Finder ad text. The rules, and the shapes of address they cover,
/// are in <c>docs/design.md</c> under "Addresses in ad text".
/// </summary>
/// <remarks>
/// Finds each ward and plot first, since numbers are the part ads write most consistently, then reads
/// the district and world from the words just before it, or failing that just after it. Each step
/// looks at a bounded number of tokens, or back to the previous address at most; only the full-name
/// fallback reads the whole ad, once per address that names no world. Ads are short, so that bound is enough.
/// </remarks>
public sealed class AddressParser(Gazetteer gazetteer)
{
    private const int MaxWard = 30;
    private const int MaxPlot = 60;
    private const int MaxApartment = 90;

    /// <summary>No hour is higher, so a larger number before a time zone isn't a time.</summary>
    private const int MaxHour = 24;

    /// <summary>Words skipped between an address and its district or world, and between those two.</summary>
    private const int DistrictReach = 6;
    private const int WorldReach = 3;
    private const int ForwardReach = 2;

    /// <summary>Tokens read after a plot for its room, apartment or subdivision.</summary>
    private const int TailReach = 8;
    private const int MaxBracketTokens = 10;
    private const int MaxRoomCodeLength = 4;

    private static readonly HashSet<string> TimeWords =
    [
        "am", "pm", "a", "p", "st", "et", "lt", "pt", "ct", "mt", "est", "edt", "pst", "pdt", "cst", "cdt", "mst",
        "mdt", "gmt", "bst", "cet", "cest", "aest", "aedt", "時",
    ];

    /// <summary>Words that make the number before them a date, a length, a price or a head count.</summary>
    private static readonly HashSet<string> Counters = ["mil", "m", "k", "min", "mins", "時", "月", "日", "分", "名", "人", "階", "万", "億", "件", "つ", "個", "台", "周", "回"];

    private static readonly HashSet<string> Ordinals = ["st", "nd", "rd", "th"];

    private static readonly System.Buffers.SearchValues<char> OpeningBrackets = System.Buffers.SearchValues.Create("([【「『《〔{");
    private static readonly System.Buffers.SearchValues<char> ClosingBrackets = System.Buffers.SearchValues.Create(")]】」』》〕}");

    /// <summary>The worlds and districts it knows.</summary>
    internal Gazetteer Gazetteer => gazetteer;

    /// <summary>Reads every address in one ad.</summary>
    /// <param name="adText">The ad's text as the game sends it, glyphs included.</param>
    /// <param name="listedOn">The world the ad is listed on: the fallback when the text names none.</param>
    public IReadOnlyList<HousingAddress> Parse(string adText, string? listedOn) => Parse(PartyFinderText.Normalise(adText), listedOn);

    /// <summary>Reads every address in one ad, from its text already normalised.</summary>
    /// <param name="normalised">The ad's text after <see cref="PartyFinderText.Normalise(string)"/>.</param>
    /// <param name="listedOn">The world the ad is listed on: the fallback when the text names none.</param>
    public IReadOnlyList<HousingAddress> Parse(NormalisedText normalised, string? listedOn)
    {
        var text = normalised.Text;
        var tokens = AddressTokenizer.Tokenize(text, gazetteer.CjkWords, gazetteer.MaxCjkWordLength);
        return new Run(gazetteer, tokens, listedOn).Parse();
    }

    /// <summary>Whether the text has words and each names a world or a data centre, as "Cuchulainn" or "Balmung / Crystal".</summary>
    public bool NamesOnlyWorlds(string text) => gazetteer.NamesOnlyWorlds(text);

    /// <summary>
    /// Where in the normalised text each address <see cref="Parse(NormalisedText, string?)"/> reads is
    /// written, with the world and district words it took from around it, in order; for text that
    /// mustn't be read as anything else, such as an ad's name.
    /// </summary>
    public IReadOnlyList<Range> Ranges(NormalisedText normalised, string? listedOn)
    {
        var tokens = AddressTokenizer.Tokenize(normalised.Text, gazetteer.CjkWords, gazetteer.MaxCjkWordLength);
        var run = new Run(gazetteer, tokens, listedOn);
        run.Parse();
        // Each token is its gap then its text, so a token starts where the ones before it end
        var starts = new int[tokens.Count];
        var at = 0;
        for (var k = 0; k < tokens.Count; k++)
        {
            starts[k] = at + tokens[k].Gap.Length;
            at = starts[k] + tokens[k].Raw.Length;
        }

        return [.. run.Spans.Select(span => new Range(starts[span.First], starts[span.Last] + tokens[span.Last].Raw.Length))];
    }

    private readonly record struct Match(int Length, District? District, GameWorld? World, bool DataCenter, bool FullName, Gazetteer.Keyword Keyword);

    private sealed class Core
    {
        public int Start { get; set; }
        public int End { get; set; }
        public District? District { get; set; }
        public GameWorld? World { get; set; }
        public int Ward { get; set; }
        public int? Plot { get; set; }
        public int? SecondPlot { get; set; }
        public bool WardExplicit { get; set; }
        public bool? Subdivision { get; set; }
        public int? Apartment { get; set; }
        public string? Room { get; set; }
    }

    private sealed class Run(Gazetteer g, List<Token> t, string? listedOn)
    {
        private readonly GameWorld? listing = g.FindWorld(listedOn);
        private readonly List<HousingAddress> found = [];

        /// <summary>The first and last token of each address found, its world and district words included.</summary>
        public List<(int First, int Last)> Spans { get; } = [];

        public List<HousingAddress> Parse()
        {
            var lower = 0;
            for (var i = 0; Within(i);)
            {
                if (TryCore(i, lower) is { } core)
                {
                    var address = Resolve(core, lower);
                    lower = i = core.End;
                    // "アパ拡張26号室/アパ80号室": another apartment in the same ward, each its own address
                    while (address is not null && NextApartment(core, address.District) is { } next)
                    {
                        address = Resolve(next, lower);
                        lower = i = next.End;
                        core = next;
                    }
                }
                else
                {
                    i++;
                }
            }

            return found;
        }

        // ---- Finding the ward and plot ----

        private Core? TryCore(int i, int lower)
        {
            var m = MatchAt(i);
            if (m.District is { } d && DistrictLed(i, m.Length, d) is { } byDistrict)
            {
                JoinedWorld(byDistrict, lower);
                return byDistrict;
            }
            if (m.World is { } w && WorldLed(i, m.Length, w) is { } byWorld)
                return byWorld;
            // Stryker disable once NullCoalescing : a ward needs w, ward or a number at i and a plot needs p or plot there, so at most one is found
            return WardFirst(i, lower) ?? PlotFirst(i);
        }

        /// <summary>"Mist 8-32", "Mist 29/45", "Goblet | 17 | 43", "ゴブ第23区32番地", "エンピ2区52号室", "Gob28 P5", "ミスト20-アパ51", "ミスト拡張4区".</summary>
        private Core? DistrictLed(int i, int length, District district)
        {
            var core = new Core { Start = i, District = district };
            var k = i + length;
            if (MatchAt(k) is { Keyword: Gazetteer.Keyword.Subdivision or Gazetteer.Keyword.MainDivision } side)
            {
                core.Subdivision = side.Keyword == Gazetteer.Keyword.Subdivision;
                k += side.Length;
            }

            if (Is(k, Gazetteer.Keyword.WardPrefix))
            {
                k++;
                core.WardExplicit = true;
            }

            if (Number(k) is not (int ward and >= 1 and <= MaxWard))
                return null;
            core.Ward = ward;
            k++;
            if (Is(k, Gazetteer.Keyword.WardSuffix))
            {
                k++;
                core.WardExplicit = true;
            }

            if (PlotMarker(k) is { } marked)
            {
                core.Plot = marked;
                k += 2;
            }
            else if (Number(k) is int plot and >= 1 and <= MaxPlot && !Is(k + 1, Gazetteer.Keyword.RoomSuffix)
                && (!LooksLikeTime(k + 1) || (plot > MaxHour && StartsTime(k + 1)))
                && (core.WardExplicit || IsDashOrSpace(t[k].Gap) || (IsSlashOrBar(t[k].Gap) && !(ward == 24 && plot == 7))))
            {
                core.Plot = plot;
                k++;
                if (Is(k, Gazetteer.Keyword.PlotSuffix))
                    k++;
            }

            core.End = Tail(k, core);
            // A bare number after a district is a ward only when an apartment follows it.
            return core.Plot is null && !core.WardExplicit && core.Apartment is null ? null : core;
        }

        /// <summary>
        /// "あすエンピ26-47": a two-kana world name that is also a word, joined straight onto the district,
        /// and not the end of a longer word.
        /// </summary>
        private void JoinedWorld(Core core, int lower)
        {
            var s = core.Start - 2;
            if (s < lower || t[s + 1].Gap.Length > 0 || t[s + 2].Gap.Length > 0 || t[s].Text.Length != 1
                || t[s + 1].Text.Length != 1 || RunsOn(s) || g.JoinedWorld(t[s].Text + t[s + 1].Text) is not { } world)
                return;
            core.World = world;
            core.Start = s;
        }

        /// <summary>
        /// Another apartment written straight after one with no plot, in the same ward and district:
        /// "アパ拡張26号室/アパ80号室", "拡張アパ26/ミストアパ80". It has its own subdivision, if any.
        /// </summary>
        /// <param name="district">The previous apartment's district, wherever in the ad it was read.</param>
        private Core? NextApartment(Core previous, District? district)
        {
            var k = previous.End;
            if (previous.Apartment is null || previous.Plot is not null || !Within(k) || t[k].Gap.Trim() is not ("/" or "、"))
                return null;
            var core = new Core { Start = k, District = district, Ward = previous.Ward };
            if (MatchAt(k) is { District: { } named } m)
            {
                if (named != district)
                    return null;
                k += m.Length;
            }

            if (MatchAt(k) is not { Keyword: Gazetteer.Keyword.Apartment })
                return null;
            core.End = Tail(k, core);
            return core.Apartment is null ? null : core;
        }

        /// <summary>"Ifrit/6-51": a world, then a ward and plot with a dash, and no district.</summary>
        private Core? WorldLed(int i, int length, GameWorld world)
        {
            var k = i + length;
            if (Number(k) is not (int ward and >= 1 and <= MaxWard) || Number(k + 1) is not (int plot and >= 1 and <= MaxPlot)
                || !IsDash(t[k + 1].Gap) || Is(k + 2, Gazetteer.Keyword.RoomSuffix) || LooksLikeTime(k + 2))
                return null;
            var core = new Core { Start = i, World = world, Ward = ward, Plot = plot };
            core.End = Tail(k + 2, core);
            return core;
        }

        /// <summary>"W20 P28", "Ward 27 Plot 44", "W2/30", "P29/30", "W 22 Apt 28", "Ward 2", "S W4 A15", "TMSub-W20-APT 18".</summary>
        private Core? WardFirst(int i, int lower)
        {
            if (WardSpec(i) is not ({ } ward, var k))
                return null;
            var core = new Core { Start = i, Ward = ward };
            // "S W4": a lone S just before the ward is the subdivision
            if (Word(i - 1) == "s" && string.IsNullOrWhiteSpace(t[i - 1].Gap) && string.IsNullOrWhiteSpace(t[i].Gap))
            {
                core.Subdivision = true;
                core.Start = i - 1;
            }

            if (PlotMarker(k) is { } plot)
            {
                core.Plot = plot;
                k += 2;
                if (Number(k) is int second and >= 1 and <= MaxPlot && t[k].Gap.Trim() == "/")
                {
                    core.SecondPlot = second;
                    k++;
                }
            }
            else if (Number(k) is int bare and >= 1 and <= MaxPlot && t[k].Gap.Trim() is "/" or "|" && !LooksLikeTime(k + 1))
            {
                core.Plot = bare;
                k++;
            }

            core.End = Tail(k, core);
            if (core.Plot is null)
                ReadBefore(core, lower);
            return core;
        }

        /// <summary>
        /// Reads the subdivision, wing and apartment just before a ward with no plot: "TMSub-W20-APT 18",
        /// "#16 Wing1 1st Ward", "Room #63, W28". What follows the ward counts first.
        /// </summary>
        private void ReadBefore(Core core, int lower)
        {
            var pastWing = false;
            var subdivision = false;
            int? apartment = null;
            var j = core.Start - 1;
            while (j >= lower && !t[j + 1].Gap.AsSpan().ContainsAny('!', '?'))
            {
                var marker = IsMarkerGap(t[j].Gap) ? MatchEndingAt(j - 1, lower).Keyword : Gazetteer.Keyword.None;
                if (marker == Gazetteer.Keyword.Wing && Number(j) is int wing and (1 or 2))
                {
                    pastWing = true;
                    subdivision |= wing == 2;
                    j -= 2;
                    continue;
                }

                if (apartment is null && Number(j) is >= 1 and <= MaxApartment)
                {
                    var marked = marker is Gazetteer.Keyword.Room or Gazetteer.Keyword.Apartment;
                    if (!marked && !(pastWing && t[j].Gap.EndsWith('#')))
                        break;
                    apartment = t[j].Value;
                    j -= marked ? 2 : 1;
                    continue;
                }

                var m = MatchEndingAt(j, lower);
                if (m.Keyword == Gazetteer.Keyword.Subdivision && Word(j - 1) is not ("non" or "dom"))
                    subdivision = true;
                else if (m.Keyword is not (Gazetteer.Keyword.Building or Gazetteer.Keyword.Apartment))
                    break;
                j -= m.Length;
            }

            // Right after the previous address, they may be about that one: "W5 P12 Wing 2, W6 Apt 3"
            if (lower > 0 && j < lower)
                return;
            core.Start = j + 1;
            core.Apartment ??= apartment;
            if (subdivision)
                core.Subdivision ??= true;
        }

        /// <summary>"Plot 40, Ward 5", "P50 W1", "Plot 30, 5th Ward".</summary>
        private Core? PlotFirst(int i)
        {
            if (PlotMarker(i) is not { } plot || WardSpec(i + 2) is not ({ } ward, var k))
                return null;
            var core = new Core { Start = i, Ward = ward, Plot = plot };
            core.End = Tail(k, core);
            return core;
        }

        /// <summary>"W5", "Ward 5", "5th Ward": the ward and the index after it.</summary>
        private (int? Ward, int Next) WardSpec(int j)
        {
            if (Word(j) is "w" or "ward" && Number(j + 1) is int ward and >= 1 and <= MaxWard && IsMarkerGap(t[j + 1].Gap))
                return (ward, j + 2);
            if (Number(j) is int ordinal and >= 1 and <= MaxWard && Word(j + 1) is { } suffix && Ordinals.Contains(suffix)
                && (ordinal is < 11 or > 13 || suffix == "th") // "Wing11st Ward" is wing 1 and 1st, not 11th
                && t[j + 1].Gap.Length == 0 && Word(j + 2) == "ward")
                return (ordinal, j + 3);
            return (null, j);
        }

        /// <summary>"P5", "Plot 5": the plot, two tokens long.</summary>
        private int? PlotMarker(int j) =>
            Word(j) is "p" or "plot" && Number(j + 1) is int plot and >= 1 and <= MaxPlot && IsMarkerGap(t[j + 1].Gap) ? plot : null;

        /// <summary>
        /// Reads what follows a ward or plot: a subdivision, an apartment, a room. A room number after a
        /// ward with no plot is an apartment.
        /// </summary>
        private int Tail(int k, Core core)
        {
            var apartmentBuilding = false;
            for (var steps = 0; Within(k) && steps < TailReach; steps++)
            {
                if (OpensBracket(t[k].Gap))
                {
                    var close = ClosingBracket(k);
                    // Stryker disable once Equality : close is -1 or a token after k, never 0
                    if (close < 0)
                        break;
                    Bracketed(k, close, core);
                    k = close;
                    continue;
                }

                var m = MatchAt(k);
                switch (m.Keyword)
                {
                    case Gazetteer.Keyword.Subdivision:
                        core.Subdivision = true;
                        k += m.Length;
                        continue;
                    case Gazetteer.Keyword.MainDivision:
                        core.Subdivision = false;
                        k += m.Length;
                        continue;
                    case Gazetteer.Keyword.Building:
                    case Gazetteer.Keyword.Apartment when Number(k + m.Length) is null: // "アパ表50"
                        apartmentBuilding = true;
                        k += m.Length;
                        continue;
                    case Gazetteer.Keyword.Apartment when core.Apartment is not null:
                        return k; // another apartment: see NextApartment
                    case Gazetteer.Keyword.Apartment:
                        k = ApartmentNumber(k + m.Length, core);
                        continue;
                    case Gazetteer.Keyword.Room when Number(k + 1) is >= 0 && IsMarkerGap(t[k + 1].Gap):
                        RoomNumber(k + 1, core, apartmentBuilding);
                        k += 2;
                        continue;
                    // "W30 Wing 2 A29", "Ward29|Wing1|Apt19", "W1 Wing1 #16": the room follows as after a building's name
                    case Gazetteer.Keyword.Wing when core.Plot is null && Number(k + 1) is int wing and (1 or 2) && IsMarkerGap(t[k + 1].Gap):
                        SetWing(wing, core);
                        k += 2;
                        if (core.Apartment is not null)
                            return k; // "APT57/Wing 1": a number after these is about something else
                        apartmentBuilding = true;
                        continue;
                }

                if (Number(k) is >= 0 && Is(k + 1, Gazetteer.Keyword.RoomSuffix) && t[k + 1].Gap.Length == 0)
                {
                    if (apartmentBuilding)
                    {
                        k = ApartmentNumber(k, core);
                        continue;
                    }

                    RoomNumber(k, core, false);
                    k += 2;
                    continue;
                }

                // "ミスト9 トップマスト1-36": a bare number after the building, for a ward with no plot
                if (apartmentBuilding && core.Plot is null && core.Apartment is null && StartsBuildingRoom(k))
                {
                    k = ApartmentNumber(k, core);
                    continue;
                }

                // "ラベ17拡アパ14": 拡 for 拡張, but only touching アパ, as 拡散 asks readers to share the ad
                if (core.Plot is null && t[k].Text == "拡" && t[k + 1].Gap.Length == 0 && StartsApartment(k + 1))
                {
                    core.Subdivision = true;
                    k++;
                    continue;
                }

                // "W4 S A15": a lone S between a ward with no plot and its apartment is the subdivision
                if (core.Plot is null && Word(k) == "s" && string.IsNullOrWhiteSpace(t[k].Gap)
                    && string.IsNullOrWhiteSpace(t[k + 1].Gap) && StartsApartment(k + 1))
                {
                    core.Subdivision = true;
                    k++;
                    continue;
                }

                // "W4 A15": an A touching a number, after a ward with no plot, is an apartment
                if (core.Plot is null && LetterApartment(k))
                {
                    k = ApartmentNumber(k + 1, core);
                    continue;
                }

                // Stryker disable once Statement : nothing at k matched, so going round again repeats the same checks until the step limit
                break;
            }

            return k;
        }

        /// <summary>"A15": an A touching its number.</summary>
        private bool LetterApartment(int k) => Word(k) == "a" && Number(k + 1) is >= 0 && t[k + 1].Gap.Length == 0;

        /// <summary>"A15" or "Apt 15".</summary>
        private bool StartsApartment(int k) =>
            LetterApartment(k) || (MatchAt(k) is { Keyword: Gazetteer.Keyword.Apartment } m && Number(k + m.Length) is >= 0);

        /// <summary>
        /// Whether a bare number after an apartment building's name is a room there: "トップマスト59",
        /// "リリーヒルズ2-1" (wing 2, room 1). Not a time, a date, a count or another range.
        /// </summary>
        private bool StartsBuildingRoom(int k)
        {
            if (Number(k) is not (int first and >= 1 and <= MaxApartment)
                || !t[k].Gap.All(c => IsMarker(c) || ClosingBrackets.Contains(c))) // "イングルサイド(拡張街)12"
                return false;
            k++;
            if (Is(k, Gazetteer.Keyword.WingSuffix) || (first <= 2 && StartsRoom(k)))
                return true;
            if (first <= 2 && Number(k) is >= 1 and <= MaxApartment && IsDash(t[k].Gap))
                k++;
            var joined = t[k].Kind == TokenKind.Number && !char.IsWhiteSpace(t[k].Gap[0]);
            var touches = t[k].Kind == TokenKind.Word && t[k].Gap.Length == 0; // "50gil"
            var age = t[k].Gap.StartsWith('+'); // "18+"
            var counted = Counters.Contains(t[k].Text) && string.IsNullOrWhiteSpace(t[k].Gap);
            return !joined && !touches && !age && !counted && !LooksLikeTime(k);
        }

        /// <summary>
        /// "アパ61号室", "Apt 28", "アパ1- 24" and "アパ1号棟24号室" (wing 1, room 24).
        /// </summary>
        private int ApartmentNumber(int k, Core core)
        {
            if (Number(k) is not (int first and >= 0))
                return k;
            k++;
            var wing = Is(k, Gazetteer.Keyword.WingSuffix) || (t[k].Text == "号" && StartsRoom(k + 1)); // "1号 62号室"
            if (wing)
                k++;
            else
                wing = first <= 2 && StartsRoom(k); // "イングル1 18号室"
            if (wing)
            {
                SetWing(first, core);
                if (Number(k) is not (int room and >= 0))
                    return k;
                core.Apartment = room;
                return Is(k + 1, Gazetteer.Keyword.RoomSuffix) ? k + 2 : k + 1;
            }

            core.Apartment = first;
            if (Number(k) is int second and >= 0 && IsDash(t[k].Gap))
            {
                SetWing(first, core);
                core.Apartment = second;
                k++;
            }

            return Is(k, Gazetteer.Keyword.RoomSuffix) ? k + 1 : k;
        }

        /// <summary>Wing 2 is the apartment building in the subdivision.</summary>
        private static void SetWing(int wing, Core core)
        {
            if (wing == 2)
                core.Subdivision = true;
        }

        /// <summary>" 18号室" or "/18号室" after a wing's number.</summary>
        private bool StartsRoom(int k) =>
            Number(k) is >= 1 && Is(k + 1, Gazetteer.Keyword.RoomSuffix) && t[k].Gap.Trim() is "" or "/";

        private void RoomNumber(int k, Core core, bool apartmentBuilding)
        {
            if (apartmentBuilding || core.Plot is null)
                core.Apartment = t[k].Value;
            else
                core.Room = t[k].Raw;
        }

        /// <summary>"(拡張街南東)" marks a subdivision; "【B1】" right after a plot is a room.</summary>
        private void Bracketed(int open, int close, Core core)
        {
            // Nothing but the brackets around the code either: "(18+)" is an age, not room 18
            var touching = Enumerable.Range(open + 1, close - open - 1).All(j => t[j].Gap.Length == 0)
                && OpeningBrackets.Contains(t[open].Gap[^1]) && ClosingBrackets.Contains(t[close].Gap[0]);
            var code = string.Concat(t.Skip(open).Take(close - open).Select(x => x.Raw));
            if (core.Plot is not null && core.Room is null && touching && code.Length <= MaxRoomCodeLength
                && code.Any(char.IsAsciiDigit) && code.All(char.IsAsciiLetterOrDigit))
            {
                core.Room = code;
                return;
            }

            for (var j = open; j < close; j++)
            {
                if (MatchAt(j).Keyword == Gazetteer.Keyword.Subdivision)
                    core.Subdivision = true;
                else if (MatchAt(j).Keyword == Gazetteer.Keyword.MainDivision)
                    core.Subdivision = false;
            }
        }

        private int ClosingBracket(int open)
        {
            for (var j = open + 1; j < t.Count && j <= open + MaxBracketTokens; j++)
            {
                if (t[j].Gap.AsSpan().IndexOfAny(ClosingBrackets) >= 0)
                    return j;
            }

            return -1;
        }

        private static bool OpensBracket(string gap)
        {
            var open = gap.AsSpan().LastIndexOfAny(OpeningBrackets);
            return open >= 0 && !gap.AsSpan(open).ContainsAny(ClosingBrackets);
        }

        // ---- Finding the district and world ----

        /// <returns>The address read, or null when the core is none.</returns>
        private HousingAddress? Resolve(Core core, int lower)
        {
            var district = core.District;
            var world = core.World;
            var (spanFirst, spanLast) = (core.Start, core.End - 1);
            if (world is null)
                ScanBack(core.Start - 1, lower, ref district, ref world, ref spanFirst);
            if (district is null || world is null)
                ScanForward(core.End, ref district, ref world, ref spanLast);
            // The data centre written before it, however the address was found: "Light/Phoenix/Mist/W29/P16"
            // At the previous address's end, MatchEndingAt finds nothing: it reads no further back than lower
            if (MatchEndingAt(spanFirst - 1, lower) is { DataCenter: true } centre)
                spanFirst -= centre.Length;
            if (district is null && core.Plot is null && core.Apartment is null)
                return null; // "Ward 2" alone is not an address
            if (district is null && core.Plot is null && found.Count > 0 && found[^1] is var last
                && (world is null || world.Name == last.World) && (core.Subdivision is null || core.Subdivision == last.Subdivision)
                && (last.Ward, last.Apartment) == (core.Ward, core.Apartment))
                return null; // the apartment before again, without its district: "Mist 18 アパ1-59号室 W18-TheTopmastWing1-Rm59"

            var source = WorldSource.Text;
            var worldName = world?.Name
                ?? found.LastOrDefault(a => a.WorldFrom == WorldSource.Text)?.World
                ?? FullNameAnywhere()?.Name;
            if (worldName is null)
            {
                worldName = listing?.Name ?? listedOn;
                source = WorldSource.Listing;
            }

            var address = new HousingAddress(worldName, source, district, core.Ward, core.Plot, core.Subdivision, core.Apartment, core.Room);
            found.Add(address);
            Spans.Add((spanFirst, spanLast));
            if (core.SecondPlot is { } second)
                found.Add(address with { Plot = second }); // "P29/30": two adjoining plots
            return address;
        }

        /// <summary>
        /// Walks back from an address: the nearest district, then the nearest world before it, or the
        /// nearest world, then the nearest district before it ("Goblet Zalera W7 P5"). A token that could
        /// be either ("Gob": Goblet or Goblin) is the district when none has been found yet. A data
        /// centre where the world would be means the ad names none.
        /// </summary>
        /// <param name="first">Moved back to the first token of a district or world found.</param>
        private void ScanBack(int j, int lower, ref District? district, ref GameWorld? world, ref int first)
        {
            var reach = district is null ? DistrictReach : WorldReach;
            var skipped = 0;
            // Stryker disable once Logical : below lower every match is empty, so the loop only counts skips until reach ends it
            while (j >= lower && (district is null || world is null))
            {
                var m = MatchEndingAt(j, lower);
                if (district is null && m.District is { } d)
                {
                    district = d;
                    j -= m.Length;
                    first = j + 1;
                    reach = WorldReach;
                    skipped = 0;
                    continue;
                }

                if (world is null && m.World is { } w)
                {
                    world = w;
                    j -= m.Length;
                    first = j + 1;
                    reach = WorldReach;
                    skipped = 0;
                    continue;
                }

                if (m.DataCenter)
                {
                    // Not an address's world, but written as part of it: "Primal Famfrit"
                    first = j - m.Length + 1;
                    return;
                }

                j -= Math.Max(m.Length, 1);
                if (++skipped > reach)
                    return;
            }
        }

        /// <summary>Walks forward from an address for a missing district or world: "W8 P45 Mist Sagi".</summary>
        /// <param name="last">Moved on to the last token of a district or world found.</param>
        private void ScanForward(int k, ref District? district, ref GameWorld? world, ref int last)
        {
            var skipped = 0;
            while (Within(k) && skipped <= ForwardReach && (district is null || world is null))
            {
                var m = MatchAt(k);
                if (district is null && m.District is { } d)
                {
                    district = d;
                    k += m.Length;
                    last = k - 1;
                    continue;
                }

                // "まさミスト2-35&エンピ19-60、バハゴブ13-5": a world before a district and ward starts the next address
                if (m.World is not null && StartsDistrictWard(k + m.Length))
                    return;
                if (world is null && m.World is { } w)
                {
                    world = w;
                    k += m.Length;
                    last = k - 1;
                    continue;
                }

                k += Math.Max(m.Length, 1);
                skipped++;
            }
        }

        private bool StartsDistrictWard(int k) => MatchAt(k) is { District: not null } m && Number(k + m.Length) is not null;

        private GameWorld? FullNameAnywhere()
        {
            for (var i = 0; Within(i); i++)
            {
                if (MatchAt(i) is { FullName: true, World: { } w })
                    return w;
            }

            return null;
        }

        // ---- Token matching ----

        /// <summary>The longest name starting at <paramref name="s"/>.</summary>
        private Match MatchAt(int s)
        {
            // Stryker disable once Linq,Equality : no name is longer than MaxNameTokens or empty, so longer or zero lengths find nothing
            for (var length = Math.Min(g.MaxNameTokens, t.Count - s); length > 0; length--)
            {
                if (Lookup(s, length) is { Length: > 0 } m)
                    return m;
            }

            return default;
        }

        /// <summary>The longest name ending at <paramref name="e"/> and starting no earlier than <paramref name="lower"/>.</summary>
        private Match MatchEndingAt(int e, int lower)
        {
            // Stryker disable once Equality : no name is empty, so length 0 finds nothing
            for (var length = Math.Min(g.MaxNameTokens, e - lower + 1); length > 0; length--)
            {
                if (Lookup(e - length + 1, length) is { Length: > 0 } m)
                    return m;
            }

            return default;
        }

        private Match Lookup(int s, int length)
        {
            for (var j = s + 1; j < s + length; j++)
            {
                if (!IsNameGap(t[j].Gap))
                    return default;
            }

            var runsOn = length == 1 && RunsOn(s);
            if (runsOn && IsHiragana(t[s].Text[0]))
                return default;
            var entry = g.Find(Gazetteer.Key(t.Skip(s).Take(length).Select(x => x.Text)));
            var world = entry?.Worlds.FirstOrDefault(w => w.Region == listing?.Region)
                ?? (entry is { RegionOnly: true } && listing is not null ? null : entry?.Worlds.FirstOrDefault());
            if (world is null && length == 1 && t[s].Kind == TokenKind.Word)
                world = g.WorldByPrefix(t[s].Text, listing?.Region);
            if (runsOn && t[s].Text.Length == 2)
                world = null;
            if (entry is null && world is null)
                return default;
            return new Match(length, entry?.District, world, entry?.DataCenter ?? false, entry?.FullName ?? false, entry?.Keyword ?? Gazetteer.Keyword.None);
        }

        /// <summary>
        /// Whether the kana at <paramref name="s"/> touch an unread letter of the same kana before them, so
        /// may only be the end of a longer word: "くらべ" (compare) is not らべ, nor "ロスガル" (Hrothgar) ガル.
        /// A katakana district still counts, as ads run world names we don't know into one ("ラムラベ24-27").
        /// </summary>
        private bool RunsOn(int s)
        {
            if (s == 0 || t[s].Gap.Length > 0 || t[s - 1].Text.Length != 1 || t[s].Text.Length == 0)
                return false;
            var (before, first) = (t[s - 1].Text[0], t[s].Text[0]);
            return (IsHiragana(before) && IsHiragana(first)) || (IsKatakana(before) && IsKatakana(first));
        }

        private static bool IsHiragana(char c) => c is >= 'ぁ' and <= 'ゖ';

        private static bool IsKatakana(char c) => c is >= 'ァ' and <= 'ヺ'; // not ー, which can be a dash

        /// <summary>
        /// Whether <paramref name="k"/> is a token: the loops' bound, and the guard on reading one. The last
        /// token is End, which no step moves past, so readers only ever ask about a token or one past End.
        /// </summary>
        private bool Within(int k) => k < t.Count;

        private bool Is(int k, Gazetteer.Keyword keyword) => Within(k) && MatchAt(k).Keyword == keyword;

        // Stryker disable once Logical : callers never pass a negative k, nor one past End (see Within), so only the kind decides
        private int? Number(int k) => k >= 0 && Within(k) && t[k].Kind == TokenKind.Number ? t[k].Value : null;

        // Stryker disable once Logical,Conditional : k is always a token here (see Number), and only a word can spell what callers look for: numbers are digits, other runs are letters past U+024F, End is empty
        private string? Word(int k) => k >= 0 && Within(k) && t[k].Kind == TokenKind.Word ? t[k].Text : null;

        /// <summary>Whether the token at <paramref name="k"/> makes the numbers before it a time ("8-11pm", "19-5 18時").</summary>
        private bool LooksLikeTime(int k)
        {
            if (!Within(k))
                // Stryker disable once Boolean : unreachable; callers pass the token after a number, which is at most End
                return false;
            if (t[k].Kind == TokenKind.Number)
                return t[k].Gap.StartsWith(':');
            return TimeWords.Contains(t[k].Text) && string.IsNullOrWhiteSpace(t[k].Gap);
        }

        /// <summary>Whether a time zone at <paramref name="k"/> starts a time of its own: "7-55 LT 16:00".</summary>
        private bool StartsTime(int k) => Word(k) is { Length: > 1 } zone && zone is not ("am" or "pm") && Number(k + 1) is not null;

        private static bool IsMarkerGap(string gap) => gap.All(IsMarker);

        private static bool IsMarker(char c) => char.IsWhiteSpace(c) || c is ':' or '.' or '#';

        /// <summary>What may stand between a name's words: "Lav. Beds", "Sultana's Breath" (whose key is "sultana s breath").</summary>
        private static bool IsNameGap(string gap) => gap.All(c => char.IsWhiteSpace(c) || c is '.' or '・' or '·' or '\'' or '’');

        private static bool IsSlashOrBar(string gap) => gap.Trim() is "/" or "|" or "_";

        private static bool IsDash(string gap) => gap.Trim() is "-" or "‐" or "‑" or "–" or "—" or "~";

        // Stryker disable once Equality : two numbers never touch, since the tokenizer joins adjacent digits, so the gap is never empty
        private static bool IsDashOrSpace(string gap) => IsDash(gap) || (gap.Length > 0 && string.IsNullOrWhiteSpace(gap));
    }
}
