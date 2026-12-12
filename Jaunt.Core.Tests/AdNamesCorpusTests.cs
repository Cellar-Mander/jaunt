using System.Globalization;
using System.Text;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;
using Xunit.Abstractions;

namespace Jaunt.Core.Tests;

/// <summary>
/// How many of the labelled corpus's names <see cref="AdNames"/> reads, so a change to the rules
/// can't quietly lose names it found or find wrong ones. The counts are as measured when the rules
/// were written; raise them when a change finds more.
/// </summary>
public class AdNamesCorpusTests(ITestOutputHelper output)
{
    [Fact]
    public void ReadsTheLabelledNames()
    {
        int labelled = 0, same = 0, within = 0, wrong = 0, none = 0;
        foreach (var (id, root) in PfCorpus.Ads())
        {
            var label = root.GetProperty("labels").GetProperty("name");
            if (label.ValueKind == System.Text.Json.JsonValueKind.Null)
                continue;
            labelled++;
            var expected = label.GetProperty("normalised").GetString()!;
            var found = AdNames.Find(ListingDetails.FirstLine(PartyFinderText.Normalise(root.GetProperty("text").GetString()!)));
            if (found is null)
            {
                none++;
                continue;
            }

            var actual = Normalised(found);
            if (actual == expected)
                same++;
            else if (actual.Contains(expected, StringComparison.Ordinal) || expected.Contains(actual, StringComparison.Ordinal))
                within++;
            else
            {
                wrong++;
                output.WriteLine($"{id}: {found}");
            }
        }

        output.WriteLine($"labelled {labelled}, same {same}, within {within}, wrong {wrong}, none {none}");
        Assert.Equal(319, labelled);
        Assert.True(same >= 203, $"{same} names read as labelled, down from 203");
        Assert.True(same + within >= 259, $"{same + within} names read as labelled or within the label, down from 259");
        Assert.True(wrong <= 28, $"{wrong} names read that aren't the label, up from 28");
    }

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
