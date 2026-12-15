using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>Routed input can originate from a Run, a Paragraph or its FlowDocument.
/// Follow the content tree back to its host before walking visual ancestors.</summary>
internal static class InputTree
{
    internal static DependencyObject? GetParent(DependencyObject node) => node switch
    {
        Visual or Visual3D => VisualTreeHelper.GetParent(node),
        ContentElement content => ContentOperations.GetParent(content) ?? (content as FrameworkContentElement)?.Parent,
        _ => null
    };
}
