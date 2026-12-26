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

