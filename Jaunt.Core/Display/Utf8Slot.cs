namespace Jaunt.Core.Display;

/// <summary>
/// The last text it was given, as a <see cref="Utf8Text"/>, for draw code whose possibly long text
/// changes now and then, such as the selected listing's About. Converts again only when the text
/// changes, marking that frame with <see cref="AllocationWatch.Filled"/>, and holds one text, so it
/// doesn't grow across listings. Use from the draw thread only.
/// </summary>
public sealed class Utf8Slot
{
    private string? text;
    private Utf8Text? utf8;

    /// <summary>The text's UTF-8 bytes, followed by a 0 as <see cref="Utf8Text"/>'s are.</summary>
    public ReadOnlySpan<byte> Of(string text)
    {
        // Null before the first text, so that converts too
        if (!string.Equals(text, this.text, StringComparison.Ordinal))
        {
            AllocationWatch.Filled();
            utf8 = new Utf8Text(text);
            this.text = text;
        }

        return utf8!.Span;
    }
}
