using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;
using Xunit.Abstractions;

namespace Jaunt.Core.Tests;

/// <summary>
/// The title of every labelled corpus ad, against the titles stored in
/// <c>Fixtures/ad-names/expected-titles.json</c>, so a change to <see cref="ListingDetails.Title(string)"/> can't swap one
/// ad's name for another unnoticed. Each title is scored against the ad's name label:
/// <list type="bullet">
/// <item><b>correct</b>: the title is the label (both normalised as Corpus/README.md says), or it is
/// the ad's line and holds the label as a whole name (<see cref="HoldsLabel"/>).</item>
/// <item><b>fallback</b>: it is the line, and the whole line cut to a title doesn't hold the label either.</item>
/// <item><b>corrupt</b>: a name was read (<see cref="ListingDetails.SiteName"/>) and it isn't the label, even
/// if it holds it, since a name is shown as the venue's; or trimming the line took the label off it.</item>
/// </list>
/// To accept intended changes, run the test with <c>JAUNT_UPDATE_AD_NAMES=1</c>:
/// <c>JAUNT_UPDATE_AD_NAMES=1 dotnet test --filter AdNamesCorpusTests</c>. It rewrites the fixture in
/// the source tree from today's titles; check its diff before committing.
/// </summary>
public class AdNamesCorpusTests(ITestOutputHelper output)
{
    private const string UpdateVariable = "JAUNT_UPDATE_AD_NAMES";

    private static readonly DateOnly Seen = new(2026, 11, 6);

    public enum Score { Correct, Fallback, Corrupt }

    internal sealed record Expected(string Id, string Label, string Title, string Score);

    [Fact]
    public void EachLabelledAdKeepsItsTitle()
    {
        var actual = Titles();
        var counts = actual.GroupBy(a => a.Score).ToDictionary(g => g.Key, g => g.Count());
        output.WriteLine($"labelled {actual.Count}: " + string.Join(", ", Enum.GetNames<Score>().Select(s => $"{s.ToLowerInvariant()} {counts.GetValueOrDefault(s.ToLowerInvariant())}")));
        foreach (var ad in actual.Where(a => a.Score == "corrupt"))
            output.WriteLine($"corrupt {ad.Id}: \"{ad.Title}\" for \"{ad.Label}\"{(LabelPlus(ad) ? " (label plus)" : "")}");

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            File.WriteAllText(SourceFixture(), Serialise(actual));
            output.WriteLine($"Rewrote {SourceFixture()}");
            return;
        }

        var expected = Deserialise(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ad-names", "expected-titles.json")));
        var changes = Changes(expected, actual);
        Assert.True(changes.Count == 0,
            $"{changes.Count} ad titles changed (if intended, rerun with {UpdateVariable}=1 and check the fixture's diff):\n" + string.Join('\n', changes));
    }

    [Fact]
    public void AChangedTitleIsNamedWithItsOldAndNewTitle()
    {
        var expected = new[] { new Expected("pf-0001", "club noir", "Club Noir", "correct"), new Expected("pf-0002", "virtue", "VIRTUE", "correct") };
        var actual = new[] { expected[0], new Expected("pf-0002", "virtue", "NSFW", "corrupt") };

        Assert.Equal(["pf-0002: \"VIRTUE\" (correct) → \"NSFW\" (corrupt), label \"virtue\""], Changes(expected, actual));
    }

    [Fact]
    public void AChangedLabelIsNamedWithItsOldLabel()
    {
        var expected = new[] { new Expected("pf-0002", "virtue", "VIRTUE RESTRICTED", "corrupt") };
        var actual = new[] { new Expected("pf-0002", "virtue restricted", "VIRTUE RESTRICTED", "correct") };

        Assert.Equal(["pf-0002: \"VIRTUE RESTRICTED\" (corrupt) → \"VIRTUE RESTRICTED\" (correct), label \"virtue restricted\" (was \"virtue\")"], Changes(expected, actual));
    }

    [Fact]
    public void AMissingOrNewAdIsNamed()
    {
        var a = new Expected("pf-0001", "club noir", "Club Noir", "correct");
        var b = new Expected("pf-0002", "virtue", "VIRTUE", "correct");

        Assert.Equal(["pf-0002: \"VIRTUE\" (correct) → no longer labelled"], Changes([a, b], [a]));
        Assert.Equal(["pf-0002: newly labelled, \"VIRTUE\" (correct)"], Changes([a], [a, b]));
    }

    [Theory]
    [InlineData("Club Noir", true, "Club Noir | Bar", "club noir", Score.Correct)]
    [InlineData("The Club-Noir!", true, "Club Noir | Bar", "club noir", Score.Correct)]
    [InlineData("★ Club Noir tonight ★", false, "★ Club Noir tonight ★", "club noir", Score.Correct)]
    [InlineData("Clubnoir tonight", false, "Clubnoir tonight", "club noir", Score.Fallback)]
    [InlineData("Club Noirs tonight", false, "Club Noirs tonight", "club noir", Score.Fallback)]
    [InlineData("1 Club Noir2", false, "1 Club Noir2", "club noir", Score.Fallback)]
    [InlineData("Gaia 20-30 のレポリット水族館、Mist", false, "Gaia 20-30 のレポリット水族館、Mist", "レポリット水族館", Score.Correct)]
    [InlineData("CafeOffStream内併設", false, "CafeOffStream内併設", "cafeoffstream", Score.Correct)]
    [InlineData("MyCafeOffStream内", false, "MyCafeOffStream内", "cafeoffstream", Score.Fallback)]
    [InlineData("Mioのアトリエ装備販売中", false, "Mioのアトリエ装備販売中", "mioのアトリエ", Score.Correct)]
    [InlineData("Noir", true, "Club Noir | Bar", "club noir", Score.Corrupt)]
    [InlineData("Club Noir NSFW", true, "Club Noir | Bar", "club noir", Score.Corrupt)]
    [InlineData("THE", true, "Club Noir | Bar", "club noir", Score.Corrupt)]
    // A line trimmed, with the label still on it and without
    [InlineData("Club Noir tonight", false, "[RP] Club Noir tonight | 9pm", "club noir", Score.Correct)]
    [InlineData("Come by tonight", false, "Come by tonight | Club Noir", "club noir", Score.Corrupt)]
    public void ScoresATitle(string title, bool read, string line, string label, Score score) =>
        Assert.Equal(score, ScoreOf(title, read, line, label));

    /// <summary>What an ad's title leaves out of its line is in an address, a time or a bracket, so a line is never a name read from it.</summary>
    [Fact]
    public void ATrimmedLineLeavesOutOnlyAddressesTimesAndBrackets()
    {
        var trimmed = 0;
        foreach (var (id, root) in PfCorpus.Ads())
        {
            var normalised = PartyFinderText.Normalise(root.GetProperty("text").GetString()!);
            var listedOn = root.GetProperty("listedOn")[0].GetString();
            var line = ListingDetails.FirstLine(normalised);
            List<Range> parsed = [.. OpeningTimes.Ranges(normalised.Text, Seen), .. TestGazetteer.Parser.Ranges(normalised, listedOn)];
            var title = AdLine.Trim(line, parsed, TestGazetteer.Parser.NamesOnlyWorlds);
            var at = line.IndexOf(title, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{id}: \"{title}\" isn't in \"{line}\"");
            trimmed += title == line ? 0 : 1;
            for (var i = 0; i < line.Length; i++)
            {
                if ((i < at || i >= at + title.Length) && char.IsLetterOrDigit(line[i]))
                    Assert.True(parsed.Any(r => r.Start.Value <= i && i < r.End.Value) || InBracket(line, i), $"{id}: \"{title}\" leaves out '{line[i]}' at {i} of \"{line}\"");
            }
        }

        Assert.True(trimmed > 100, $"only {trimmed} lines were trimmed");
    }

    private static bool InBracket(string line, int at) =>
        line.LastIndexOfAny(['[', '(', '{', '<', '【'], at) is var open and >= 0 && line.IndexOfAny([']', ')', '}', '>', '】'], open) > at;

    /// <summary>Each labelled ad's title and score, in corpus order.</summary>
    private static List<Expected> Titles()
    {
        var titles = new List<Expected>();
        foreach (var (id, root) in PfCorpus.Ads())
        {
            var name = root.GetProperty("labels").GetProperty("name");
            if (name.ValueKind == JsonValueKind.Null)
                continue;
            var label = name.GetProperty("normalised").GetString()!;
            var normalised = PartyFinderText.Normalise(root.GetProperty("text").GetString()!);
            var listedOn = root.GetProperty("listedOn")[0].GetString();
            var title = ListingDetails.Title(normalised, TestGazetteer.Parser, listedOn, Seen);
            var read = ListingDetails.SiteName(normalised, TestGazetteer.Parser) is not null;
            titles.Add(new Expected(id, label, title, ScoreOf(title, read, ListingDetails.FirstLine(normalised), label).ToString().ToLowerInvariant()));
        }

        return titles;
    }

    /// <param name="read">Whether the title is a name read from the ad, rather than its line.</param>
    /// <param name="line">The ad's first line, whole.</param>
    internal static Score ScoreOf(string title, bool read, string line, string label)
    {
        var words = Normalised(title);
        if (words == label)
            return Score.Correct;
        if (read)
            return Score.Corrupt;
        if (HoldsLabel(words, label))
            return Score.Correct;
        return HoldsLabel(Normalised(ListingDetails.Shorten(line)), label) ? Score.Corrupt : Score.Fallback;
    }

    private static bool LabelPlus(Expected ad) => HoldsLabel(Normalised(ad.Title), ad.Label);

    /// <summary>
    /// Whether normalised text holds the label as a whole name. An edge of the label counts as a word
    /// edge unless a Latin letter or digit sits on both sides of it ("club noir" isn't in "club noirs"),
    /// since Japanese, and Latin run into Japanese ("cafeoffstream内"), has no spaces between words.
    /// </summary>
    internal static bool HoldsLabel(string text, string label)
    {
        for (var at = text.IndexOf(label, StringComparison.Ordinal); at >= 0; at = text.IndexOf(label, at + 1, StringComparison.Ordinal))
        {
            var end = at + label.Length;
            if ((at == 0 || !(IsLatinOrDigit(text[at - 1]) && IsLatinOrDigit(label[0])))
                && (end == text.Length || !(IsLatinOrDigit(text[end]) && IsLatinOrDigit(label[^1]))))
                return true;
        }

        return false;
    }

    private static bool IsLatinOrDigit(char c) => char.IsDigit(c) || (char.IsLetter(c) && c < '\u0250');

    /// <summary>One line per ad whose title or score differs, or that is in only one of the two lists.</summary>
    internal static List<string> Changes(IReadOnlyList<Expected> expected, IReadOnlyList<Expected> actual)
    {
        var now = actual.ToDictionary(a => a.Id);
        var changes = new List<string>();
        foreach (var old in expected)
        {
            if (!now.Remove(old.Id, out var current))
                changes.Add($"{old.Id}: \"{old.Title}\" ({old.Score}) → no longer labelled");
            else if (current != old)
                changes.Add($"{old.Id}: \"{old.Title}\" ({old.Score}) → \"{current.Title}\" ({current.Score}), label \"{current.Label}\""
                    + (current.Label == old.Label ? "" : $" (was \"{old.Label}\")"));
        }

        changes.AddRange(actual.Where(a => now.ContainsKey(a.Id)).Select(a => $"{a.Id}: newly labelled, \"{a.Title}\" ({a.Score})"));
        return changes;
    }

    private static readonly JsonSerializerOptions FixtureJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>A JSON array with one ad per line, so a change shows in a diff as the lines of the ads it changed.</summary>
    private static string Serialise(IEnumerable<Expected> ads) =>
        "[\n" + string.Join(",\n", ads.Select(a => "  " + JsonSerializer.Serialize(a, FixtureJson))) + "\n]\n";

    private static List<Expected> Deserialise(string json) => JsonSerializer.Deserialize<List<Expected>>(json, FixtureJson)!;

    private static string SourceFixture([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", "ad-names", "expected-titles.json");

    /// <summary>As the corpus normalises a name (Corpus/README.md): NFKC, case-folded, & as "and", punctuation as spaces, no leading "the".</summary>
    private static string Normalised(string name)
    {
        var text = name.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture).Replace("&", " and ", StringComparison.Ordinal);
        var spaced = new StringBuilder(text.Length);
        foreach (var c in text)
            spaced.Append(char.IsLetterOrDigit(c) ? c : ' ');
        var words = spaced.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Length > 1 && words[0] == "the" ? words[1..] : words);
    }
}
