using System.Globalization;
using System.Runtime.ExceptionServices;

namespace Ample.Language;

public static partial class NotePipeline
{
    /// <summary>
    /// Runs a NoteLang evaluation on a thread with a fixed stack, so a song that is inside its limits gives the same result on
    /// every OS and on every calling thread (a Linux main thread has 8 MB, Windows and thread-pool threads usually 1 MB).
    /// </summary>
    internal static class EvaluationStack
    {
        /// <summary>
        /// The stack of the evaluation thread. Why this number: the worst legal song nests expressions as deep as the parser
        /// allows (MaxNesting 64 levels; a parenthesis in an arithmetic expression counts for two, so 29 nested "(1 + x)" is the
        /// deepest the parser accepts inside a helper)
        /// inside a helper that recurses as deep as limits.stack-depth can be raised (Caps.StackDepth 256, so 255 nested calls).
        /// Measured on Linux x64 (Release, 2026-12-15) by binary search for the smallest passing stack: that shape needs 4.2 MB
        /// (about 16 KB per helper level at 29 nested parentheses, 2.3 KB per level without nesting), so about 0.4 KB per
        /// parenthesis per level.
        /// 32 MB is about 8 times that, which also covers the larger frames of a Debug build or another JIT; the memory is only
        /// reserved, a thread touches just the pages it uses.
        /// </summary>
        internal const int Bytes = 32 * 1024 * 1024;

        [ThreadStatic]
        private static bool onEvaluationThread;

        [ThreadStatic]
        private static int bytesForTests;

        /// <summary>
        /// Makes the evaluations that start on this thread use a smaller stack, to prove that the real-stack guard turns an
        /// overflow into the stack-depth error.
        /// </summary>
        /// <param name="bytes">The stack size of the evaluation thread.</param>
        /// <returns>A handle that puts the normal size back.</returns>
        internal static IDisposable UseBytesForTests(int bytes)
        {
            bytesForTests = bytes;
            return new Reset();
        }

        private sealed class Reset : IDisposable
        {
            public void Dispose() => bytesForTests = 0;
        }

        /// <summary>
        /// Runs the work on the evaluation thread (or directly, when this already is that thread) and gives its result; an
        /// exception reaches the caller as the same exception.
        /// </summary>
        /// <typeparam name="T">The result.</typeparam>
        /// <param name="work">The evaluation.</param>
        /// <returns>What the work gives.</returns>
        internal static T Run<T>(Func<T> work)
        {
            if (onEvaluationThread) return work();
            EvaluationAllowance? allowance = EvaluationAllowance.Current;   // what the host gives the whole task counts on this thread too
            SyntaxFeatures? features = SyntaxGate.IsScoped ? SyntaxGate.Enabled : null;   // a chain of clips is parsed there too
            T result = default!;
            ExceptionDispatchInfo? failure = null;
            CultureInfo culture = CultureInfo.CurrentCulture, uiCulture = CultureInfo.CurrentUICulture;
            Thread thread = new(
                () =>
                {
                    onEvaluationThread = true;
                    using IDisposable? inForce = allowance?.Use();
                    using IDisposable? gate = features is { } on ? SyntaxGate.Use(on) : null;
                    try
                    {
                        result = work();
                    }
                    catch (Exception e)
                    {
                        failure = ExceptionDispatchInfo.Capture(e);
                    }
                },
                bytesForTests > 0 ? bytesForTests : Bytes)
            {
                IsBackground = true,
                CurrentCulture = culture,
                CurrentUICulture = uiCulture,
            };
            thread.Start();
            thread.Join();
            failure?.Throw();
            return result;
        }
    }
}
