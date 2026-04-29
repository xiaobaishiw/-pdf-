using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Converters;

public sealed class EditorToolIconConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var assetName = value switch
        {
            string explicitAsset => explicitAsset,
            EditorToolKind.Select => "icon-select.png",
            EditorToolKind.Pen => "icon-pen.png",
            EditorToolKind.Highlighter => "icon-highlighter.png",
            EditorToolKind.Eraser => "icon-eraser.png",
            EditorToolKind.Shape => "icon-shape.png",
            EditorToolKind.Lasso => "icon-lasso.png",
            EditorToolKind.Comment => "icon-comment.png",
            EditorToolKind.Signature => "icon-signatur.png",
            _ => "icon-more.png",
        };

        return new BitmapImage(new Uri($"pack://application:,,,/assets/{assetName}", UriKind.Absolute));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
