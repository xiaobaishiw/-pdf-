using System.Globalization;
using System.Windows.Data;
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Converters;

public sealed class RibbonTabSelectionConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not EditorRibbonTab selectedTab || parameter is not EditorRibbonTab targetTab)
        {
            return false;
        }

        return selectedTab == targetTab;
    }

    public object? ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true && parameter is EditorRibbonTab targetTab)
        {
            return targetTab;
        }

        return Binding.DoNothing;
    }
}
