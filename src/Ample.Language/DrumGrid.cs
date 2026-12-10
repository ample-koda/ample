using System.Globalization;

namespace Ample.Language;

/// <summary>
/// One step of a drum grid (plan note-tools NT11). <see cref="Text"/> is exactly what the grid writes for the step, so an editor that changes another step
/// can write this one back unchanged.
/// </summary>
/// <param name="Text">The text of the step (<c>x</c>, <c>x7</c>, <c>r3</c>, <c>x?30%</c>, <c>f&lt;</c>, <c>X__</c> ...).</param>
/// <param name="Base">What the step is: <c>.</c> rest, <c>x</c>, <c>X</c>, <c>o</c>, a digit 1 to 9 (an old level), <c>f</c> flam, <c>r</c> roll.</param>
/// <param name="Strength">The strength 0 to 9 written after the base (<c>x7</c>), or -1.</param>
/// <param name="Nudge">-2 to 2: <c>&lt;&lt;</c> and <c>&lt;</c> earlier, <c>&gt;</c> and <c>&gt;&gt;</c> later, in units of the block's <c>nudge</c>.</param>
/// <param name="Roll">The hits of a roll (<c>r3</c> is 3), 0 when it is not a roll.</param>
/// <param name="Chance">The chance in percent that the hit plays (<c>?</c> is 50), 0 when it always plays.</param>
/// <param name="Extra">The steps the hit lasts longer (one per <c>_</c>).</param>
/// <param name="RollStep">The velocity added at every hit of a roll (<c>r3-10</c> is -10), -100..100; the ratchet rule of the note pipelines.</param>
public sealed record DrumStep(string Text, char Base, int Strength = -1, int Nudge = 0, int Roll = 0, int Chance = 0, int Extra = 0, int RollStep = 0)
{
    /// <summary>Gets a value indicating whether the step is a rest.</summary>
    public bool IsRest => Base == '.';

    /// <summary>Gets a value indicating whether the step is a flam (a soft grace hit just before the main hit).</summary>
    public bool Flam => Base == 'f';

    /// <summary>Gets the level character of the step as the older grids write it: the strength as a digit (<c>x7</c> is 7, <c>x0</c> is 0, silent),
    /// else the base, where a flam and a roll are a plain hit (x). The renderers turn it into a velocity; the step editors show it.</summary>
    public char Level => Strength >= 0 ? (char)('0' + Strength) : Base is 'f' or 'r' ? 'x' : Base;
}

/// <summary>
/// The one reading of a drum grid (plan note-tools NT11), used by the build of <c>drums</c> (built-in sound and sample kits), the check of a pattern and the
/// Serendipity step editor. JavaScript twin: <c>web/lib/drum-grid.mjs</c>; a shared table (<c>spec-tests/drum-grid/steps.json</c>) runs both.
/// A grid of the older kind (one character per step: <c>x X o .</c> and the digits 1 to 9) reads exactly as before. A step can add:
/// a strength digit after <c>x</c>, <c>X</c>, <c>o</c> or <c>f</c> (<c>x7</c>); <c>&lt;</c>, <c>&lt;&lt;</c>, <c>&gt;</c>, <c>&gt;&gt;</c> (nudge);
/// <c>?</c> or <c>?30%</c> (chance in percent); <c>_</c> per extra step of length. <c>f</c> is a flam, <c>r2</c> to <c>r32</c> a roll.
/// </summary>
public static partial class DrumGrid
{
    /// <summary>The most hits of a roll (the ratchet limit of the note pipelines).</summary>
    public const int MaxRoll = NotePipeline.MaxRatchet;

    /// <summary>The most extra steps of length one hit can have.</summary>
    public const int MaxExtra = 16;

    /// <summary>The characters a grid may hold, for messages.</summary>
    public const string Allowed = "x, X, o, the digits 1 to 9, ., f (flam), r2 to r32 (roll, r3-10 softer at every hit), a strength digit after x X o f, < > (nudge), ? or ?30% (chance), _ (longer)";

    /// <summary>
    /// The first AMPLE version in which a digit right after x, X, o or f is the strength of that step (<c>x7</c> is one step).
    /// In older versions the digit is a step of its own (<c>x7</c> is two steps).
    /// </summary>
    public const int StrengthSince = 2;

    /// <summary>Reads a grid strictly.</summary>
    /// <param name="steps">The grid text (without the voice name and the options).</param>
    /// <param name="error">Why it cannot be read, or null.</param>
    /// <param name="version">The AMPLE version of the song (before <see cref="StrengthSince"/> a digit after x X o f is a step of its own).</param>
    /// <returns>The steps, or null with <paramref name="error"/> set.</returns>
    public static IReadOnlyList<DrumStep>? Parse(string steps, out string? error, int version = AmpleVersions.Current)
    {
        ArgumentNullException.ThrowIfNull(steps);
        List<DrumStep> result = [];
        int i = 0;
        while (i < steps.Length)
        {
            DrumStep? step = One(steps, ref i, out error, version);
            if (step is null) return null;
            result.Add(step);
        }

        error = null;
        return result;
    }

    /// <summary>Reads a grid the way the built-in sound always did: a character that is not a step is a rest of one step.</summary>
    /// <param name="steps">The grid text.</param>
    /// <param name="version">The AMPLE version of the song.</param>
    /// <returns>The steps.</returns>
    public static IReadOnlyList<DrumStep> ParseLenient(string steps, int version = AmpleVersions.Current)
    {
        ArgumentNullException.ThrowIfNull(steps);
        List<DrumStep> result = [];
        int i = 0;
        while (i < steps.Length)
        {
            int start = i;
            DrumStep? step = One(steps, ref i, out _, version);
            if (step is null)
            {
                char legacy = steps[start];   // the character on its own, as the older grids read it: a step when it is one, else a rest
                result.Add(new DrumStep(legacy.ToString(), legacy is 'x' or 'X' or 'o' or (>= '1' and <= '9') ? legacy : '.'));
                i = start + 1;
                continue;
            }

            result.Add(step);
        }

        return result;
    }

    private static DrumStep? One(string s, ref int i, out string? error, int version)
    {
        error = null;
        int start = i;
        char c = s[i++];
        if (c == '.') return new DrumStep(".", '.');
        int strength = -1, roll = 0, rollStep = 0;
        if (c is 'x' or 'X' or 'o' or 'f')
        {
            if (version >= StrengthSince && i < s.Length && char.IsAsciiDigit(s[i])) strength = s[i++] - '0';
        }
        else if (c == 'r')
        {
            int digits = i;
            while (i < s.Length && char.IsAsciiDigit(s[i]) && i - digits < 2) i++;
            if (i == digits || !int.TryParse(s.AsSpan(digits, i - digits), NumberStyles.None, CultureInfo.InvariantCulture, out roll) || roll < 2 || roll > MaxRoll)
            {
                error = $"a roll is r2 to r{MaxRoll} (found '{s[start..i]}')";
                return null;
            }

            if (i < s.Length && s[i] is '+' or '-')
            {
                // the velocity of every next hit of the roll: r3-10 gets softer, r3+10 louder (ratchet(n, velocity=) of the note pipelines)
                int sign = s[i] == '-' ? -1 : 1, from = ++i;
                while (i < s.Length && char.IsAsciiDigit(s[i]) && i - from < 3) i++;
                if (i == from || !int.TryParse(s.AsSpan(from, i - from), NumberStyles.None, CultureInfo.InvariantCulture, out rollStep) || rollStep > 100)
                {
                    error = $"the velocity step of a roll is -100 to +100, like r3-10 (found '{s[start..i]}')";
                    return null;
                }

                rollStep *= sign;
            }
        }
        else if (c is not (>= '1' and <= '9'))
        {
            error = $"'{c}' is not a step; a grid may hold {Allowed}";
            return null;
        }

        int nudge = 0, chance = 0, extra = 0;
        bool nudged = false, chanced = false;
        while (i < s.Length)
        {
            char m = s[i];
            if (m is '<' or '>')
            {
                if (nudged) { error = $"a step has one nudge of at most two < or > (found '{s[start..Math.Min(s.Length, i + 1)]}')"; return null; }
                nudged = true;
                int sign = m == '<' ? -1 : 1;
                nudge = sign;
                i++;
                if (i < s.Length && s[i] == m) { nudge = 2 * sign; i++; }
            }
            else if (m == '?')
            {
                if (chanced) { error = $"a step has one ? (found '{s[start..(i + 1)]}')"; return null; }
                chanced = true;
                i++;
                int digits = i;
                while (i < s.Length && char.IsAsciiDigit(s[i]) && i - digits < 3) i++;
                chance = 50;
                if (i > digits || (i < s.Length && s[i] == '%'))
                {
                    // the owner's rule: a chance is written with its percent sign (x?30%); x? alone is 50 %
                    if (i == s.Length || s[i] != '%') { error = $"a chance is written with a percent sign, like x?{s[digits..i]}% (found '{s[start..i]}')"; return null; }
                    i++;
                    if (!int.TryParse(s.AsSpan(digits, i - 1 - digits), NumberStyles.None, CultureInfo.InvariantCulture, out chance) || chance < 1 || chance > 100)
                    {
                        error = $"a chance is ?1% to ?100% (found '{s[start..i]}')";
                        return null;
                    }
                }
            }
            else if (m == '_')
            {
                if (++extra > MaxExtra) { error = $"a hit lasts at most {MaxExtra} steps longer"; return null; }
                i++;
            }
            else
            {
                break;
            }
        }

        return new DrumStep(s[start..i], c, strength, nudge, roll, chance, extra, rollStep);
    }

    /// <summary>Whether a hit with a chance plays: the one keep-or-drop rule (<see cref="NoteRandom.ChanceHit"/>) on the key of the voice and the step
    /// counted from the start of the song. The key is <see cref="VoiceKey"/>.</summary>
    /// <param name="voiceKey">The key of the voice.</param>
    /// <param name="songStep">The step counted from the first step of the song (0).</param>
    /// <param name="percent">The chance in percent (1 to 100).</param>
    /// <returns>True when it plays.</returns>
    public static bool Plays(ulong voiceKey, long songStep, int percent) =>
        NoteRandom.ChanceHit(voiceKey, "chance.note", "step:" + songStep.ToString(CultureInfo.InvariantCulture), percent, 100);

    /// <summary>The key of the chances of one voice: from the block's <c>seed</c> when it writes one (the same key as <c>seed=N</c> in a note pipeline),
    /// else from the block's own seed; one fork per voice, so two voices on one step decide apart.</summary>
    /// <param name="seed">The block's <c>seed</c> parameter, or null.</param>
    /// <param name="blockSeed">The seed the build gives the block.</param>
    /// <param name="voice">The voice.</param>
    /// <returns>The key.</returns>
    public static ulong VoiceKey(long? seed, ulong blockSeed, string voice) =>
        NoteRandom.Fork(seed is long n ? NoteRandom.Explicit(n) : NoteRandom.Hash64("drums", NoteRandom.Hex(blockSeed)), voice);

    /// <summary>The nudge of a drums block in hundredths of a percent of a step: 10 % when it is not written, 0 to 50 %.</summary>
    /// <param name="text">The text of the parameter.</param>
    /// <returns>The nudge.</returns>
    public static int Nudge(string text) => Math.Clamp(Decibels.Hundredths(text ?? string.Empty, 1000), 0, 5000);

    /// <summary>The seed parameter of a drums block, or null when it writes none.</summary>
    /// <param name="text">The text of the parameter.</param>
    /// <returns>The seed.</returns>
    public static long? Seed(string text) =>
        long.TryParse((text ?? string.Empty).Trim().Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : null;

    /// <summary>How far a nudged step moves, in the unit of the step (frames): units (-2 to 2) times the nudge, rounded toward zero.</summary>
    /// <param name="step">The length of a step.</param>
    /// <param name="units">The nudge of the step (-2 to 2).</param>
    /// <param name="nudge">The nudge of the block in hundredths of a percent of a step.</param>
    /// <returns>The offset.</returns>
    public static int NudgeOffset(int step, int units, int nudge) => units == 0 ? 0 : (int)((long)step * nudge * units / 10000);

    /// <summary>
    /// Writes a grid an editor changed back as text: <paramref name="cells"/>[i] is the level character the editor shows and may have changed; a cell that still
    /// shows the level of its original step keeps the original text (<c>x?30%</c> stays <c>x?30%</c>), a changed cell is written as the new character. So editing one
    /// step never drops or normalises another. JavaScript twin: <c>mergeGrid</c> in web/lib/drum-grid.mjs; the shared vectors are spec-tests/drum-grid/edits.json.
    /// </summary>
    /// <param name="cells">The level characters, one per step.</param>
    /// <param name="tokens">The texts of the original steps (index i), or null.</param>
    /// <param name="version">The AMPLE version of the song: from <see cref="StrengthSince"/> on, a step that starts with a digit right after x X o f is written as x and the digit
    /// (<c>x7</c>, the same level), so that it stays a step of its own.</param>
    /// <returns>The grid text.</returns>
    public static string Merge(string cells, IReadOnlyList<string>? tokens, int version = AmpleVersions.Current)
    {
        ArgumentNullException.ThrowIfNull(cells);
        System.Text.StringBuilder sb = new();
        for (int i = 0; i < cells.Length; i++)
        {
            string? token = tokens is not null && i < tokens.Count ? tokens[i] : null;
            DrumStep? original = string.IsNullOrEmpty(token) ? null : ParseLenient(token, version)[0];
            string piece = original is not null && original.Text == token && original.Level == cells[i] ? token! : cells[i].ToString();
            if (version >= StrengthSince && sb.Length > 0 && sb[^1] is 'x' or 'X' or 'o' or 'f' && char.IsAsciiDigit(piece[0])) sb.Append('x');
            sb.Append(piece);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Writes the grids of a <c>pattern</c> or <c>patterns</c> value of an AMPLE 1 song for AMPLE 2, with the same steps and the same levels: a digit right after
    /// x, X, o or f was a step of its own and becomes x and the digit (<c>x7</c> becomes <c>xx7</c>; <c>x7</c> in AMPLE 2 has the level of the digit 7). Everything else stays as it is.
    /// JavaScript twin: <c>upgradeGrids</c> in web/lib/drum-grid.mjs.
    /// </summary>
    /// <param name="value">The value as written (voice grids, a named pattern, or named patterns).</param>
    /// <returns>The value for AMPLE 2.</returns>
    public static string UpgradeGrids(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return LaneGrid().Replace(value, m => m.Groups["voice"].Value + ":" + UpgradeSteps(m.Groups["grid"].Value));
    }

    /// <summary>
    /// Writes the grids of a voice line (<c>hat = grid("x7..")</c>) of an AMPLE 1 song for AMPLE 2, as <see cref="UpgradeGrids"/> does for a pattern: only the text
    /// of a <c>grid("...")</c> changes. JavaScript twin: <c>upgradeVoiceLine</c> in web/lib/drum-grid.mjs.
    /// </summary>
    /// <param name="value">The value of the voice line as written.</param>
    /// <returns>The value for AMPLE 2.</returns>
    public static string UpgradeVoiceLine(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return GridCall().Replace(value, m => m.Groups["head"].Value + UpgradeSteps(m.Groups["grid"].Value) + "\"");
    }

    private static string UpgradeSteps(string grid)
    {
        System.Text.StringBuilder sb = new(grid.Length + 4);
        for (int i = 0; i < grid.Length; i++)
        {
            if (i > 0 && char.IsAsciiDigit(grid[i]) && grid[i - 1] is 'x' or 'X' or 'o' or 'f') sb.Append('x');
            sb.Append(grid[i]);
        }

        return sb.ToString();
    }

    // grid("...") in a voice line: the text between the quotes
    [System.Text.RegularExpressions.GeneratedRegex(
        @"(?<head>\bgrid[ \t]*\([ \t]*"")(?<grid>[^""]*)""",
        System.Text.RegularExpressions.RegexOptions.NonBacktracking,
        matchTimeoutMilliseconds: 2000)]
    private static partial System.Text.RegularExpressions.Regex GridCall();

    // a voice and its grid, as the check of the parser finds them (the options after @ are not part of the grid)
    [System.Text.RegularExpressions.GeneratedRegex(
        @"(?<voice>[A-Za-z][\w-]*):(?<grid>[xXo0-9.fr<>?_%+-]+)",
        System.Text.RegularExpressions.RegexOptions.NonBacktracking,
        matchTimeoutMilliseconds: 2000)]
    private static partial System.Text.RegularExpressions.Regex LaneGrid();
}
