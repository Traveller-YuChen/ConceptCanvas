using ConceptCanvas.ResourceManagement;
using ConceptCanvas.Tabs;
using ConceptCanvas.TextEditor;
using System.Windows;
using System.Windows.Input;

namespace ConceptCanvas.Dialogs
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow(TabStrip targetTabStrip)
        {
            InitializeComponent();
            DataContext = targetTabStrip;
            var prefs = BrowserPreferences.Current;
            Independent.SelectedIndex = Math.Clamp(prefs.DuplicateMode, 0, 3);
            WarnCrossLibraryCut.IsChecked = prefs.WarnCrossLibraryCut;
            GlobalContent.IsChecked = prefs.GlobalContent;
            GlobalDeep.IsChecked = prefs.GlobalDeep;
            ProjectContent.IsChecked = prefs.ProjectContent;
            ProjectDeep.IsChecked = prefs.ProjectDeep;
            Independent.SelectionChanged += SaveImportSettings;
            foreach (var option in new[] { GlobalContent, GlobalDeep, ProjectContent, ProjectDeep, WarnCrossLibraryCut })
                option.Click += SaveImportSettings;
            PickLibrary.IsEnabled = !LibraryRoot.Overridden;
            LibraryPath.Text = (LibraryRoot.Overridden ? "环境变量指定 " : "") + LibraryRoot.Resolve();
            Loaded += (_, _) =>
            {
                WorkspaceOptions.DataContext = Owner;
                if (Owner is Shell.MainWindow host) CapacityInput.Text = host.HistoryCapacity.ToString();
            };
        }

        private void ApplyCapacity(object sender, RoutedEventArgs e)
        {
            if (Owner is not Shell.MainWindow host) return;
            if (!int.TryParse(CapacityInput.Text, out int value) || value < 1)
            {
                CapacityHint.Text = "请输入大于零的整数。";
                CapacityInput.SelectAll();
                CapacityInput.Focus();
                return;
            }
            host.SetHistoryCapacity(value);
            CapacityHint.Text = $"已应用到本次运行的所有画布，每个栈最多 {value} 步。";
        }

        private void OpenMaintenance(object sender, RoutedEventArgs e) =>
            new MaintenanceWindow(ResourceManager.Shared) { Owner = this }.ShowDialog();

        private void SaveImportSettings(object sender, RoutedEventArgs e)
        {
            try
            {
                BrowserPreferences.Save(BrowserPreferences.Current with
                {
                    DuplicateMode = Independent.SelectedIndex,
                    WarnCrossLibraryCut = WarnCrossLibraryCut.IsChecked == true,
                    GlobalContent = GlobalContent.IsChecked == true, GlobalDeep = GlobalDeep.IsChecked == true,
                    ProjectContent = ProjectContent.IsChecked == true, ProjectDeep = ProjectDeep.IsChecked == true
                });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存设置失败"); }
        }

        private void SelectLibrary(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择已有资源库或空目录（不迁移文件）" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                LibraryRoot.Select(dialog.FolderName);
                LibraryPath.Text = "下次启动使用 " + dialog.FolderName;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "资源库不可用"); }
        }

        internal void ShowTextLayout() => Sections.SelectedIndex = 1;

        private void ResetMargins(object sender, RoutedEventArgs e)
            => TextDisplaySettings.Current.ResetMargins();

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }

            base.OnPreviewKeyDown(e);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch
                {
                }
            }
        }
    }
}

