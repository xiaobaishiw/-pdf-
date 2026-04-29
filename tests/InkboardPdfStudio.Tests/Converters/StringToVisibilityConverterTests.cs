using System.Globalization;
using System.Windows;
using InkboardPdfStudio.Converters;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Converters;

public static class StringToVisibilityConverterTests
{
    public static void Run()
    {
        Convert_ShouldCollapseEmptyValues();
        Convert_ShouldShowNonEmptyValues();
    }

    private static void Convert_ShouldCollapseEmptyValues()
    {
        var converter = new StringToVisibilityConverter();

        TestAssert.Equal(Visibility.Collapsed, (Visibility)converter.Convert(null!, typeof(Visibility), null!, CultureInfo.InvariantCulture)!);
        TestAssert.Equal(Visibility.Collapsed, (Visibility)converter.Convert(string.Empty, typeof(Visibility), null!, CultureInfo.InvariantCulture)!);
        TestAssert.Equal(Visibility.Collapsed, (Visibility)converter.Convert("   ", typeof(Visibility), null!, CultureInfo.InvariantCulture)!);
    }

    private static void Convert_ShouldShowNonEmptyValues()
    {
        var converter = new StringToVisibilityConverter();

        TestAssert.Equal(Visibility.Visible, (Visibility)converter.Convert("Selected content", typeof(Visibility), null!, CultureInfo.InvariantCulture)!);
    }
}
