namespace Ample.Core.Abstractions;

/// <summary>Represents an AMPLE runtime failure with a stable diagnostic code.</summary>
public sealed class AmpleException : Exception
{
    /// <summary>Initializes a new runtime failure.</summary>
    public AmpleException(string diagnosticCode, string message)
        : base(message)
    {
        if (!IsRuntimeCode(diagnosticCode))
        {
            // the code and the message go along, so a wrong code does not hide the failure behind it
            throw new ArgumentException($"Runtime diagnostic codes must use the AMP5xxx form ({diagnosticCode}: {message}).", nameof(diagnosticCode));
        }

        DiagnosticCode = diagnosticCode;
    }

    /// <summary>Initializes a new runtime failure that wraps the exception behind it.</summary>
    public AmpleException(string diagnosticCode, string message, Exception inner)
        : this(diagnosticCode, message)
    {
        InnerExceptionValue = inner;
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

    /// <summary>Gets the exception behind this failure, if any.</summary>
    public Exception? InnerExceptionValue { get; }

    /// <summary>Gets the stable AMP5xxx runtime diagnostic code.</summary>
    public string DiagnosticCode { get; }
}
