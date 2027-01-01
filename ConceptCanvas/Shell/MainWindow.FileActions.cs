using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Dialogs;
using ConceptCanvas.Tabs;
using ConceptCanvas.TextEditor;
using ConceptCanvas.Workspace;
using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ConceptCanvas.Shell
{
    public partial class MainWindow
    {
        private void NewPage(object sender, ExecutedRoutedEventArgs e) => ShowCreateTabWindow();

        private async void OpenFile(object sender, ExecutedRoutedEventArgs e) => await OpenLocalFileAsync();

        private async void SavePage(object sender, ExecutedRoutedEventArgs e) => await SaveCurrentAsync();

        private bool CanSaveCurrent => _viewModel.TabManager.SelectedItem?.Definition.Type is PageType.text or PageType.canvas &&
            _viewModel.CurrentPage is not CanvasPageView { GestureActive: true };

        private void CanSavePage(object sender, CanExecuteRoutedEventArgs e)
            => e.CanExecute = CanSaveCurrent;

        private async void GoHome(object sender, ExecutedRoutedEventArgs e)
            => await OpenPageAsync(PageDefinition.StartPage, new NewTabCreateRequest { Title = "主页" });

        private void FileMenuButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button)
            {
                return;
            }

            var menu = BuildFileMenu();
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private ContextMenu BuildFileMenu()
        {
            var menu = new ContextMenu();
            if (TryFindResource("TopBarMenuContextMenuStyle") is Style menuStyle)
            {
                menu.Style = menuStyle;
            }

            var itemStyle = TryFindResource("TopBarMenuItemStyle") as Style;

            var create = CreateMenuItem("新建页面", "Ctrl+N", itemStyle);
            create.Click += (_, _) => ShowCreateTabWindow();
            var open = CreateMenuItem("打开文件", "Ctrl+O", itemStyle);
            open.Click += async (_, _) => await OpenLocalFileAsync();
            var save = CreateMenuItem("保存", "Ctrl+S", itemStyle);
            save.IsEnabled = CanSaveCurrent;
            save.Click += async (_, _) => await SaveCurrentAsync();
            menu.Items.Add(create);
            menu.Items.Add(open);
            var folder = CreateMenuItem("打开文件夹", "Ctrl+Shift+O", itemStyle);
            folder.Click += ChangeFolder;
            menu.Items.Add(folder);
            if (_folder != null)
            {
                var toggle = CreateMenuItem(FolderPanel.IsVisible ? "收起目录" : "显示目录", "Ctrl+B", itemStyle);
                toggle.Click += (_, _) => ToggleFolder();
                menu.Items.Add(toggle);
            }
            menu.Items.Add(save);
            if (_viewModel.TabManager.SelectedItem is { Definition.Type: PageType.canvas } tab)
            {
                var copy = CreateMenuItem("画布另存为", "", itemStyle);
                copy.IsEnabled = CanSaveCurrent;
                copy.Click += (_, _) => SaveCanvas(tab, saveAs: true);
                menu.Items.Add(copy);
            }

            var home = CreateMenuItem("返回主页", "Alt+Home", itemStyle);
            home.Command = NavigationCommands.BrowseHome;
            home.CommandTarget = this;
            menu.Items.Add(home);
            return menu;
        }

        private static MenuItem CreateMenuItem(string header, string shortcut, Style? style)
        {
            return new MenuItem
            {
                Header = header,
                InputGestureText = shortcut,
                Style = style
            };
        }

        private async Task SaveCurrentAsync()
        {
            try
            {
                if (_viewModel.TabManager.SelectedItem is { Definition.Type: PageType.canvas } tab)
                    SaveCanvas(tab);
                else if (_viewModel.TabManager.SelectedItem is { } selected &&
                    _viewModel.PageManager.TryGetController(selected.PageId, out var controller) &&
                    controller is TextPageController text)
                    DocumentConflictWindow.TrySave(this, text);
                else
                    await _viewModel.SaveCurrentPageAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool SaveCanvas(TabItemModel tab, bool saveAs = false)
        {
            if (!_viewModel.PageManager.TryGetController(tab.PageId, out var controller) ||
                controller is not CanvasPageController page) return false;

            try
            {
                var view = (CanvasPageView)page.View;
                if (view.GestureActive) return false;
                if (view.Importing)
                {
                    MessageBox.Show(this, "图片正在导入，请完成后再保存。", "导入图片");
                    return false;
                }
                if (view.RelationPanel.Visibility == Visibility.Visible)
                {
                    ShowOperationError("保存画布", new InvalidOperationException("请先确认或取消正在编辑的关系。"));
                    return false;
                }
                view.CommitTitle();
                string path = page.FilePath;
                if (saveAs || string.IsNullOrEmpty(path))
                {
                    string name = string.Concat(tab.Title.Split(Path.GetInvalidFileNameChars()));
                    var dialog = new SaveFileDialog
                    {
                        Title = "保存画布", Filter = "概念画布 (*.ccanvas)|*.ccanvas",
                        InitialDirectory = _folder ?? string.Empty,
                        DefaultExt = CanvasFile.Extension, AddExtension = true, OverwritePrompt = false,
                        FileName = name.EndsWith(CanvasFile.Extension, StringComparison.OrdinalIgnoreCase)
                            ? name : name + CanvasFile.Extension
                    };
                    if (dialog.ShowDialog(this) != true) return false;
                    path = dialog.FileName;
                    if (!path.EndsWith(CanvasFile.Extension, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请使用 .ccanvas 扩展名保存画布。");
                }
                if (_viewModel.FindCanvas(path) is { } other && other != tab)
                    throw new IOException("此文件已在另一个标签中打开，请选择其他文件名。");
                string? SaveCopy(string destination)
                {
                    if (_viewModel.FindCanvas(destination) != null ||
                        string.Equals(destination, path, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请为副本选择其他文件名。");
                    return page.SaveCopy(destination);
                }
                if (!DocumentConflictWindow.TrySave(this, () => page.SaveTo(path),
                    conflict => page.SaveConfirmed(path, conflict), SaveCopy)) return false;
                if (page.IndexWarning != null)
                    MessageBox.Show(this, "画布已保存。重新打开时将重试。\n" + page.IndexWarning, "资源索引");
                HighlightFile();
                tab.Title = Path.GetFileNameWithoutExtension(path);
                return true;
            }
            catch (Exception ex)
            {
                ShowOperationError("保存画布", ex);
                return false;
            }
        }

        private async Task OpenLocalFileAsync()
        {
            var dialog = new OpenFileDialog
            {
                Title = "打开画布或文本文件",
                Filter = "画布与文本|*.ccanvas;*.txt;*.md;*.log|概念画布 (*.ccanvas)|*.ccanvas|文本文件 (*.txt;*.md;*.log)|*.txt;*.md;*.log|所有文件 (*.*)|*.*",
                InitialDirectory = _folder ?? string.Empty,
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
            {
                try
                {
                    await _viewModel.OpenLocalFileAsync(dialog.FileName);
                }
                catch (Exception ex)
                {
                    ShowOperationError("打开文件", ex);
                }
            }
        }
    }
}
