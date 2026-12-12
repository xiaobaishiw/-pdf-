using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace InkboardPdfStudio.Converters;

/// <summary>A palette chip represents RGB. Each drawing tool maintains its own opacity.</summary>
public sealed class InkColorMatchConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [Color chip, Color active] &&
        chip.R == active.R && chip.G == active.G && chip.B == active.B;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException("A palette indicator is a one-way binding.");
}
