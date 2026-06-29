using Microsoft.Win32;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ConceptCanvas.Presentation.Windows
{
    public partial class MainWindow
    {
        private async void SaveCurrentButton_Click(object sender, RoutedEventArgs e)
        {
            await SaveCurrentAsync();
        }

        private async void SaveAllButton_Click(object sender, RoutedEventArgs e)
        {
            await SaveAllAsync();
        }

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

            var openTextFile = CreateMenuItem("\u6253\u5F00\u6587\u672C\u6587\u4EF6...", itemStyle);
            openTextFile.Click += async (_, _) => await OpenTextFileAsync();

            var saveCurrent = CreateMenuItem("\u4FDD\u5B58\u5F53\u524D\u9875\u9762", itemStyle);
            saveCurrent.Click += async (_, _) => await SaveCurrentAsync();

            var saveAll = CreateMenuItem("\u4FDD\u5B58\u5168\u90E8\u9875\u9762", itemStyle);
            saveAll.Click += async (_, _) => await SaveAllAsync();

            menu.Items.Add(openTextFile);
            menu.Items.Add(saveCurrent);
            menu.Items.Add(saveAll);

            return menu;
        }

        private static MenuItem CreateMenuItem(string header, Style? style)
        {
            return new MenuItem
            {
                Header = header,
                Style = style
            };
        }

        private async Task SaveCurrentAsync()
        {
            try
            {
                await _viewModel.SaveCurrentPageAsync();
            }
            catch (Exception ex)
            {
                ShowOperationError("SaveCurrent", ex);
            }
        }

        private async Task SaveAllAsync()
        {
            try
            {
                await _viewModel.SaveAllPagesAsync();
                MessageBox.Show(this, "Save all is currently a placeholder.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ShowOperationError("SaveAll", ex);
            }
        }

        private async Task OpenTextFileAsync()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open text file",
                Filter = "Text files (*.txt;*.md;*.log)|*.txt;*.md;*.log|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
            {
                try
                {
                    await _viewModel.OpenTextFileAsync(dialog.FileName);
                }
                catch (Exception ex)
                {
                    ShowOperationError("OpenTextFile", ex);
                }
            }
        }
    }
}
