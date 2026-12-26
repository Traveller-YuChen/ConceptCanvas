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

        private int _testTabCount;
        private NewTabWindow? _newTabWindow;
        private SettingsWindow? _settingsWindow;
        private bool _closingCreateWindow;

        public MainWindow()
        {
            _viewModel = new MainWindowViewModel();
            InitializeComponent();

            DataContext = _viewModel;
            _viewModel.PropertyChanged += (_, _) => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            _viewModel.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(MainWindowViewModel.CurrentPage))
                    Dispatcher.InvokeAsync(HighlightFile);
            };
            MainTabStrip.Configure(_viewModel.TabManager, _viewModel.PageManager, _viewModel.Navigation);
            MainTabStrip.ConfirmClose = ConfirmTabClose;
            MainTabStrip.OperationFailed += MainTabStrip_OperationFailed;

            Loaded += MainWindow_Loaded;
            Loaded += MainWindow_InitializeTabs;

            WorkplaceLayout.EnsureCreated();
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