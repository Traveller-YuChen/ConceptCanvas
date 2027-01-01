using System.Windows;

namespace ConceptCanvas.ResourceManagement;

internal readonly record struct ResourceBrowserLayout(double Width, double Inspector, bool HideTree, bool List)
{
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    internal double MaxTreeWidth => Width - Inspector >= 540 && !HideTree ? (Width - Inspector) * .48 : 0;
    internal Visibility Tree => Show(MaxTreeWidth > 0);
    internal Visibility Forward => Show(Width >= 360);
    internal Visibility Refresh => Show(Width >= 290);
    internal Visibility Scale => Show(Width >= 335 && !List);
    internal Visibility Tools => Show(Width >= 210);
    internal Visibility More => Show(Width < 210);
    internal bool SeparateSearch => Width < 305;
}
