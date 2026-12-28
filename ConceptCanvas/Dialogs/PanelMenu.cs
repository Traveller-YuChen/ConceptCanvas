using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.Dialogs;

internal static class PanelMenu
{
    internal static ContextMenu Create(FrameworkElement? owner = null)
    {
        var menu = new ContextMenu { PlacementTarget = owner };
        menu.SetResourceReference(FrameworkElement.StyleProperty, "TopBarMenuContextMenuStyle");
        return menu;
    }

    internal static MenuItem Item(string label, bool enabled = true, string shortcut = "", bool check = false)
    {
        var item = new MenuItem { Header = label, IsEnabled = enabled, InputGestureText = shortcut, IsChecked = check };
        item.SetResourceReference(FrameworkElement.StyleProperty, "TopBarMenuItemStyle");
        return item;
    }
}
