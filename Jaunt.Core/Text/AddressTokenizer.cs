using System.Globalization;
using System.Text;

namespace Jaunt.Core.Text;

internal enum TokenKind
{
    Word,
    Number,
    Cjk,

    /// <summary>Always last: holds the separators after the last word, such as a closing bracket.</summary>
    End,
}

/// <summary>A word, number or CJK word, with the separator text before it.</summary>
/// <param name="Text">Lower case for words; as written otherwise.</param>
/// <param name="Raw">As written.</param>
/// <param name="Gap">The separators between the previous token and this one; empty when they touch.</param>
/// <param name="Value">A number's value, or -1 when it is too long to be one an address uses.</param>
internal readonly record struct Token(TokenKind Kind, string Text, string Raw, string Gap, int Value);

/// <summary>
/// Splits normalised ad text into tokens. Latin runs split where a lower-case letter meets an
/// upper-case one ("HypMist" → hyp, mist) and where letters meet digits ("W30" → w, 30). Runs of other
/// scripts have no spaces, so they are split greedily on the gazetteer's words, longest first, and
/// otherwise one character at a time. Characters drawn like a katakana one are read as it ("ラべ" with
/// a hiragana べ → ラベ), and a kanji number before 区 as a number ("一区" → 1, 区).
/// </summary>
internal static class AddressTokenizer
{
    private const int MaxNumberDigits = 6;
    private const int MaxKanjiDigits = 3; // "二十三", the longest up to 30
    private const string KanjiDigits = "一二三四五六七八九";

    /// <summary>Words ads run onto the end of a name: "Shiroganesubdivision", "TMSub".</summary>
    private static readonly string[] RunOnWords = ["subdivision", "Sub"];

    /// <param name="words">CJK words to split runs on; null keeps each run whole.</param>
    public static List<Token> Tokenize(string text, IReadOnlySet<string>? words, int maxWordLength)
    {
        text = FoldLookAlikes(text);
        var tokens = new List<Token>();
        var gap = new StringBuilder();
        var lookup = (words as HashSet<string>)?.GetAlternateLookup<ReadOnlySpan<char>>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var start = i;
            if (IsLatinLetter(c))
            {
                while (i < text.Length && IsLatinLetter(text[i]))
                    i++;
                AddLatin(tokens, gap, text[start..i]);
            }
            else if (char.IsAsciiDigit(c))
            {
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                    i++;
                var digits = text[start..i];
                var value = digits.Length <= MaxNumberDigits ? int.Parse(digits, CultureInfo.InvariantCulture) : -1;
                Add(tokens, gap, TokenKind.Number, digits, digits, value);
            }
            else if (c is 'ー' or 'の' && DigitAt(text, i - 1) && DigitAt(text, i + 1))
            {
                gap.Append('-'); // a long-vowel mark between digits is a dash, and so is の: "10ー58", "26の30"
                i++;
            }
            else if (char.IsLetter(c))
            {
                while (i < text.Length && char.IsLetter(text[i]) && !IsLatinLetter(text[i]))
                    i++;
                AddRun(tokens, gap, text.AsSpan(start, i - start), DigitAt(text, start - 1), DigitAt(text, i), lookup, maxWordLength);
            }
            else
            {
                gap.Append(c);
                i++;
            }
        }

        var none = ""; // End has no text, as written or folded
        Add(tokens, gap, TokenKind.End, none, none);
        return tokens;
    }

    /// <summary>Reads characters typed for the katakana they are drawn like: hiragana へ, べ, ぺ and the kanji 卜.</summary>
    private static string FoldLookAlikes(string text) =>
        text.Replace('へ', 'ヘ').Replace('べ', 'ベ').Replace('ぺ', 'ペ').Replace('卜', 'ト');

    private static bool DigitAt(string text, int i) => i >= 0 && i < text.Length && char.IsAsciiDigit(text[i]);

    private static bool IsLatinLetter(char c) => c < 0x250 && char.IsLetter(c);

    private static void Add(List<Token> tokens, StringBuilder gap, TokenKind kind, string text, string raw, int value = 0)
    {
        tokens.Add(new Token(kind, text, raw, gap.ToString(), value));
        gap.Clear();
    }

    private static void AddLatin(List<Token> tokens, StringBuilder gap, string run)
    {
        var start = 0;
        for (var k = 1; k <= run.Length; k++)
        {
            if (k < run.Length && !(char.IsLower(run[k - 1]) && char.IsUpper(run[k])))
                continue;
            var part = run[start..k];
            start = k;
            foreach (var word in RunOnWords)
            {
                if (part.Length <= word.Length || !part.EndsWith(word, StringComparison.Ordinal))
                    continue;
                var name = part[..^word.Length];
                Add(tokens, gap, TokenKind.Word, name.ToLowerInvariant(), name);
                part = word;
            }

            Add(tokens, gap, TokenKind.Word, part.ToLowerInvariant(), part);
        }
    }

    private static void AddRun(
        List<Token> tokens, StringBuilder gap, ReadOnlySpan<char> run, bool afterDigit, bool beforeDigit,
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>>? words, int maxWordLength)
    {
        if (words is not { } lookup)
        {
            var whole = run.ToString();
            Add(tokens, gap, TokenKind.Cjk, whole, whole);
            return;
        }

        var pos = 0;
        while (pos < run.Length)
        {
            // A long-vowel mark no name uses, touching a number, is a dash: "ミストー10", "22ーアパ"
            if (run[pos] == 'ー' && (pos == 0 ? afterDigit : pos == run.Length - 1 && beforeDigit))
            {
                gap.Append('-');
                pos++;
                continue;
            }

            if (KanjiWard(run[pos..]) is ( > 0 and var digits, var value))
            {
                var number = run.Slice(pos, digits).ToString();
                Add(tokens, gap, TokenKind.Number, number, number, value);
                pos += digits; // now at the 区, read below
            }

            var length = 1; // an unknown character is a token of its own
            // Stryker disable once Equality : a one-character word is length 1, the default, so trying it changes nothing
            for (var l = Math.Min(maxWordLength, run.Length - pos); l > 1; l--)
            {
                if (lookup.Contains(run.Slice(pos, l)))
                {
                    length = l;
                    break;
                }
            }

            var word = run.Slice(pos, length).ToString();
            Add(tokens, gap, TokenKind.Cjk, word, word);
            pos += length;
        }
    }

    /// <summary>The kanji number <paramref name="run"/> starts with when 区 follows it, and its length; 0 long when there is none.</summary>
    private static (int Length, int Value) KanjiWard(ReadOnlySpan<char> run)
    {
        var value = 0;
        for (var k = 0; k < run.Length && k <= MaxKanjiDigits; k++)
        {
            if (run[k] == '区')
                return (k, value);
            var digit = KanjiDigits.IndexOf(run[k]) + 1;
            if (run[k] == '十')
                value = Math.Max(value, 1) * 10;
            else if (digit > 0 && value % 10 == 0)
                value += digit;
            else
                break;
        }

        return default;
    }
}
