using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.Presentation.Controls
{
    public partial class NewPageNameInput : UserControl
    {
        private bool _isTextMode;

        public NewPageNameInput()
        {
            InitializeComponent();
        }

        public bool IsTextMode
        {
            get => _isTextMode;
            set
            {
                _isTextMode = value;
                SingleNamePanel.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                TextFileNamePanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public string SingleName
        {
            get => SingleNameTextBox.Text.Trim();
            set => SingleNameTextBox.Text = value ?? string.Empty;
        }

        public string Prefix
        {
            get => PrefixTextBox.Text.Trim();
            set => PrefixTextBox.Text = value ?? string.Empty;
        }

        public string Suffix
        {
            get => SuffixTextBox.Text.Trim();
            set => SuffixTextBox.Text = value ?? string.Empty;
        }

        public void FocusPrimary()
        {
            if (IsTextMode)
            {
                PrefixTextBox.Focus();
                PrefixTextBox.SelectAll();
                return;
            }

            SingleNameTextBox.Focus();
            SingleNameTextBox.SelectAll();
        }
    }
}
