using ConceptCanvas.Infrastructure.Storage;
using ConceptCanvas.Presentation.Commands;
using ConceptCanvas.Presentation.Controls;
using ConceptCanvas.Presentation.ViewModels;
using System;
using System.Windows;
using System.Windows.Input;

namespace ConceptCanvas.Presentation.Windows
{
    public partial class MainWindow : Window
    {
        public ICommand AddTabCommandProxy { get; }

        private readonly MainWindowViewModel _viewModel;

        private int _testTabCount;
        private NewTabWindow? _newTabWindow;
        private SettingsWindow? _settingsWindow;
        private bool _closingCreateWindow;

        public MainWindow()
        {
            _viewModel = new MainWindowViewModel();
            AddTabCommandProxy = new RelayCommand(() => AddTabButton_Click(this, new RoutedEventArgs()));

            InitializeComponent();

            DataContext = _viewModel;
            MainTabStrip.Configure(_viewModel.TabManager, _viewModel.PageManager, _viewModel.Navigation);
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
                await _viewModel.EnsureStartPageAsync();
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