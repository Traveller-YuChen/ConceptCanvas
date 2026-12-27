using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private ElementType _tool = ElementType.Concept;
    private enum Placement { Off, Once, Continuous }
    private Placement _placement;
    private Placement _selectedBeforeClick;
    private bool IsPlacing => _placement != Placement.Off;
    private int _placementRevision;

    private void ToolMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount % 2 == 1)
        {
            _selectedBeforeClick = _placement;
            return;
        }

        // The first release already fired Click. Consume the second press so it cannot toggle again.
        e.Handled = true;
        SetPlacement(_selectedBeforeClick == Placement.Continuous ? Placement.Once : Placement.Continuous);
    }

    private void ChooseTool(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        _tool = Enum.Parse<ElementType>((string)button.Tag);
        CurrentIcon.Data = (System.Windows.Media.Geometry)ElementTools.FindResource(_tool + "Icon");
        SetPlacement(IsPlacing ? _placement : Placement.Once);
    }

    private void ToggleTool(object sender, RoutedEventArgs e) =>
        SetPlacement(ToolChoices.Visibility == Visibility.Visible ? Placement.Off : Placement.Once);

    private void SetPlacement(Placement mode)
    {
        if (mode == Placement.Off)
        {
            CancelPlacement();
            return;
        }
        if (_drag != null || RelationPanel.IsVisible) return;
        if (_tool == ElementType.Table && !TableTool.IsEnabled)
        {
            CancelPlacement();
            ToolChoices.Visibility = Visibility.Visible;
            Viewport.Focus();
            TableNotice("请放大到 50% 再添加表格，或选择概念、图片。");
            return;
        }
        FinishEditing();
        Table?.Exit();
        UpdateElementCount();
        _placement = mode;
        _placementRevision++;
        var name = _tool switch { ElementType.Image => "图片", ElementType.Table => "表格", _ => "概念" };
        AddTool.ToolTip = $"当前工具为{name}，单击展开或退出，双击切换单次与连续放置";
        AddTool.SetResourceReference(Control.BorderBrushProperty, "Brush.TabHighlight");
        AddTool.SetResourceReference(Control.BackgroundProperty, "Brush.ButtonHoverBackground");
        PlacementLabel.Text = mode == Placement.Once ? "单次" : "连续";
        PlacementLabel.Visibility = Visibility.Visible;
        ToolChoices.Visibility = Visibility.Visible;
        Viewport.Focus();
        Viewport.Cursor = Cursors.Cross;
    }

    private void CancelPlacement()
    {
        _placement = Placement.Off;
        _placementRevision++;
        ToolChoices.Visibility = Visibility.Collapsed;
        PlacementLabel.Visibility = Visibility.Collapsed;
        AddTool.ClearValue(Control.BorderBrushProperty);
        AddTool.ClearValue(Control.BackgroundProperty);
        Viewport.Cursor = null;
    }

    private async void PlaceTool(Point position)
    {
        if (!IsPlacing) return;
        FinishEditing();
        var center = Camera.Inverse!.Transform(position);
        switch (_tool)
        {
            case ElementType.Concept:
                CreateNode(center);
                break;
            case ElementType.Table:
                PlaceTable(CanvasTable.Blank(), center);
                break;
            case ElementType.Image:
                if (Importing) return;
                var open = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择画布图片", Multiselect = true,
                    Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp"
                };
                if (open.ShowDialog(Window.GetWindow(this)) != true) return;
                int revision = _placementRevision;
                if (!await ImportImagesAsync(open.FileNames, position) || revision != _placementRevision) return;
                break;
        }
        if (_placement == Placement.Once) CancelPlacement();
    }
}
