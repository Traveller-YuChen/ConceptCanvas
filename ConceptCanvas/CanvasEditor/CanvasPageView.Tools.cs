using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private ElementType _tool = ElementType.Concept;
    private enum Placement { Once, Continuous }
    private Placement _placement = Placement.Once;
    private bool IsPlacing { get; set; }
    private int _placementRevision;

    private void ToggleChoices(object sender, RoutedEventArgs e) =>
        ShowChoices(ToolChoices.Visibility != Visibility.Visible);

    private void ShowChoices(bool open)
    {
        ToolChoices.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ArrowRotation.Angle = open ? 180 : 0;
        ToolArrow.ToolTip = open ? "收起添加选项" : "展开添加选项";
    }

    private void ChooseTool(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        if (!button.IsEnabled) return;
        _tool = Enum.Parse<ElementType>((string)button.Tag);
        CurrentIcon.Data = (System.Windows.Media.Geometry)ElementTools.FindResource(_tool + "Icon");
        UpdateTool();
    }

    private void TogglePlacementMode(object sender, RoutedEventArgs e)
    {
        _placement = _placement == Placement.Once ? Placement.Continuous : Placement.Once;
        PlacementLabel.Text = _placement == Placement.Once ? "单次" : "连续";
        PlacementMode.ToolTip = _placement == Placement.Once ? "切换为连续放置" : "切换为单次放置";
        UpdateTool();
    }

    private void ToggleTool(object sender, RoutedEventArgs e)
    {
        if (_drag != null || RelationPanel.IsVisible) return;
        if (!IsPlacing)
        {
            if (_tool == ElementType.Table && !TableTool.IsEnabled)
            {
                TableNotice("请放大到 50% 再添加表格，或选择概念、图片。");
                return;
            }
            FinishEditing();
            Table?.Exit();
            UpdateElementCount();
            Viewport.Focus();
        }
        IsPlacing = !IsPlacing;
        UpdateTool();
    }

    private void UpdateTool()
    {
        _placementRevision++;
        var name = _tool switch { ElementType.Image => "图片", ElementType.Table => "表格", _ => "概念" };
        AddTool.ToolTip = (IsPlacing ? "退出添加" : "添加") + name + " · " + PlacementLabel.Text;
        if (IsPlacing)
        {
            AddTool.SetResourceReference(Control.BorderBrushProperty, "Brush.TabHighlight");
            AddTool.SetResourceReference(Control.BackgroundProperty, "Brush.ButtonHoverBackground");
            Viewport.Cursor = Cursors.Cross;
        }
        else
        {
            AddTool.ClearValue(Control.BorderBrushProperty);
            AddTool.ClearValue(Control.BackgroundProperty);
            Viewport.Cursor = null;
        }
    }

    private void CancelPlacement()
    {
        IsPlacing = false;
        ShowChoices(false);
        UpdateTool();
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
        if (_placement == Placement.Once)
        {
            IsPlacing = false;
            UpdateTool();
        }
    }
}
