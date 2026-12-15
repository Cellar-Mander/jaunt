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
/// <c>Fixtures/ad-names/expected-titles.json</c>, so a change to <see cref="AdNames"/> can't swap one
/// ad's name for another unnoticed. Each title is scored against the ad's name label:
/// <list type="bullet">
/// <item><b>correct</b>: the title is the label (both normalised as Corpus/README.md says), or no name
/// was read and the first line the title falls back to holds the label as a whole name (<see cref="HoldsLabel"/>).</item>
/// <item><b>fallback</b>: no name was read and the first line doesn't contain the label.</item>
/// <item><b>corrupt</b>: a name was read and it isn't the label: a fragment ("THE", "Bath"), other
/// text, a part of the label, or the whole label plus other words. The last counts as corrupt because
/// the label already takes in every word a reader would count as the name (generic words included,
/// "Cafe Canopy"), so the extra words are a tag, event title or address glued onto it, and the title
/// presents them as the venue's name. Scoring it correct would let a rule that over-reads pass as one
/// that reads names. The output marks these "label plus" so they can be told from other corrupt names.</item>
/// </list>
/// To accept intended changes, run the test with <c>JAUNT_UPDATE_AD_NAMES=1</c>:
/// <c>JAUNT_UPDATE_AD_NAMES=1 dotnet test --filter AdNamesCorpusTests</c>. It rewrites the fixture in
/// the source tree from today's titles; check its diff before committing.
/// </summary>
public class AdNamesCorpusTests(ITestOutputHelper output)
{
    private const string UpdateVariable = "JAUNT_UPDATE_AD_NAMES";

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
    [InlineData("Club Noir", "First line", "club noir", Score.Correct)]
    [InlineData("The Club-Noir!", "First line", "club noir", Score.Correct)]
    [InlineData("★ Club Noir tonight ★", "★ Club Noir tonight ★", "club noir", Score.Correct)]
    [InlineData("Clubnoir tonight", "Clubnoir tonight", "club noir", Score.Fallback)]
    [InlineData("Club Noirs tonight", "Club Noirs tonight", "club noir", Score.Fallback)]
    [InlineData("1 Club Noir2", "1 Club Noir2", "club noir", Score.Fallback)]
    [InlineData("Gaia 20-30 のレポリット水族館、Mist", "Gaia 20-30 のレポリット水族館、Mist", "レポリット水族館", Score.Correct)]
    [InlineData("CafeOffStream内併設", "CafeOffStream内併設", "cafeoffstream", Score.Correct)]
    [InlineData("MyCafeOffStream内", "MyCafeOffStream内", "cafeoffstream", Score.Fallback)]
    [InlineData("Mioのアトリエ装備販売中", "Mioのアトリエ装備販売中", "mioのアトリエ", Score.Correct)]
    [InlineData("Noir", "First line", "club noir", Score.Corrupt)]
    [InlineData("Club Noir NSFW", "First line", "club noir", Score.Corrupt)]
    [InlineData("THE", "First line", "club noir", Score.Corrupt)]
    public void ScoresATitle(string title, string firstLine, string label, Score score) =>
        Assert.Equal(score, ScoreOf(title, firstLine, label));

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
            var title = ListingDetails.Title(normalised, TestGazetteer.Parser, listedOn, new DateOnly(2026, 11, 6));
            var firstLine = ListingDetails.Shorten(ListingDetails.FirstLine(normalised));
            titles.Add(new Expected(id, label, title, ScoreOf(title, firstLine, label).ToString().ToLowerInvariant()));
        }

        return titles;
    }

    /// <summary>
    /// No name was read when the title is the first-line fallback. A read name that happens to equal the
    /// first line can't be told from the fallback, so it is scored as one.
    /// </summary>
    internal static Score ScoreOf(string title, string firstLine, string label)
    {
        var words = Normalised(title);
        if (words == label)
            return Score.Correct;
        if (title != firstLine)
            return Score.Corrupt;
        return HoldsLabel(words, label) ? Score.Correct : Score.Fallback;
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
