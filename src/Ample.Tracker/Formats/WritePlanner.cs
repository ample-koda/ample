namespace Ample.Tracker.Formats;

/// <summary>What a write comes to: the plan, and the file that it speaks of.</summary>
internal sealed class WrittenFile
{
    /// <summary>Makes it.</summary>
    internal WrittenFile(TrackerWritePlan plan, byte[] bytes)
    {
        Plan = plan;
        Bytes = bytes;
    }

    /// <summary>The plan.</summary>
    internal TrackerWritePlan Plan { get; }

    /// <summary>The file; empty when the plan refuses.</summary>
    internal byte[] Bytes { get; }
}

/// <summary>Plans and writes files. Every file is made and read back before anybody gets its plan: what the plan does not name is in the
/// file.</summary>
internal static class WritePlanner
{
    /// <summary>What an export would lose or refuse.</summary>
    internal static TrackerWritePlan Plan(TrackerModule module, TrackerWriteOptions options, CancellationToken token) =>
        Make(module, options, -1, token).Plan;

    /// <summary>The file of a plan that a person has seen.</summary>
    internal static byte[] Write(TrackerModule module, TrackerWriteOptions options, string acceptedPlanId, CancellationToken token)
    {
        WrittenFile made = Make(module, options, -1, token);
        if (made.Plan.Refusals.Count > 0) throw new ArgumentException(made.Plan.Refusals[0].Message);
        if (made.Plan.PlanId != acceptedPlanId) throw new ArgumentException("The accepted plan is not the one of this song and this format: look at its losses again.");
        return made.Bytes;
    }

    /// <summary>The plan and the file.</summary>
    /// <param name="module">The module.</param>
    /// <param name="options">The wanted format.</param>
    /// <param name="spoil">Only for a test of the check: the byte that is changed before the file is read back; -1 for none.</param>
    /// <param name="token">Stops the work.</param>
    internal static WrittenFile Make(TrackerModule module, TrackerWriteOptions options, int spoil, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        LossList losses = new LossList();
        bool auto = options.Flavour == "auto", own = module.Profile.Format == options.Target;
        TrackerModule source = module;
        string flavour = auto ? FlavourRules.Choose(module, options.Target) : options.Flavour;
        if (auto && !own && options.Target == TrackerFormat.Mod)
        {
            // Which notes a MOD needs is known when the samples have their rate.
            TrackerModule tried = FormatConversion.Convert(module, "mod-pc", new LossList(), token);
            flavour = tried.Channels.Length <= 4 && FlavourRules.PaulaNotes(tried) ? "pt" : "multi";
        }

        FlavourRules? rules = FlavourRules.Of(options.Target, flavour);
        if (rules is null)
        {
            losses.Refuse($"{FormatRules.Of(options.Target).Name} has no flavour {flavour}.", TrackerPlace.None);
            return Finish(module, options, flavour, losses, []);
        }

        if (auto && own && options.Sequence == 0 && spoil < 0 && IsUnedited(module, token))
        {
            byte[] kept = module.Original.ToArray();
            return new WrittenFile(new TrackerWritePlan(options.Target, flavour, [], [], kept.Length, PlanId(module, options, flavour, [], true)), kept);
        }

        if (!own) source = FormatConversion.Convert(module, rules.Profile, losses, token);
        FittedModule fitted = TargetFit.Fit(module, source, rules, options.Sequence, losses, token);
        if (losses.Refusals.Count > 0) return Finish(module, options, flavour, losses, []);
        byte[] bytes = options.Target switch
        {
            TrackerFormat.Mod => ModWriter.Write(fitted.Module),
            TrackerFormat.S3m => S3mWriter.Write(fitted.Module, losses, token),
            TrackerFormat.Xm => XmWriter.Write(fitted.Module, fitted.Owned, rules, losses, token),
            _ => ItWriter.Write(fitted.Module, rules, losses, token),
        };
        if (losses.Refusals.Count > 0) return Finish(module, options, flavour, losses, []);
        if (spoil >= 0) bytes[spoil] = (byte)(bytes[spoil] ^ 1);
        TrackerIssue? wrong = Check(fitted.Module, bytes, $"{FormatRules.Of(options.Target).Name} ({flavour})", losses, token);
        return wrong is null ? Finish(module, options, flavour, losses, bytes) : Failed(module, options, flavour, losses, wrong);
    }

    private static TrackerLimits Limits => new TrackerLimits { MaxFileBytes = 1L << 31, MaxSampleBytes = 1L << 31, MaxCells = 1L << 31 };

    // The file that a module came from is the export of a module that nobody changed.
    private static bool IsUnedited(TrackerModule m, CancellationToken token)
    {
        if (m.Original.Length == 0) return false;
        TrackerModule? again = FormatReader.Read(m.Original.ToArray(), Limits, token, null).Module;
        return again is not null && again.Profile.Format == m.Profile.Format && ModuleDifference.Find(m, again).Count == 0;
    }

    // Reads the file back: it has to be the module that was meant.
    private static TrackerIssue? Check(TrackerModule meant, byte[] bytes, string dialect, LossList losses, CancellationToken token)
    {
        TrackerReadResult read = FormatReader.Read(bytes, Limits, token, null);
        if (read.Module is null)
        {
            string why = read.Issues.Count > 0 ? read.Issues[read.Issues.Count - 1].Message : "no reason";
            return new TrackerIssue("AMP7079", TrackerSeverity.Error, $"The written file cannot be read back: {why}", TrackerPlace.None);
        }

        TrackerModule back = read.Module, expected = meant with { MadeWith = back.MadeWith, SavedWith = back.SavedWith };
        if (meant.Profile.Format == TrackerFormat.Mod && back.Profile.Format == TrackerFormat.Mod)
        {
            // A MOD does not name its rules: a reader finds them by its mark and its effects.
            ProfileFit.Tell(meant.Profile, back.Profile, dialect, meant, losses);
            expected = expected with { Profile = back.Profile };
        }

        List<ModuleChange> found = ModuleDifference.Find(expected, back);
        if (found.Count == 0) return null;
        string more = found.Count > 1 ? $" and {found.Count - 1} more" : "";
        return new TrackerIssue("AMP7079", TrackerSeverity.Error, $"The written file is not the song: {found[0].What}{more}. This is an error in AMPLE, and no file is made.", found[0].Place);
    }

    private static WrittenFile Failed(TrackerModule module, TrackerWriteOptions options, string flavour, LossList losses, TrackerIssue wrong)
    {
        List<TrackerLoss> lost = losses.Losses();
        return new WrittenFile(new TrackerWritePlan(options.Target, flavour, lost, [wrong], 0, PlanId(module, options, flavour, lost, false)), []);
    }

    private static WrittenFile Finish(TrackerModule module, TrackerWriteOptions options, string flavour, LossList losses, byte[] bytes)
    {
        List<TrackerLoss> lost = losses.Losses();
        return new WrittenFile(new TrackerWritePlan(options.Target, flavour, lost, losses.Refusals, bytes.Length, PlanId(module, options, flavour, lost, false)), bytes);
    }

    // The same song, format, sequence and losses give the same name, so that a person accepts what is written. Two sequences of one song can
    // lose the same, and the untouched file is another one than a file that is written again.
    private static string PlanId(TrackerModule module, TrackerWriteOptions options, string flavour, List<TrackerLoss> losses, bool untouched)
    {
        string text = $"{ModuleFacts.ContentHash(module)}\n{FormatRules.Of(options.Target).Name}\n{flavour}\n";
        text += $"sequence {Foundations.Num.Text(options.Sequence)}\n{(untouched ? "untouched" : "written")}\n";
        foreach (TrackerLoss l in losses) text += $"{l.What}\n{Foundations.Num.Text(l.Count)}\n{(l.ChangesSound ? "sound" : "")}\n";
        return Hashing.OfText(text).Substring(0, 16);
    }
}
