namespace Ample.Tracker.Formats;

/// <summary>Texts as they come back from a file that has them in fields of a fixed length and in an old alphabet.</summary>
internal static class FitText
{
    /// <summary>The alphabet of a flavour.</summary>
    internal static CodePage PageOf(FlavourRules rules, TrackerProfile profile) => rules.Format switch
    {
        TrackerFormat.Mod => CodePage.Latin1,
        TrackerFormat.S3m => CodePage.Dos,
        // a reader takes the letters of an IT for those of Windows only when OpenMPT made the song
        TrackerFormat.It => rules.Extended && profile.Name == "it-openmpt" ? CodePage.Windows : CodePage.Dos,
        _ => CodePage.Windows,
    };

    /// <summary>A text after a field of a number of bytes; a loss when it is another one.</summary>
    internal static string Field(string text, int length, CodePage page, LossList losses, TrackerPlace place)
    {
        if (text.Length == 0) return text;
        string back = TextCodec.Decode(TextCodec.Encode(text, page, length).Data, page);
        if (back != text) losses.Add("Names that are too long or have letters that the format does not know are cut or get question marks.", place, false);
        return back;
    }

    /// <summary>A text of any length after one of its own bytes and back; what is over the limit is cut.</summary>
    internal static string Unicode(string text, int most)
    {
        string made = text;
        while (TextCodec.Utf8Bytes(made).Length > most) made = made.Substring(0, made.Length - 1);
        return TextCodec.Decode(TextCodec.Utf8Bytes(made), CodePage.Utf8);
    }

    /// <summary>The message of a song after its bytes.</summary>
    internal static string Message(string text, CodePage page, int most, LossList losses)
    {
        if (text.Length == 0) return text;
        string cut = text.Length > most ? text.Substring(0, most) : text;
        string back = TextCodec.Message(TextCodec.EncodeMessage(cut, page).Data, page);
        if (back != text) losses.Song("The message has letters that the format does not know or is too long: it gets question marks or is cut.", false);
        return back;
    }
}
