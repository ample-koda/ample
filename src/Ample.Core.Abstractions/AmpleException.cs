namespace Ample.Core.Abstractions;

/// <summary>Represents an AMPLE runtime failure with a stable diagnostic code.</summary>
public sealed class AmpleException : Exception
{
    /// <summary>Initializes a new runtime failure.</summary>
    public AmpleException(string diagnosticCode, string message)
        : base(message)
    {
        DiagnosticCode = Checked(diagnosticCode, message);
    }

    /// <summary>Initializes a new runtime failure that wraps the exception behind it: <see cref="Exception.InnerException"/>, so logs and
    /// crash reports show the cause and its stack trace (#2539).</summary>
    public AmpleException(string diagnosticCode, string message, Exception? inner)
        : base(message, inner)
    {
        DiagnosticCode = Checked(diagnosticCode, message);
    }

    private static string Checked(string diagnosticCode, string message)
    {
        if (!IsRuntimeCode(diagnosticCode))
        {
            // the code and the message go along, so a wrong code does not hide the failure behind it
            throw new ArgumentException($"Runtime diagnostic codes must use the AMP5xxx form ({diagnosticCode}: {message}).", nameof(diagnosticCode));
        }

        return diagnosticCode;
    }

    /// <summary>
    /// The failure a database trigger raised with <c>RAISE(ABORT, 'AMP52xx: text')</c> (a trigger has no other channel than its message), with the
    /// database exception as its cause; null when the message carries no such code. One parser for the takebank, the history and the control store.
    /// </summary>
    /// <param name="database">The exception of the database.</param>
    /// <returns>The failure, or null.</returns>
    public static AmpleException? FromTrigger(Exception database)
    {
        ArgumentNullException.ThrowIfNull(database);
        string text = database.Message;
        int at = text.IndexOf("AMP52", StringComparison.Ordinal);
        if (at < 0 || at + 7 > text.Length || !IsRuntimeCode(text.Substring(at, 7))) return null;
        string rest = text[(at + 7)..];
        string message = rest.StartsWith(": ", StringComparison.Ordinal) ? rest[2..] : rest.TrimStart(':', ' ');
        // checked above, so the fallback is never taken; written this way so RuntimeCodeScanTests can see a runtime code
        return new AmpleException(AmpleException.RuntimeCodeOr(text.Substring(at, 7), "AMP5201"), message, database);
    }

    /// <summary>
    /// The message to show for a failure that may be wrapped (a task's AggregateException, a cause chain): the first AMPLE failure in the chain says
    /// what went wrong in AMPLE's words, else the innermost exception.
    /// </summary>
    /// <param name="failure">The failure.</param>
    /// <returns>The message.</returns>
    public static string MessageOf(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        for (Exception? e = failure; e is not null; e = e is AggregateException { InnerExceptions.Count: 1 } one ? one.InnerExceptions[0] : e.InnerException)
        {
            if (e is AmpleException known) return known.Message;
        }

        return failure.GetBaseException().Message;
    }

    /// <summary>Whether a code is a runtime code (AMP5 and three digits), the only codes this exception takes.</summary>
    /// <param name="code">The code.</param>
    /// <returns>True for a runtime code.</returns>
    public static bool IsRuntimeCode(string code) =>
        code is { Length: 7 } && code.StartsWith("AMP5", StringComparison.Ordinal) && code.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>A code from elsewhere (a server answer, a bake) when it is a runtime code, else the fallback.</summary>
    /// <param name="code">The code that came with the failure.</param>
    /// <param name="fallback">The runtime code to use instead.</param>
    /// <returns>The code to throw with.</returns>
    public static string RuntimeCodeOr(string code, string fallback) => IsRuntimeCode(code) ? code : fallback;

    /// <summary>Gets the exception behind this failure, if any (the same as <see cref="Exception.InnerException"/>).</summary>
    [Obsolete("Use InnerException; the cause is chained there since #2539.")]
    public Exception? InnerExceptionValue => InnerException;

    /// <summary>Gets the stable AMP5xxx runtime diagnostic code.</summary>
    public string DiagnosticCode { get; }
}
