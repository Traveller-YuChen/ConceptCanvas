using ConceptCanvas.Dialogs;
using ConceptCanvas.Tabs;
using ConceptCanvas.Workspace;
using System;
using System.Windows;

namespace ConceptCanvas.Shell
{
    public partial class MainWindow : Window
    {
        private readonly MainWindowViewModel _viewModel;

        private bool _lastMaximized;
        private int _testTabCount;
        private NewTabWindow? _newTabWindow;
        private SettingsWindow? _settingsWindow;
        private bool _closingCreateWindow;

        public MainWindow()
        {
            _viewModel = new MainWindowViewModel();
            InitializeComponent();

            StateChanged += (_, _) =>
            {
                if (WindowState == WindowState.Minimized) return;
                _lastMaximized = WindowState == WindowState.Maximized;
                MaximizeButton.Content = _lastMaximized ? "❐" : "☐";
            };
            Notices.CountChanged += count =>
            {
                UnreadBadge.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
                UnreadText.Text = count > 99 ? "99+" : count.ToString();
                Bell.ToolTip = count == 0 ? "通知" : $"通知 · {count} 条未读";
            };
            DataContext = _viewModel;
            _viewModel.PropertyChanged += (_, _) => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            _viewModel.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(MainWindowViewModel.CurrentPage))
                {
                    RefreshRails();
                    UpdateHistoryPage();
                    Dispatcher.InvokeAsync(HighlightFile);
                }
            };
            MainTabStrip.Configure(_viewModel.TabManager, _viewModel.PageManager, _viewModel.Navigation);
            MainTabStrip.ConfirmClose = ConfirmTabClose;
            MainTabStrip.ResourceDetached += DetachResource;
            MainTabStrip.TextDetached += DetachText;
            MainTabStrip.ResourcePreview += PreviewResourceTab;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape && (CancelRailDrag() || MainTabStrip.CancelTabDrag()))
                    e.Handled = true;
            };
            MainTabStrip.OperationFailed += MainTabStrip_OperationFailed;

            Loaded += MainWindow_Loaded;
            Loaded += MainWindow_InitializeTabs;

            WorkplaceLayout.EnsureCreated();
        }

        private void ToggleProject(object sender, RoutedEventArgs e) => ToggleFolder();

        internal ResourceManagement.ResourceWindow? ResourceTool { get; private set; }

        private void ShowResourceWindow()
        {
            if (ResourceTool is { } existing)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }

            try
            {
                var tool = new ResourceManagement.ResourceWindow { Owner = this, DataContext = _viewModel };
                tool.Closed += (_, _) =>
                {
                    ResourceTool = null;
                };
                tool.PlaceBesideOwner();
                tool.DockRequested += DockResource;
                ResourceTool = tool;
                tool.Show();
            }
            catch (Exception ex)
            {
                ResourceTool = null;
                ShowOperationError("打开资源管理器", ex);
            }
        }

        private async void MainWindow_InitializeTabs(object sender, RoutedEventArgs e)
        {
            Loaded -= MainWindow_InitializeTabs;

            try
            {
                SessionReady = RestoreSessionAsync();
                await SessionReady;
            }
            catch (Exception ex)
            {
                ShowOperationError("OpenStartPage", ex);
            }
        }

        private void MainTabStrip_OperationFailed(object? sender, TabStripOperationFailedEventArgs e)
        {
            ShowOperationError(e.Operation, e.Exception);
        }

        private void ShowOperationError(string operation, Exception ex)
        {
            MessageBox.Show(this, $"{operation} failed.\n{ex.Message}", "Operation Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}