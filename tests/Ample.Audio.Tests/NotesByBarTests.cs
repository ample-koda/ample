using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

public sealed class NotesByBarTests
{
    private static byte[] Notes(string notes) => Encoding.UTF8.GetBytes("{\"notes\":[" + notes + "]}");

    // what each renderer did before: parse the whole input and keep the notes of one bar
    private static string[] ParsedPerCall(byte[] data, int bar)
    {
        using JsonDocument doc = JsonDocument.Parse(data);
        return [.. doc.RootElement.GetProperty("notes").EnumerateArray().Where(n => n.GetProperty("bar").GetInt32() == bar).Select(n => n.GetRawText())];
    }

    [Fact]
    public void EveryBarMatchesAParsePerCall()
    {
        byte[] data = Notes("""
            {"bar":2,"pitch":60,"beat":1},{"bar":0,"pitch":40},{"bar":2,"pitch":64,"slide":true},
            {"bar":5,"pitch":70,"velocity":200},{"bar":2,"pitch":59,"beat":0.5,"beats":3},{"bar":0,"pitch":43}
            """);
        foreach (int bar in new[] { -1, 0, 1, 2, 5, 6 })
            Assert.Equal(ParsedPerCall(data, bar), NotesByBar.Of(data, bar).Select(n => n.GetRawText()));
    }

    [Fact]
    public void ElementsOutliveTheParsedDocument()
    {
        byte[] data = Notes("""{"bar":3,"pitch":61},{"bar":3,"pitch":62}""");
        JsonElement[] first = NotesByBar.Of(data, 3);
        GC.Collect();
        Assert.Equal([61, 62], first.Select(n => n.GetProperty("pitch").GetInt32()));
        Assert.Same(first, NotesByBar.Of(data, 3));
    }

    [Fact]
    public void AnotherArrayWithTheSameBytesIsReadOnItsOwn()
    {
        byte[] a = Notes("""{"bar":1,"pitch":50}""");
        byte[] b = Notes("""{"bar":1,"pitch":51}""");
        Assert.Equal(50, NotesByBar.Of(a, 1)[0].GetProperty("pitch").GetInt32());
        Assert.Equal(51, NotesByBar.Of(b, 1)[0].GetProperty("pitch").GetInt32());
    }

    [Fact]
    public void BadInputStillThrowsOnEveryCall()
    {
        byte[] data = Notes("""{"pitch":60}""");
        Assert.ThrowsAny<Exception>(() => NotesByBar.Of(data, 0));
        Assert.ThrowsAny<Exception>(() => NotesByBar.Of(data, 0));
    }
}
