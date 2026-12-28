using System.Windows;
using System.Windows.Input;

namespace ConceptCanvas.ResourceManagement;

public partial class ImagePreviewWindow : Window
{
    private readonly ImageResource[] _images;
    private int _index, _request;

    internal ImagePreviewWindow(ImageResource[] images, ImageResource selected)
    {
        _images = images;
        InitializeComponent();
        _index = Array.IndexOf(images, selected);
        Loaded += async (_, _) =>
        {
            ResourceManager.Shared.Replaced += RefreshReplaced;
            await ShowImageAsync(_index);
        };
        Closed += (_, _) => { ResourceManager.Shared.Replaced -= RefreshReplaced; _request++; Picture.Source = null; };
    }

    private async void RefreshReplaced(Guid id)
    {
        var replacement = await Task.Run(() =>
        {
            try { return ResourceManager.Shared.Store.Find(id); }
            catch (System.IO.IOException) { return null; }
        });
        if (replacement == null) return;
        await Dispatcher.InvokeAsync(async () =>
        {
            if (!IsLoaded) return;
            for (int i = 0; i < _images.Length; i++)
                if (_images[i].Id == id)
                    _images[i] = replacement with { Alias = _images[i].Alias, Folder = _images[i].Folder };
            if (_images[_index].Id == id) await ShowImageAsync(_index);
        });
    }

    private async void Step(object sender, RoutedEventArgs e) =>
        await ShowImageAsync(_index + (sender == Next ? 1 : -1));

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        else if (e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            await ShowImageAsync(_index + (e.Key == Key.Left ? -1 : 1));
        }
    }

    internal async Task ShowImageAsync(int index)
    {
        if (index < 0 || index >= _images.Length) return;
        int request = ++_request;
        _index = index;
        var image = _images[index];
        Title = image.Caption + " · 图片预览";
        Previous.IsEnabled = index > 0;
        Next.IsEnabled = index < _images.Length - 1;
        Info.Text = $"{index + 1} / {_images.Length}    {image.Width} × {image.Height}";
        Picture.Source = null;
        Notice.Text = "加载中…";
        try
        {
            var bitmap = await ResourceManager.Shared.Cache.GetAsync(image.Id, 2048);
            if (request != _request) return;
            Picture.Source = bitmap;
            Notice.Text = "";
            ResourceManager.Shared.RememberUse(image.Id);
        }
        catch (Exception ex) { if (request == _request) Notice.Text = ex.Message; }
    }
}
