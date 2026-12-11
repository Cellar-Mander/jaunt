using System.Text;

namespace Jaunt.Core.Display;

/// <summary>
/// A fixed text encoded to UTF-8 once, for draw code to hand ImGui as bytes. Dalamud's bindings encode
/// a <see cref="string"/> on every call, and one of 511 bytes or more into a buffer rented from
/// <c>ArrayPool</c>, which allocates the first time a size is rented on a thread and again after the
/// pool trims it (ebd 1ede87fd). The bytes are followed by a 0, which the bindings check for, so they
/// don't copy them to add one.
/// </summary>
public sealed class Utf8Text
{
    private readonly byte[] bytes;

    public Utf8Text(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
    }

    /// <summary>The text's bytes, without the 0 after them.</summary>
    public ReadOnlySpan<byte> Span => bytes.AsSpan(0, bytes.Length - 1);

    public override string ToString() => Encoding.UTF8.GetString(Span);
}
