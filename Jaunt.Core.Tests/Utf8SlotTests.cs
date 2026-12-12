using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Jaunt.Core.Display;

namespace Jaunt.Core.Tests;

public class Utf8SlotTests
{
    // Over 511 UTF-8 bytes, as the bindings copy those, with characters of two, three and four bytes
    private static readonly string LongJapanese = string.Concat(Enumerable.Repeat("毎週土曜22時から・Café 🍷\n", 40));

    [Theory]
    [InlineData("")]
    [InlineData("About")]
    [InlineData("Café ・ 15時から\nline two 🍷")]
    public void HoldsTheTextsUtf8BytesFollowedByAZero(string text)
    {
        var span = new Utf8Slot().Of(text);
        Assert.Equal(Encoding.UTF8.GetBytes(text), span.ToArray());
        Assert.Equal(0, Unsafe.Add(ref MemoryMarshal.GetReference(span), span.Length));
    }

    [Fact]
    public void HoldsALongNonAsciiTextWhole()
    {
        var span = new Utf8Slot().Of(LongJapanese);
        Assert.True(span.Length > 511);
        Assert.Equal(LongJapanese, Encoding.UTF8.GetString(span));
    }

    // The same text, even as another string, is the same bytes rather than converted again each frame
    [Fact]
    public void KeepsTheBytesWhileTheTextIsTheSame()
    {
        var slot = new Utf8Slot();
        ref readonly var first = ref MemoryMarshal.GetReference(slot.Of(LongJapanese));
        Assert.True(Unsafe.AreSame(in first, in MemoryMarshal.GetReference(slot.Of(LongJapanese))));
        Assert.True(Unsafe.AreSame(in first, in MemoryMarshal.GetReference(slot.Of(new string(LongJapanese.AsSpan())))));
    }

    // Another listing selected, then the first again: each time its own text, as the slot holds one
    [Fact]
    public void ChangesWithTheText()
    {
        var slot = new Utf8Slot();
        slot.Of(LongJapanese);
        Assert.Equal("Tavern night", Encoding.UTF8.GetString(slot.Of("Tavern night")));
        Assert.Equal(LongJapanese, Encoding.UTF8.GetString(slot.Of(LongJapanese)));
        Assert.Equal("", Encoding.UTF8.GetString(slot.Of("")));
    }

    // Converting allocates, so the self-test mustn't measure that frame; keeping the bytes doesn't
    [Fact]
    public void MarksTheFrameFilledWhenItConverts()
    {
        var slot = new Utf8Slot();
        var watch = new AllocationWatch();
        watch.Start();
        slot.Of(LongJapanese);
        watch.Stop();
        Assert.Null(watch.Last);

        watch.Start();
        slot.Of("Tavern night");
        watch.Stop();
        Assert.Null(watch.Last);
    }
}
