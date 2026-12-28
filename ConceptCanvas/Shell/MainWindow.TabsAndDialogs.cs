using ConceptCanvas.Dialogs;
using ConceptCanvas.Workspace;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ConceptCanvas.Shell
{
    public partial class MainWindow
    {
        private void AddTabButton_Click(object sender, RoutedEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                OpenTestPage();
                return;
            }

            ShowCreateTabWindow();
        }

        private void ShowCreateTabWindow()
        {
            if (_newTabWindow != null)
            {
                _newTabWindow.Activate();
                return;
            }

            _newTabWindow = new NewTabWindow
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.Manual
            };

            _newTabWindow.CreateRequested += async (definition, request) =>
            {
                await OpenPageAsync(definition, request);
            };

            _newTabWindow.Closed += (_, _) =>
            {
                _newTabWindow = null;
                _closingCreateWindow = false;
            };

            WindowPlacementHelper.CenterOwnedWindow(this, _newTabWindow);
            _newTabWindow.Show();
        }

        private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (_settingsWindow != null)
            {
                _settingsWindow.Activate();
                return;
            }

            _settingsWindow = new SettingsWindow(MainTabStrip)
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.Manual
            };

            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; };

            WindowPlacementHelper.CenterOwnedWindow(this, _settingsWindow);
            _settingsWindow.Show();
        }

        internal void CloseCreateTabWindowFromChild(NewTabWindow source)
        {
            if (_closingCreateWindow) return;
            if (_newTabWindow == null) return;
            if (!ReferenceEquals(_newTabWindow, source)) return;

            _closingCreateWindow = true;

            source.IsHitTestVisible = false;
            source.Visibility = Visibility.Hidden;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (source.IsLoaded)
                    {
                        source.Close();
                    }
                }
                finally
                {
                    if (ReferenceEquals(_newTabWindow, source))
                    {
                        _newTabWindow = null;
                    }
                    _closingCreateWindow = false;
                }
            }), DispatcherPriority.Background);
        }

        private void OpenTestPage()
        {
            _ = OpenPageAsync(PageDefinition.TestPage, new NewTabCreateRequest { Title = $"Tab {_testTabCount++}" });
        }

        private async Task OpenPageAsync(PageDefinition definition, NewTabCreateRequest request)
        {
            try
            {
                if (definition == PageDefinition.ResourceManager)
                {
                    await MoveResourceAsync(HostPosition.Tab);
                    return;
                }
                var options = new PageOpenOptions
                {
                    DisplayName = request.Title,
                    TextPrefix = request.TextPrefix,
                    TextExtension = request.TextExtension
                };

                await _viewModel.OpenPageAsync(definition, request.Title, options);
            }
            catch (Exception ex)
            {
                ShowOperationError("OpenPage", ex);
            }
        }
    }
}
