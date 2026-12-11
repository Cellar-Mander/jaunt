using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Jaunt.Core.Display;

namespace Jaunt.Core.Tests;

public class Utf8TextTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Refresh cooldown")]
    [InlineData("Café ・ 15時から\nline two")]
    public void HoldsTheTextsUtf8Bytes(string text)
    {
        var utf8 = new Utf8Text(text);
        Assert.Equal(Encoding.UTF8.GetBytes(text), utf8.Span.ToArray());
        Assert.Equal(text, utf8.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("Café ・ 15時から")]
    public void TheBytesAreFollowedByAZero(string text)
    {
        var span = new Utf8Text(text).Span;
        Assert.Equal(0, Unsafe.Add(ref MemoryMarshal.GetReference(span), span.Length));
    }

    [Fact]
    public void ReadingTheBytesAllocatesNothing()
    {
        var utf8 = new Utf8Text(new string('a', 2000));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var length = utf8.Span.Length;
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(2000, length);
    }

    [Fact]
    public void RefusesNull() => Assert.Throws<ArgumentNullException>(() => new Utf8Text(null!));
}
