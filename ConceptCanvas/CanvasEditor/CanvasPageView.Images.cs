using ConceptCanvas.ResourceManagement;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Point = System.Windows.Point;
using Image = System.Windows.Controls.Image;

namespace ConceptCanvas.CanvasEditor;

internal sealed class ImageElementView : CanvasElementView
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly TextBlock _hint = new() { VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
    internal readonly Border Grip = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Width = 14, Height = 14, Cursor = Cursors.SizeNWSE, Visibility = Visibility.Collapsed,
        BorderBrush = System.Windows.Media.Brushes.White, BorderThickness = new Thickness(1),
        ToolTip = "拖动等比缩放"
    };
    private int _level, _requestedLevel;
    private int _request;
    internal CanvasImage Model => (CanvasImage)Element;
    internal ImageSource? Displayed => _image.Source;

    internal ImageElementView(CanvasImage image) : base(image)
    {
        Width = image.Width;
        Height = image.Height;
        ClipToBounds = true;
        ToolTip = "双击预览 · Ctrl + 滚轮调整图片大小";
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Grip.SetResourceReference(BackgroundProperty, "Brush.TabHighlight");
        Child = new Grid { Children = { _image, _hint, Grip } };
        Loaded += (_, _) => ResourceManager.Shared.Replaced += Replaced;
        Unloaded += (_, _) =>
        {
            ResourceManager.Shared.Replaced -= Replaced;
            Release();
        };
    }

    private void Replaced(Guid id)
    {
        if (id != Model.ResourceId) return;
        Dispatcher.InvokeAsync(() =>
        {
            int level = _requestedLevel;
            Release();
            if (!IsLoaded || level == 0) return;
            _requestedLevel = _level = level;
            _pending = ShowLevelAsync(level, ++_request);
        });
    }

    internal void Release()
    {
        _request++;
        _image.Source = null;
        _requestedLevel = _level = 0;
    }

    private Task _pending = Task.CompletedTask;

    internal Task ShowAsync(double scale)
    {
        int size = ImageCache.Level(Math.Max(Width, Height) * scale);
        if (_level == size) return _pending;
        _requestedLevel = _level = size;
        return _pending = ShowLevelAsync(size, ++_request);
    }

    private async Task ShowLevelAsync(int size, int request)
    {
        if (_image.Source == null) _hint.Text = "载入图片…";
        try
        {
            var bitmap = await ResourceManager.Shared.Cache.GetAsync(Model.ResourceId, size);
            if (request != _request || Parent == null) return;
            _image.Source = bitmap;
            _hint.Text = "";
            ToolTip = "双击预览 · Ctrl + 滚轮调整图片大小";
        }
        catch (Exception error)
        {
            if (request != _request) return;
            _level = 0;
            _hint.Text = _image.Source == null ? "图片不可用" : "";
            ToolTip = error.Message;
        }
    }

    internal void ResizeImage(int delta)
    {
        double current = Math.Max(Width, Height);
        SetLongestSide(current * Math.Pow(1.12, delta / 120.0), true);
    }

    internal void SetLongestSide(double length, bool centered)
    {
        double current = Math.Max(Width, Height);
        double next = Math.Clamp(length, 48, 1024);
        double w = Width >= Height ? next : Width / current * next;
        double h = Height >= Width ? next : Height / current * next;
        if (centered)
        {
            Model.X += (Width - w) / 2;
            Model.Y += (Height - h) / 2;
        }
        Model.Width = Width = w;
        Model.Height = Height = h;
        Place();
    }
}

public partial class CanvasPageView
{
    private readonly DispatcherTimer _refreshImages = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(95) };
    internal bool Importing { get; private set; }

    private bool _resizing;
    private Point _resizeOrigin;
    private Vector _initialSize;

    internal void HandleImageWheel(DependencyObject? source, int delta)
    {
        if (_drag != null || RelationPanel.IsVisible || source == null) return;
        if (source is not Visual || (source != Viewport && !Viewport.IsAncestorOf(source))) return;
        var image = (HitElement(source) ?? _selected) as ImageElementView;
        if (image == null) return;
        var before = Geometry.Read(image.Model);
        image.ResizeImage(delta);
        if (image.Width == before.Width) return;
        RecordGeometry(image.Model, before, wheel: true);
        ImageResized(image);
    }

    internal async Task PreviewImageAsync(ImageElementView photo)
    {
        try
        {
            Guid id = photo.Model.ResourceId;
            var image = await Task.Run(() => ResourceManager.Shared.Store.Find(id));
            if (!IsLoaded || photo.Parent != World || Host is not { } owner) return;
            if (image == null) throw new IOException("找不到原图，请在资源管理器中检查图片。");
            new ImagePreviewWindow([image], image) { Owner = owner }.Show();
        }
        catch (Exception ex)
        {
            ImageStatus.Text = "无法预览 · " + ex.Message;
            ImageStatus.ToolTip = ImageStatus.Text;
            ImageNotice.Visibility = Visibility.Visible;
        }
    }

    private void ImageResized(ImageElementView image)
    {
        // SizeChanged refreshes link endpoints once layout has applied the new bounds.
        image.ToolTip = $"{image.Width:0} × {image.Height:0} · 双击预览 · Ctrl + 滚轮调整大小";
        RefreshImages();
    }

    private void BeginResize(ImageElementView image, Point position)
    {
        StartDrag(MouseButton.Left, position);
        if (_drag == null) return;
        _resizing = true;
        _resizeOrigin = position;
        _initialSize = new Vector(image.Width, image.Height);
        Viewport.Cursor = Cursors.SizeNWSE;
    }

    private void ResizeTo(ImageElementView image, Point position)
    {
        var movement = (position - _resizeOrigin) / Camera.Matrix.M11;
        double factor = 1 + Vector.Multiply(movement, _initialSize) / _initialSize.LengthSquared;
        double previous = image.Width;
        image.SetLongestSide(Math.Max(_initialSize.X, _initialSize.Y) * factor, false);
        if (image.Width != previous) ImageResized(image);
    }

    private void InitializeImages()
    {
        _refreshImages.Tick += (_, _) =>
        {
            _refreshImages.Stop();
            if (!IsLoaded) return;
            var viewport = new Rect(new Point(), Viewport.RenderSize);
            var scale = Camera.Matrix.M11 * VisualTreeHelper.GetDpi(this).DpiScaleX;
            foreach (var image in World.Children.OfType<ImageElementView>())
            {
                if (Camera.TransformBounds(image.Bounds).IntersectsWith(viewport))
                    _ = image.ShowAsync(scale);
                else image.Release();
            }
        };
        Loaded += (_, _) => RefreshImages();
        Unloaded += (_, _) => _refreshImages.Stop();
    }

    private void RefreshImages()
    {
        if (IsLoaded && !_refreshImages.IsEnabled) _refreshImages.Start();
    }

    private bool AcceptFiles(DragEventArgs e) => !Importing && _drag == null &&
        !RelationPanel.IsVisible && (e.AllowedEffects & DragDropEffects.Copy) != 0 &&
        e.Data.GetDataPresent(DataFormats.FileDrop);

    private bool CanInsert(ResourceDrag item) => IsLoaded && !Importing && _drag == null &&
        !RelationPanel.IsVisible && (item.Image != null ||
            (item.Table != null && Camera.Matrix.M11 >= TableInteractionScale));

    private void DragFiles(object sender, DragEventArgs e)
    {
        bool allowed = ResourceDrag.Read(e.Data) is { } item
            ? CanInsert(item) && e.AllowedEffects.HasFlag(DragDropEffects.Copy) : AcceptFiles(e);
        e.Effects = allowed ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropFiles(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (ResourceDrag.Read(e.Data) is { } item)
        {
            if (e.AllowedEffects.HasFlag(DragDropEffects.Copy) && PlaceResource(item, e.GetPosition(Viewport)))
                e.Effects = DragDropEffects.Copy;
            return;
        }
        if (!AcceptFiles(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Effects = DragDropEffects.Copy;
        await ImportImagesAsync(paths, e.GetPosition(Viewport));
    }

    internal bool InsertResource(ImageResource? image) =>
        PlaceResource(new ResourceDrag(image, image == null ? CanvasClipboard.TableCopy() : null), null);

    internal bool PlaceResource(ResourceDrag item, Point? position)
    {
        if (item.Image is { } image) return InsertImages([image], position);
        if (!CanInsert(item)) return false;
        CancelPlacement();
        PlaceTable(item.Table!, position == null ? null : Camera.Inverse!.Transform(position.Value));
        return true;
    }

    internal bool InsertImages(IReadOnlyList<ImageResource> selection, Point? position = null)
    {
        if (selection.Count == 0 || !CanInsert(new ResourceDrag(selection[0], null))) return false;
        CancelPlacement();
        FinishEditing();
        Table?.CommitCell();
        AddImages(selection, Camera.Inverse!.Transform(position ?? ViewCenter), 24 / Camera.Matrix.M11);
        foreach (var image in selection) ResourceManager.Shared.RememberUse(image.Id);
        return true;
    }

    private void AddImages(IReadOnlyList<ImageResource> resources, Point center, double shift)
    {
        var images = new List<CanvasImage>(resources.Count);
        foreach (var resource in resources)
        {
            double ratio = 320d / Math.Max(resource.Width, resource.Height);
            double width = resource.Width * ratio, height = resource.Height * ratio;
            images.Add(new CanvasImage { ResourceId = resource.Id, Width = width, Height = height,
                X = center.X - width / 2, Y = center.Y - height / 2 });
            center.Offset(shift, shift);
        }
        Page.AddImages(images);
        CanvasElementView? last = null;
        foreach (var image in images) last = AddCard(image);
        if (IsLoaded && _drag == null && _editor == null && Table?.Editor == null && !RelationPanel.IsVisible)
            SelectElement(last);
        UpdateElementCount();
        RefreshImages();
    }

    internal async Task<bool> ImportImagesAsync(string[] paths, Point position)
    {
        if (Importing || paths.Length == 0) return false;
        FinishEditing();
        Table?.CommitCell();
        var imported = new List<ImageResource>();
        var owner = Page;
        Point center = Camera.Inverse!.Transform(position);
        double shift = 24 / Camera.Matrix.M11;
        var failures = new List<string>();
        Importing = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            for (int i = 0; i < paths.Length; i++)
            {
                ImageStatus.Text = $"导入图片 {i + 1} / {paths.Length}";
                ImageNotice.Visibility = Visibility.Visible;
                try
                {
                    var resource = await ResourceManager.Shared.ImportAsync(paths[i]);
                    if (owner.Closed || DataContext != owner) return false;
                    imported.Add(resource);
                }
                catch (Exception ex) { failures.Add(Path.GetFileName(paths[i]) + " · " + ex.Message); }
            }
            if (imported.Count == 0 || owner.Closed || DataContext != owner) return false;
            AddImages(imported, center, shift);
            return true;
        }
        finally
        {
            Importing = false;
            CommandManager.InvalidateRequerySuggested();
            ImageNotice.Visibility = failures.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ImageStatus.Text = failures.Count == 0 ? "" : $"未导入 {failures.Count} 张 · {failures[0]}";
            ImageStatus.ToolTip = string.Join("\n", failures);
        }
    }

    private void DismissImageNotice(object sender, RoutedEventArgs e)
    {
        if (!Importing) ImageNotice.Visibility = Visibility.Collapsed;
    }
}
