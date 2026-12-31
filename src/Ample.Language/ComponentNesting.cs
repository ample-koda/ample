using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A problem with a component that calls another component.</summary>
/// <param name="Component">The component that has the problem.</param>
/// <param name="Code">The diagnostic code.</param>
/// <param name="Message">The message.</param>
/// <param name="Severity">The severity.</param>
public sealed record NestIssue(ComponentDefinition Component, string Code, string Message, Severity Severity = Severity.Error);

/// <summary>
/// A Notes component can call another Notes component like a function: <c>emit koda.notes.tripleNotes(source, copies=2)</c>. The first unnamed argument is the first input, the other inputs and the properties
/// are given by name, what is left out takes the default of the called component. Because the process of a Notes component is a helper, the call is rewritten to the call of that helper before the helper
/// system sees it. Components never call themselves, directly or through each other (A calls B and B calls A is an error), and they are nested at most four deep, like audio components.
/// </summary>
public static class ComponentNesting
{
    /// <summary>The most components that can be nested below the first one.</summary>
    public const int MaxDepth = 4;

    // calls written inside the arguments of calls: as deep as the brackets of an expression may be (MaxNesting of the note parser)
    private const int MaxCallNesting = 64;

    // the names of a circle that a message writes out
    private const int MaxNamed = 32;

    private static readonly Regex NamedArg = new(@"^\s*([A-Za-z_][\w-]*)\s*=(?!=)\s*(.*)$", RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    /// <summary>The Notes components that a component calls (by the names it writes in its process), each with the default version of the family.</summary>
    /// <param name="d">The calling component.</param>
    /// <param name="all">The components that are visible.</param>
    /// <returns>The called components.</returns>
    public static IReadOnlyList<ComponentDefinition> Callees(ComponentDefinition d, IReadOnlyList<ComponentDefinition> all)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(all);
        return Callees(d, all, Families(all));
    }

    private static List<ComponentDefinition> Callees(ComponentDefinition d, IReadOnlyList<ComponentDefinition> all, Dictionary<string, ComponentDefinition> byName)
    {
        if (byName.Count == 0) return [];
        List<ComponentDefinition> found = [];
        foreach (Match m in Calls(Mask(string.Join('\n', d.ProcessBody)), byName))
        {
            ComponentDefinition target = PickVersion(m, byName, all, d, null);
            if (!found.Contains(target)) found.Add(target);
        }

        return found;
    }

    /// <summary>Finds the components that call each other in a circle (or themselves) and the chains that are nested too deep.</summary>
    /// <param name="all">The components that are visible.</param>
    /// <returns>The problems, one per component that has one.</returns>
    public static IReadOnlyList<NestIssue> Analyze(IReadOnlyList<ComponentDefinition> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        // the same list is asked again for every component that has a call: read it once
        return Analyses.GetValue(all, list => Read(list)).Issues;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<ComponentDefinition>, Analysis> Analyses = [];

    // what a list of components says: who calls whom, and the problems with it
    private sealed record Analysis(Dictionary<ComponentDefinition, IReadOnlyList<ComponentDefinition>> Graph, IReadOnlyList<NestIssue> Issues)
    {
        /// <summary>Gets the names of the components that stand in a circle.</summary>
        public HashSet<string> InCircles { get; } = [.. Issues.Where(i => i.Code == "AMP2247").Select(i => i.Component.Name)];

        /// <summary>Gets who calls a component.</summary>
        public ILookup<ComponentDefinition, ComponentDefinition> Callers { get; } =
            Graph.SelectMany(g => g.Value, (g, callee) => (Caller: g.Key, Callee: callee)).ToLookup(c => c.Callee, c => c.Caller);
    }

    private static Analysis Read(IReadOnlyList<ComponentDefinition> all)
    {
        List<NestIssue> issues = [];
        Dictionary<string, ComponentDefinition> byName = Families(all);
        Dictionary<ComponentDefinition, IReadOnlyList<ComponentDefinition>> graph = new(ReferenceEqualityComparer.Instance);
        foreach (ComponentDefinition d in all.Where(c => !c.IsAudio && c.ProcessLine >= 0)) graph[d] = Callees(d, all, byName);
        HashSet<ComponentDefinition> reported = new(ReferenceEqualityComparer.Instance);
        // a walk looks at every call once, so a circle through a component it had finished can stay unseen: walk again without the reported ones until none is found.
        // What is left has no circle, which is what the rewriting of the calls relies on.
        while (Circles(graph, issues, reported))
        {
        }

        HashSet<string> several = SeveralVersions(all);
        foreach (ComponentDefinition d in graph.Keys) issues.AddRange(Unpinned(d, several, byName));
        Dictionary<ComponentDefinition, int> depths = Depths(graph, reported);
        foreach (ComponentDefinition d in graph.Keys.Where(k => !reported.Contains(k)))
        {
            int depth = depths[d];
            if (depth > MaxDepth) issues.Add(new NestIssue(d, "AMP2233", $"{d.Name} calls components that are nested {depth} deep: components are nested at most four deep and never call themselves."));
        }

        return new Analysis(graph, issues);
    }

    /// <summary>The process of a component with every call of another Notes component written as the call of its helper.</summary>
    /// <param name="d">The component.</param>
    /// <param name="all">The components that are visible.</param>
    /// <param name="issues">Receives the problems with the calls (an unknown argument, a missing input), or null.</param>
    /// <returns>The lines of the process.</returns>
    public static IReadOnlyList<string> Rewrite(ComponentDefinition d, IReadOnlyList<ComponentDefinition> all, List<NestIssue>? issues = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(all);
        Dictionary<string, ComponentDefinition> byName = Families(all);
        if (byName.Count == 0) return d.ProcessBody;
        string text = string.Join('\n', d.ProcessBody);
        string masked = Mask(text);
        if (issues is not null)
        {
            // a call that looks like a component (a dotted name) and is none of the visible ones: say so instead of leaving a syntax error
            foreach (Match unknown in DottedCall.Matches(masked).Cast<Match>().Where(u => !byName.ContainsKey(u.Groups[1].Value)))
                issues.Add(new NestIssue(d, "AMP2248", $"{unknown.Groups[1].Value} is not a component that can be called here: is its file imported? The components in sight: {string.Join(", ", byName.Keys.Order(StringComparer.Ordinal).Take(8))}."));
        }

        if (!Calls(masked, byName).Any()) return d.ProcessBody;
        HashSet<ComponentDefinition> circle = InCircle(d, all);
        string rewritten = RewriteText(text, d, all, byName, circle, issues, 0);
        return [.. rewritten.Split('\n')];
    }

    /// <summary>Replaces the matches of a pattern in the code of a text (not in its strings and comments) with what a map gives for the matched text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="map">Gives the replacement for a matched text.</param>
    /// <returns>The text with the replacements.</returns>
    internal static string ReplaceInCode(string text, Regex pattern, Func<string, string> map)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(map);
        StringBuilder sb = new();
        int pos = 0;
        foreach (Match m in pattern.Matches(Mask(text)).Cast<Match>())
        {
            sb.Append(text, pos, m.Index - pos).Append(map(text.Substring(m.Index, m.Length)));
            pos = m.Index + m.Length;
        }

        return sb.Append(text, pos, text.Length - pos).ToString();
    }

    private static readonly Regex DottedCall = new(@"(?<![\w.\-])([A-Za-z_][\w-]*(?:\.[A-Za-z_][\w-]*)+)(?:@[0-9^~][\w.\-]*)?\s*\(", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>The same text with every character of a string and of a comment (<c>#</c> to the end of the line) replaced by a space, so that brackets and names in them are not read as code.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The masked text, of the same length.</returns>
    internal static string Mask(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        char[] masked = text.ToCharArray();
        bool quote = false, comment = false;
        for (int i = 0; i < masked.Length; i++)
        {
            char c = masked[i];
            if (c == '\n') { comment = false; continue; }
            if (comment) { masked[i] = ' '; continue; }
            if (quote)
            {
                int at = i;
                if (Quotes.Escape(masked, ref i, quoted: true)) { masked[at] = ' '; masked[i] = ' '; }
                else if (c == '"') quote = false;
                else masked[i] = ' ';
                continue;
            }

            // quotes-ok: the rule is asked a few lines above, where the text is walked
            if (c == '"') quote = true;
            else if (c == '#') { comment = true; masked[i] = ' '; }
        }

        return new string(masked);
    }

    private static string RewriteText(
        string text, ComponentDefinition owner, IReadOnlyList<ComponentDefinition> all,
        Dictionary<string, ComponentDefinition> byName, HashSet<ComponentDefinition> circle, List<NestIssue>? issues, int depth)
    {
        // calls inside calls deeper than an expression may be: left as they are, the parser of the process then says that it is nested too deeply
        if (depth > MaxCallNesting) return text;
        StringBuilder sb = new();
        string masked = Mask(text);
        int pos = 0;
        while (true)
        {
            EvaluationAllowance.Read(1 + ((text.Length + sb.Length) / 256));
            Match? m = Calls(masked, byName, pos).FirstOrDefault();
            if (m is null)
            {
                sb.Append(text, pos, text.Length - pos);
                break;
            }

            int open = m.Index + m.Length - 1;
            int close = CloseOf(masked, open);
            if (close < 0)
            {
                // a bracket that never closes: leave this one as it is and go on after it, so later calls are still read
                sb.Append(text, pos, m.Index + m.Length - pos);
                pos = m.Index + m.Length;
                continue;
            }

            sb.Append(text, pos, m.Index - pos);
            ComponentDefinition callee = PickVersion(m, byName, all, owner, issues);
            List<string> args = [.. SplitArgs(masked[(open + 1)..close]).Select(r => RewriteText(text[(open + 1 + r.Start)..(open + 1 + r.End)], owner, all, byName, circle, issues, depth + 1))];
            int original = text[m.Index..(close + 1)].Count(c => c == '\n');
            if (m.Groups["pipe"].Success)
            {
                // x |> name(args): what is before the pipe is the first input
                string soFar = sb.ToString();
                int start = ReceiverStart(Mask(soFar));
                string taken = soFar[start..];
                sb.Length = start;
                args.Insert(0, taken.Trim());
                original += taken.Count(c => c == '\n') - taken.Trim().Count(c => c == '\n');
            }

            string replaced = circle.Contains(callee) ? "emptyNotes()" : Call(callee, args, owner, issues);
            int now = replaced.Count(c => c == '\n');
            sb.Append(replaced);
            if (original > now) sb.Append('\n', original - now);
            pos = close + 1;
        }

        return sb.ToString();
    }

    private static string Call(ComponentDefinition callee, List<string> args, ComponentDefinition owner, List<NestIssue>? issues)
    {
        Dictionary<string, string> named = new(StringComparer.Ordinal);
        List<string> positional = [];
        foreach (string arg in args)
        {
            Match nm = NamedArg.Match(arg);
            if (!nm.Success) positional.Add(arg.Trim());
            else if (callee.Inputs.Any(i => i.Name == nm.Groups[1].Value) || callee.Properties.Any(p => p.Name == nm.Groups[1].Value)) named[nm.Groups[1].Value] = nm.Groups[2].Value.Trim();
            else issues?.Add(new NestIssue(owner, "AMP2248", $"{callee.Name} has no input or property \"{nm.Groups[1].Value}\". It has: {string.Join(", ", callee.Inputs.Select(i => i.Name).Concat(callee.Properties.Select(p => p.Name)))}."));
        }

        List<string> given = [];
        int next = 0;
        foreach (ComponentPort input in callee.Inputs)
        {
            string? value = named.GetValueOrDefault(input.Name);
            if (value is null && next < positional.Count) value = positional[next++];
            bool has = value is not null;
            if (value is null)
            {
                if (input.Fallback is not null) value = Default(callee.Property(input.Fallback));
                else if (input.Optional) value = "emptyNotes()";
                else
                {
                    issues?.Add(new NestIssue(owner, "AMP2248", $"{callee.Name} needs the input \"{input.Name}\": {callee.Name}({input.Name}, ...)."));
                    value = "emptyNotes()";
                }
            }

            given.Add(value);
            if (input.Optional || input.Fallback is not null) given.Add(has ? "true" : "false");
        }

        if (next < positional.Count) issues?.Add(new NestIssue(owner, "AMP2248", $"{callee.Name} has {callee.Inputs.Count} input{(callee.Inputs.Count == 1 ? string.Empty : "s")}: the other values are given by name (property=value)."));
        foreach (ComponentProperty p in callee.Properties) given.Add(named.TryGetValue(p.Name, out string? v) ? v : Default(p));
        return callee.HelperName + "(" + string.Join(", ", given) + ")";
    }

    private static string Default(ComponentProperty? p)
    {
        string text = (p?.Default ?? string.Empty).Trim();
        if (p is not null && p.Type.TrimEnd('?') == "Notes")
        {
            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1].Trim();
            return text.Length == 0 ? "emptyNotes()" : text;
        }

        return text.Length == 0 ? "0" : text;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<ComponentDefinition>, Dictionary<string, ComponentDefinition>> Names = [];

    // asked for every component of the list and for every text that calls one: read once, like the analysis
    private static Dictionary<string, ComponentDefinition> Families(IReadOnlyList<ComponentDefinition> all) => Names.GetValue(all, list => ReadFamilies(list));

    private static Dictionary<string, ComponentDefinition> ReadFamilies(IReadOnlyList<ComponentDefinition> all)
    {
        Dictionary<string, ComponentDefinition> byName = new(StringComparer.Ordinal);
        foreach (IGrouping<string, ComponentDefinition> family in all.Where(c => !c.IsAudio && c.Name.Length > 0).GroupBy(c => c.Name, StringComparer.Ordinal))
        {
            ComponentDefinition? pick = ComponentVersions.Default(family);
            if (pick is not null) byName[family.Key] = pick;
        }

        // a file that imports with an alias writes the declared name once the registry has read it; a song writes the exported name: both find the component
        foreach (IGrouping<string, ComponentDefinition> family in all.Where(c => !c.IsAudio && c.DeclaredName.Length > 0 && c.DeclaredName != c.Name).GroupBy(c => c.DeclaredName, StringComparer.Ordinal))
        {
            ComponentDefinition? pick = ComponentVersions.Default(family);
            if (pick is not null) byName.TryAdd(family.Key, pick);
        }

        return byName;
    }

    /// <summary>The component a call means: the default version of its family, or the one that a pin (<c>name@1.2(...)</c>) asks for.</summary>
    private static ComponentDefinition PickVersion(Match call, Dictionary<string, ComponentDefinition> byName, IReadOnlyList<ComponentDefinition> all, ComponentDefinition owner, List<NestIssue>? issues)
    {
        string name = call.Groups["name"].Value;
        ComponentDefinition fallback = byName[name];
        if (!call.Groups["ver"].Success) return fallback;
        string pin = call.Groups["ver"].Value;
        if (!VersionRequest.TryParse(pin, out VersionRequest request))
        {
            issues?.Add(new NestIssue(owner, "AMP2248", $"\"{pin}\" is not a version request for {name} (1.8, 1.8.0, ^1.2 or ~1.2)."));
            return fallback;
        }

        List<ComponentDefinition> family = [.. all.Where(c => !c.IsAudio && (c.Name == name || c.DeclaredName == name))];
        ComponentDefinition? pick = ComponentVersions.Pick(family, request);
        if (pick is null) issues?.Add(new NestIssue(owner, "AMP2248", $"No version of {name} matches @{request}. Versions: {string.Join(", ", family.Select(f => f.Version.ToString()).Order(StringComparer.Ordinal))}."));
        return pick ?? fallback;
    }

    // the names (as written, or as declared) that have more than one version
    private static HashSet<string> SeveralVersions(IReadOnlyList<ComponentDefinition> all)
    {
        Dictionary<string, string> first = new(StringComparer.Ordinal);
        HashSet<string> several = new(StringComparer.Ordinal);
        foreach (ComponentDefinition c in all.Where(c => !c.IsAudio))
        {
            string version = c.Version.ToString();
            foreach (string name in new[] { c.Name, c.DeclaredName })
                if (!first.TryAdd(name, version) && first[name] != version) several.Add(name);
        }

        return several;
    }

    /// <summary>The calls of a component that name no version while their family has more than one: a newer version that becomes the default changes what the caller makes.</summary>
    private static List<NestIssue> Unpinned(ComponentDefinition d, HashSet<string> several, Dictionary<string, ComponentDefinition> byName)
    {
        List<NestIssue> issues = [];
        if (d.Seal is not null || byName.Count == 0) return issues;
        foreach (Match m in Calls(Mask(string.Join('\n', d.ProcessBody)), byName).Where(x => !x.Groups["ver"].Success))
        {
            string name = m.Groups["name"].Value;
            if (several.Contains(name))
                issues.Add(new NestIssue(d, "AMP2249", $"{d.Name} calls {name} without a version while {name} has more than one: the default version ({byName[name].Version}) is used, and another default later changes what this component makes. Write {name}@{byName[name].Version}(...) to keep it.", Severity.Info));
        }

        return issues;
    }

    // a call by any name; whether the name is a component is looked up. A pattern with every name in it has to try them all at every place, for every component
    // (atomic groups: a long word that is no call is given up at once)
    private static readonly Regex CallShape = new(
        @"(?<pipe>\|>\s*)?(?<![\w.\-])(?<name>(?>[\w.\-]+))(?:@(?<ver>[0-9^~](?>[\w.\-]*)))?\s*\(", RegexOptions.None, TimeSpan.FromSeconds(1));

    private static IEnumerable<Match> Calls(string masked, Dictionary<string, ComponentDefinition> byName, int from = 0)
    {
        for (Match m = CallShape.Match(masked, from); m.Success; m = m.NextMatch())
        {
            EvaluationAllowance.Read();
            if (byName.ContainsKey(m.Groups["name"].Value)) yield return m;
        }
    }

    private static readonly Regex Starts = new(@"(\bemit\s+|\blet\s+[A-Za-z_][\w-]*\s*=(?!=)\s*)", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>Where the value that a pipe step receives starts in the text so far: after the last unmatched opening bracket or comma, or after the last <c>emit</c> or <c>let x =</c>.</summary>
    private static int ReceiverStart(string soFar)
    {
        int depth = 0, boundary = 0;
        bool quote = false;
        for (int i = soFar.Length - 1; i >= 0 && boundary == 0; i--)
        {
            char c = soFar[i];
            // quotes-ok: the note language has no escape: a text ends at the next quote
            if (c == '"') quote = !quote;
            else if (quote) continue;
            else if (c is ')' or ']' or '}') depth++;
            else if (c is '(' or '[' or '{')
            {
                if (depth == 0) boundary = i + 1;
                else depth--;
            }
            else if (c == ',' && depth == 0) boundary = i + 1;
        }

        int start = boundary;
        foreach (Match keyword in Starts.Matches(soFar[boundary..]).Cast<Match>()) start = boundary + keyword.Index + keyword.Length;
        return start;
    }

    /// <summary>The text of a call of a component (<c>helper(args)</c>), for the places that build one from a call they read themselves.</summary>
    /// <param name="callee">The called component.</param>
    /// <param name="args">The arguments as written (the first unnamed one is the first input).</param>
    /// <param name="owner">The component that calls, for the messages.</param>
    /// <param name="issues">Receives the problems, or null.</param>
    /// <returns>The call of the helper.</returns>
    public static string CallText(ComponentDefinition callee, IReadOnlyList<string> args, ComponentDefinition owner, List<NestIssue>? issues = null)
    {
        ArgumentNullException.ThrowIfNull(callee);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(owner);
        return Call(callee, [.. args], owner, issues);
    }

    private static int CloseOf(string text, int open)
    {
        int depth = 0;
        bool quote = false;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            // quotes-ok: the note language has no escape: a text ends at the next quote
            if (c == '"') quote = !quote;
            else if (!quote)
            {
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}' && --depth == 0) return i;
            }
        }

        return -1;
    }

    private static List<(int Start, int End)> SplitArgs(string inner)
    {
        List<(int Start, int End)> args = [];
        int depth = 0, start = 0;
        bool quote = false;
        for (int i = 0; i < inner.Length; i++)
        {
            char c = inner[i];
            // quotes-ok: the note language has no escape: a text ends at the next quote
            if (c == '"') quote = !quote;
            else if (!quote)
            {
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}') depth--;
                else if (c == ',' && depth == 0)
                {
                    args.Add((start, i));
                    start = i + 1;
                }
            }
        }

        if (inner[start..].Trim().Length > 0) args.Add((start, inner.Length));
        return args;
    }

    // one walk over the calls, every component once: a call of a component that is still being walked closes a circle. Says whether it reported one.
    private static bool Circles(Dictionary<ComponentDefinition, IReadOnlyList<ComponentDefinition>> graph, List<NestIssue> issues, HashSet<ComponentDefinition> reported)
    {
        int before = reported.Count;
        HashSet<ComponentDefinition> gone = new(reported, ReferenceEqualityComparer.Instance);
        Dictionary<ComponentDefinition, int> place = new(ReferenceEqualityComparer.Instance);   // where a component stands on the path, or -1 when it is finished
        foreach (ComponentDefinition start in graph.Keys.Where(k => !gone.Contains(k)))
        {
            if (place.ContainsKey(start)) continue;
            List<(ComponentDefinition Node, int Next)> path = [(start, 0)];
            place[start] = 0;
            while (path.Count > 0)
            {
                EvaluationAllowance.Read();
                (ComponentDefinition node, int next) = path[^1];
                if (next >= graph[node].Count)
                {
                    place[node] = -1;
                    path.RemoveAt(path.Count - 1);
                    continue;
                }

                path[^1] = (node, next + 1);
                ComponentDefinition callee = graph[node][next];
                if (gone.Contains(callee) || !graph.ContainsKey(callee)) continue;
                if (!place.TryGetValue(callee, out int at))
                {
                    place[callee] = path.Count;
                    path.Add((callee, 0));
                }
                else if (at >= 0)
                {
                    Report([.. path.Skip(at).Select(p => p.Node)], issues, reported);
                }
            }
        }

        return reported.Count > before;
    }

    private static void Report(List<ComponentDefinition> circle, List<NestIssue> issues, HashSet<ComponentDefinition> reported)
    {
        EvaluationAllowance.Read(circle.Count);
        if (circle.Any(reported.Contains)) return;
        // a circle of hundreds is not written out for each of its components
        IEnumerable<string> names = circle.Count <= MaxNamed
            ? circle.Append(circle[0]).Select(c => c.Name)
            : [.. circle.Take(MaxNamed).Select(c => c.Name), $"... ({circle.Count} components)", circle[0].Name];
        string way = string.Join(" -> ", names);
        string text = circle.Count == 1
            ? $"{circle[0].Name} calls itself ({way}): a component never calls itself."
            : circle.Count == 2
                ? $"{circle[0].Name} calls {circle[1].Name} and {circle[1].Name} calls {circle[0].Name} ({way}): components never call each other in a circle."
                : $"These components call each other in a circle: {way}. A component never calls itself, directly or through other components.";
        foreach (ComponentDefinition c in circle)
        {
            reported.Add(c);
            issues.Add(new NestIssue(c, "AMP2247", text));
        }
    }

    // how deep the calls below every component go, each worked out once from the ones it calls (issue 3295); a component in a circle has no depth and counts as one that calls nothing
    private static Dictionary<ComponentDefinition, int> Depths(Dictionary<ComponentDefinition, IReadOnlyList<ComponentDefinition>> graph, HashSet<ComponentDefinition> circles)
    {
        Dictionary<ComponentDefinition, int> depths = new(ReferenceEqualityComparer.Instance);
        IReadOnlyList<ComponentDefinition> Below(ComponentDefinition d) => !circles.Contains(d) && graph.TryGetValue(d, out IReadOnlyList<ComponentDefinition>? calls) ? calls : [];
        foreach (ComponentDefinition start in graph.Keys)
        {
            Stack<(ComponentDefinition Node, bool Ready)> pending = new([(start, false)]);
            while (pending.Count > 0)
            {
                EvaluationAllowance.Read();
                (ComponentDefinition node, bool ready) = pending.Pop();
                if (depths.ContainsKey(node)) continue;
                IReadOnlyList<ComponentDefinition> calls = Below(node);
                if (ready || calls.Count == 0)
                {
                    depths[node] = calls.Count == 0 ? 0 : 1 + calls.Max(c => depths[c]);
                    continue;
                }

                pending.Push((node, true));
                foreach (ComponentDefinition next in calls.Where(c => !depths.ContainsKey(c))) pending.Push((next, false));
            }
        }

        return depths;
    }

    /// <summary>The components that stand in a circle with a component, calls to which are left out of its helper (the circle is reported, not run).</summary>
    private static HashSet<ComponentDefinition> InCircle(ComponentDefinition d, IReadOnlyList<ComponentDefinition> all)
    {
        Analysis analysis = Analyses.GetValue(all, list => Read(list));
        HashSet<ComponentDefinition> circle = [];
        if (!analysis.InCircles.Contains(d.Name)) return circle;
        // everything that comes back to d, or to another version of it, through its calls
        HashSet<ComponentDefinition> back = new(ReferenceEqualityComparer.Instance);
        Stack<ComponentDefinition> pending = new(all.Where(c => c.Name == d.Name));
        while (pending.Count > 0)
        {
            ComponentDefinition at = pending.Pop();
            EvaluationAllowance.Read();
            if (!back.Add(at)) continue;
            foreach (ComponentDefinition caller in analysis.Callers[at]) pending.Push(caller);
        }

        circle.UnionWith(Callees(d, all).Where(back.Contains));
        return circle;
    }
}
