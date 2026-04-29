namespace InkboardPdfStudio.Tests;

internal static class TestAssert
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message ?? "Expected condition to be true.");
        }
    }

    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(message ?? $"Expected '{expected}', got '{actual}'.");
        }
    }

    public static void Same(object expected, object actual, string? message = null)
    {
        if (!ReferenceEquals(expected, actual))
        {
            throw new InvalidOperationException(message ?? "Expected both references to point at the same object.");
        }
    }

    public static void NotEmpty<T>(IEnumerable<T> values, string? message = null)
    {
        if (!values.Any())
        {
            throw new InvalidOperationException(message ?? "Expected collection to contain at least one item.");
        }
    }

    public static void Collection<T>(IReadOnlyList<T> values, params Action<T>[] inspectors)
    {
        if (values.Count != inspectors.Length)
        {
            throw new InvalidOperationException($"Expected {inspectors.Length} items, got {values.Count}.");
        }

        for (var index = 0; index < inspectors.Length; index++)
        {
            inspectors[index](values[index]);
        }
    }
}
