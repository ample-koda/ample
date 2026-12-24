using System.Text.RegularExpressions;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the names of the MIDI ports of Windows say: which output belongs to an input, and which port of a device is for its buttons and lights. Pure.</summary>
public static partial class MidiPortNames
{
    /// <summary>Windows keeps at most this many characters of a name: the rest is cut off.</summary>
    public const int Longest = 31;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Plain = new(StringComparer.Ordinal);

    /// <summary>The names with a number behind the second and later ones that are the same ("Keys", "Keys (2)").</summary>
    /// <param name="names">The names as the machine gives them.</param>
    /// <returns>As many names, each one once.</returns>
    public static IReadOnlyList<string> Unique(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        List<string> made = [];
        foreach (string name in names)
        {
            string unique = name;
            for (int n = 2; made.Contains(unique, StringComparer.Ordinal); n++) unique = $"{name} ({n})";
            made.Add(unique);
        }

        return made;
    }

    /// <summary>
    /// The output of the same port of the same device, or null. A second port is called <c>MIDIIN2 (Device)</c> as an input and <c>MIDIOUT2 (Device)</c> as an
    /// output; a first port has the same name on both sides.
    /// </summary>
    /// <param name="input">The name of the input.</param>
    /// <param name="outputs">The names of the outputs.</param>
    /// <returns>The name of the output.</returns>
    public static string? OutputOf(string input, IReadOnlyList<string> outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        if (outputs.Contains(input, StringComparer.Ordinal)) return input;
        (int port, string device) = Parts(input);
        return port == 1 ? null : outputs.FirstOrDefault(output => Parts(output) is (int other, { } name) && other == port && SameDevice(input, device, output, name));
    }

    /// <summary>Whether a port is the second one of a Launchkey: its buttons, knobs and lights. What it sends is never music.</summary>
    /// <param name="name">The name of the port.</param>
    /// <returns>True for a port that is not a keyboard, whatever is chosen.</returns>
    public static bool IsControlPort(string name) => Parts(name) is { Port: > 1 } port && port.Device.Contains("Launchkey", StringComparison.OrdinalIgnoreCase);

    /// <summary>The number of a port in its device: 1 for a plain name, 2 for <c>MIDIIN2 (Device)</c>.</summary>
    /// <param name="name">The name of the port.</param>
    /// <returns>The number.</returns>
    public static int PortNumber(string name) => Parts(name).Port;

    /// <summary>The name of the device a port belongs to.</summary>
    /// <param name="name">The name of the port.</param>
    /// <returns>The name without what Windows puts around it.</returns>
    public static string DeviceOf(string name) =>
        LaunchkeyProtocol.PortOf(name)?.Device is { Length: > 0 } device ? device : Parts(name).Device is { Length: > 0 } known ? known : "Unnamed device";

    /// <summary>Whether two ports, inputs or outputs, belong to one device.</summary>
    /// <param name="one">The name of a port.</param>
    /// <param name="other">The name of another one.</param>
    /// <returns>True when they do.</returns>
    public static bool SameDevice(string one, string other)
    {
        if (one == other) return true;
        // two plain names that only begin alike are two devices: only a second port can be cut off somewhere else
        bool cut = Parts(one).Port > 1 || Parts(other).Port > 1;
        return cut ? SameDevice(one, DeviceOf(one), other, DeviceOf(other)) : DeviceOf(one) == DeviceOf(other);
    }

    /// <summary>Whether two names of a port mean the same device, also after it was plugged in elsewhere. It is asked for every message of a mapped control: the names are kept.</summary>
    /// <param name="one">A name of a port.</param>
    /// <param name="other">Another one.</param>
    /// <returns>True when they do.</returns>
    public static bool SameControl(string one, string other) => one == other || PlainOf(one) == PlainOf(other);

    private static string PlainOf(string name)
    {
        if (Plain.TryGetValue(name, out string? known)) return known;
        if (Plain.Count > 1000) Plain.Clear();   // names can come from a file: bounded
        return Plain[name] = PortNumber(name).ToString(System.Globalization.CultureInfo.InvariantCulture) + WithoutCount(DeviceOf(name));
    }

    /// <summary>A name without the count Windows puts before a device it saw on another plug ("2- Keys").</summary>
    /// <param name="name">The name of a device.</param>
    /// <returns>The name.</returns>
    public static string WithoutCount(string name) => Counted().Replace(name, string.Empty);

    // a name of the longest length is cut off, one letter earlier for MIDIOUT2 than for MIDIIN2: then the part that is left has to agree
    private static bool SameDevice(string input, string device, string output, string other) =>
        device == other || ((input.Length >= Longest || output.Length >= Longest) && device.Length > 0 && other.Length > 0
            && (device.StartsWith(other, StringComparison.Ordinal) || other.StartsWith(device, StringComparison.Ordinal)));

    // the port of the device (1 for a plain name) and the name of the device
    private static (int Port, string Device) Parts(string name) =>
        Numbered().Match(name) is { Success: true } m ? (m.Groups[1].Value[0] - '0', m.Groups[2].Value.TrimEnd(')').TrimEnd()) : (1, name);

    [GeneratedRegex(@"^MIDI(?:IN|OUT)([2-9]) \((.*)$", RegexOptions.CultureInvariant, 200)]
    private static partial Regex Numbered();

    [GeneratedRegex(@"^[0-9]{1,3}- (?=\S)", RegexOptions.CultureInvariant, 200)]
    private static partial Regex Counted();
}
