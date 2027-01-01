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
            LoadBrowse(prefs);
            Independent.SelectedIndex = Math.Clamp(prefs.DuplicateMode, 0, 3);
            WarnCrossLibraryCut.IsChecked = prefs.WarnCrossLibraryCut;
            Independent.SelectionChanged += SaveImportSettings;
            WarnCrossLibraryCut.Click += SaveImportSettings;
            DraftPath.Text = "新建文本的默认保存位置：" + Workspace.WorkplaceLayout.DefaultStorageRoot;
            PickLibrary.IsEnabled = !LibraryRoot.Overridden;
            if (Workspace.WorkplaceLayout.Portable && !LibraryRoot.Overridden)
            {
                PortablePaths.Visibility = Visibility.Visible;
                LegacyLibrary.Visibility = System.IO.Directory.Exists(LegacyPath) ? Visibility.Visible : Visibility.Collapsed;
                LegacyLibrary.ToolTip = LegacyPath;
            }
            LibraryPath.Text = (LibraryRoot.Overridden ? "环境变量指定 " : "") + LibraryRoot.Resolve();
            Loaded += (_, _) =>
            {
                WorkspaceOptions.DataContext = Owner;
                if (Owner is Shell.MainWindow host) CapacityInput.Text = host.HistoryCapacity.ToString();
            };
        }

        private void LoadBrowse(BrowserPreferences prefs)
        {
            FolderLimit.Text = prefs.RecentLimit.ToString();
            FolderMode.SelectedIndex = prefs.PromptFolderConflict ? 1 : 0;
            FolderAction.SelectedIndex = (int)prefs.SilentFolderChoice;
            RoutePictures.IsChecked = prefs.RouteProjectPictures;
            PicturePath.Text = prefs.PictureFolder[7..];
            RouteRules.Text = prefs.Routes;
            TypeRules.Text = prefs.Types;
        }

        private void ResetBrowse(object sender, RoutedEventArgs e)
        {
            LoadBrowse(new());
            SaveBrowse(sender,e);
        }

        private void SaveBrowse(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!int.TryParse(FolderLimit.Text,out int limit) || limit < 0)
                    throw new ArgumentException("最近访问数量应为非负整数。");
                BrowserPreferences.Groups(TypeRules.Text);
                string folder = PicturePath.Text.Trim().Replace('\\','/');
                foreach (string name in folder.Split('/')) LibraryRoot.ValidateName(name);
                if (ResourcePageView.Reserved("images/" + folder)) throw new ArgumentException("待整理目录由系统管理。");
                var next = BrowserPreferences.Current with { Routes = RouteRules.Text, RecentLimit = limit, Types = TypeRules.Text,
                    PromptFolderConflict = FolderMode.SelectedIndex == 1,
                    SilentFolderChoice = (FolderChoice)FolderAction.SelectedIndex, RouteProjectPictures = RoutePictures.IsChecked == true,
                    PictureFolder = "images/" + folder, RecentPaths = limit == 0 ? [] : BrowserPreferences.Current.RecentPaths };
                next.Destinations();
                BrowserPreferences.Save(next);
                BrowseResult.Text = "已保存";
            }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,"浏览设置"); }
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
                    GlobalContent = false, GlobalDeep = false, ProjectContent = false, ProjectDeep = false
                });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存设置失败"); }
        }

        private void SelectLibrary(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择已有资源库或空目录（不迁移文件）" };
            if (dialog.ShowDialog(this) != true) return;
            ApplyLibrary(dialog.FolderName);
        }

        private static string LegacyPath => System.IO.Path.Combine(LibraryRoot.LegacyData, "Resources");

        private void ConnectLegacyLibrary(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, $"下次启动使用以下旧库，后续导入也会写入此处。不会复制或合并文件。\n\n{LegacyPath}",
                "连接旧版资源库", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                ApplyLibrary(LegacyPath);
        }

        private void UseDefaultLibrary(object sender, RoutedEventArgs e) => ApplyLibrary(LibraryRoot.DefaultLibrary, true);

        private void ApplyLibrary(string folder, bool create = false)
        {
            try
            {
                if (create) System.IO.Directory.CreateDirectory(folder);
                LibraryRoot.Select(folder);
                LibraryPath.Text = "下次启动使用 " + folder;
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

