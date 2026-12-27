using ConceptCanvas.ResourceManagement;
using ConceptCanvas.Shell;
using ConceptCanvas.Workspace;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using static ConceptCanvas.CanvasEditor.ElementChecks;

namespace ConceptCanvas.CanvasEditor;

internal static class ResourceChecks
{
    internal static void Run(MainWindow window, MainWindowViewModel vm, Action<Task> wait)
    {
        var manager = ResourceManager.Shared;
        string file = Path.GetFullPath("原图.png");
        string second = Path.GetFullPath("同一张图.png");
        using (var input = Application.GetResourceStream(new Uri("Resources/Icons/Logo.png", UriKind.Relative)).Stream)
        using (var output = File.Create(file)) input.CopyTo(output);
        File.Copy(file, second);
        var imports = Task.WhenAll(manager.ImportAsync(file), manager.ImportAsync(second));
        wait(imports);
        var asset = imports.Result[0];
        var stored = Path.Combine(manager.Root, asset.RelativePath);
        Check(imports.Result[1] == asset && File.Exists(file) && File.Exists(stored) &&
            Directory.GetFiles(Path.GetDirectoryName(stored)!).Length == 1, "原图丢失或重复入库");
        string Scalar(string sql)
        {
            using var db = new Sqlite(Path.Combine(manager.Root, "resources.db"));
            return db.Run(sql) ?? "";
        }
        Check(Scalar("SELECT count(*) FROM Resources") == "1" &&
            Scalar("SELECT PixelWidth FROM Images") == asset.Width.ToString(), "图片登记失败");
        var bitmaps = Task.WhenAll(Enumerable.Range(0, 8).Select(_ => manager.Cache.GetAsync(asset.Id, 300)));
        wait(bitmaps);
        Check(bitmaps.Result.All(b => b.IsFrozen && ReferenceEquals(b, bitmaps.Result[0])) &&
            bitmaps.Result[0].PixelWidth <= 512, "并发解码未共享同一冻结图片");
        int decoded = 0;
        var tiny = new ImageCache((_, _) => { decoded++; return bitmaps.Result[0]; }, 1);
        wait(tiny.GetAsync(asset.Id, 300));
        wait(tiny.GetAsync(asset.Id, 300));
        Check(decoded == 2, "缓存预算未淘汰旧图片");

        string path = Path.GetFullPath("素材测试.ccanvas");
        string copy = Path.GetFullPath("素材副本.ccanvas");
        string bad = Path.GetFullPath("损坏.png");
        File.WriteAllText(bad, "not a png");
        wait(vm.OpenPageAsync(PageDefinition.Canvas, "素材检查"));
        var canvas = (CanvasPageView)vm.CurrentPage!;
        var page = (CanvasPageController)canvas.DataContext;
        var center = new System.Windows.Point(canvas.Viewport.ActualWidth / 2, canvas.Viewport.ActualHeight / 2);
        wait(canvas.ImportImagesAsync([bad], center));
        Check(canvas.ImageNotice.IsVisible && page.Elements.Count == 0, "损坏图片不应创建元素");
        wait(canvas.ImportImagesAsync([file, second], center));
        var images = canvas.World.Children.OfType<ImageElementView>().ToArray();
        Check(images.Length == 2 && images[0].Model.Id != images[1].Model.Id &&
            images.All(i => i.Model.ResourceId == asset.Id) && page.SaveStatus == "未保存", "导入图片元素重复或丢失");
        wait(Task.WhenAll(images.Select(i => i.ShowAsync(1))));
        Check(images[0].Displayed != null && ReferenceEquals(images[0].Displayed, images[1].Displayed), "元素未显示共享图片");
        images[0].ResizeImage(-480);
        images[0].Model.X = -240;
        images[0].Model.Y = -100;
        images[0].Place();
        images[1].ResizeImage(-720);
        images[1].Model.X = 50;
        images[1].Model.Y = -75;
        images[1].Place();
        window.UpdateLayout();
        if (Environment.GetEnvironmentVariable("CC_IMAGE") is string screenshot)
        {
            var visual = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(screenshot);
            png.Save(stream);
        }
        var a = images[0].Model;
        var b = images[1].Model;
        page.Connect(a, b, "同名"); page.Connect(a, b, "同名"); page.Connect(b, a, "同名");
        page.SaveTo(path);
        var saved = CanvasFile.Read(path);
        Check(saved.Edges.Count == 3 && saved.Edges.Count(e => e.From.Id == a.Id) == 2 &&
            saved.Edges.All(e => e.Label == "同名"), "重复关系被合并");
        Check(page.IndexWarning == null && Scalar("SELECT count(*) FROM Refs") == "2", "引用登记失败");
        File.Copy(path, copy);
        wait(vm.OpenLocalFileAsync(copy));
        var other = (CanvasPageController)((CanvasPageView)vm.CurrentPage!).DataContext;
        Check(other.CanvasId != page.CanvasId && CanvasFile.Read(copy).CanvasId == page.CanvasId, "外部副本未分离或提前写盘");
        other.SaveTo(copy);
        Check(Scalar("SELECT count(*) FROM Refs") == "4", "跨画布引用覆盖");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        wait(vm.OpenLocalFileAsync(path));
        Check(canvas.TryDeleteSelection() && page.Elements.Count == 1, "图片删除失败");
        Check(Scalar("SELECT count(*) FROM Refs") == "4", "未保存操作改写引用表");
        page.SaveTo(path);
        Check(Scalar("SELECT count(*) FROM Refs") == "3" && File.Exists(stored), "删除引用误删资源");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        File.Delete(file);
        File.Delete(second);
        wait(vm.OpenLocalFileAsync(path));
        var reopened = ((CanvasPageView)vm.CurrentPage!).World.Children.OfType<ImageElementView>().Single();
        wait(reopened.ShowAsync(1));
        Check(reopened.Displayed != null && reopened.Model.Width == a.Width, "重开图片失败");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        string hidden = stored + ".missing";
        File.Move(stored, hidden);
        var cold = new ResourceManager(manager.Root);
        try { wait(cold.Cache.GetAsync(asset.Id, 120)); throw new Exception("未检测图片缺失"); }
        catch (FileNotFoundException) { }
        File.Move(hidden, stored);
        wait(cold.Cache.GetAsync(asset.Id, 120));
        File.Delete(Path.Combine(manager.Root, "resources.db"));
        wait(new ResourceManager(manager.Root).Cache.GetAsync(asset.Id, 120));
        Check(Scalar("SELECT count(*) FROM Images") == "1", "索引丢失后未恢复图片记录");
        Console.WriteLine("PASS  资源入库、重复同名连线、并发解码、分级缓存、跨图引用、删除与重开");
    }
}
