using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Xunit;

namespace Sadk.Tests;

/// <summary>
/// <see cref="Assert.True(bool, string)"/> for the loops: the text of <c>$"…"</c> is put together only when the assertion fails.
/// A test that compares every entity of every tick makes millions of them, and with <c>Assert</c> each one is formatted first.
/// </summary>
static class Check
{
    public static void True([DoesNotReturnIf(false)] bool condition, [InterpolatedStringHandlerArgument(nameof(condition))] ref FailureText text)
    {
        if (!condition) Assert.Fail(text.ToString());
    }

    /// <summary>
    /// The text of a failed check; of one that holds nothing is appended, and what stands in its braces is not evaluated.
    /// </summary>
    [InterpolatedStringHandler]
    public ref struct FailureText
    {
        DefaultInterpolatedStringHandler text;

        public FailureText(int literalLength, int formattedCount, bool condition, out bool append)
        {
            append = !condition;
            text = append ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
        }

        public void AppendLiteral(string value) => text.AppendLiteral(value);
        public void AppendFormatted<T>(T value) => text.AppendFormatted(value);
        public void AppendFormatted<T>(T value, string? format) => text.AppendFormatted(value, format);
        public void AppendFormatted<T>(T value, int alignment) => text.AppendFormatted(value, alignment);
        public void AppendFormatted<T>(T value, int alignment, string? format) => text.AppendFormatted(value, alignment, format);
        public override string ToString() => text.ToStringAndClear();
    }
}
