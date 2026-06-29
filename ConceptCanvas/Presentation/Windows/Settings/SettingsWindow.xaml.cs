using ConceptCanvas.Presentation.Controls;
using System.Windows;
using System.Windows.Input;

namespace ConceptCanvas.Presentation.Windows
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow(TabStrip targetTabStrip)
        {
            InitializeComponent();
            DataContext = targetTabStrip;
        }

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

