using ConceptCanvas.Domain.Pages.Models;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.Presentation.Windows
{
    public partial class NewTabWindow : Window
    {
        private sealed class PageTypeOption
        {
            public string Name { get; init; } = string.Empty;
            public PageDefinition Definition { get; init; } = PageDefinition.OtherPage;
            public string DefaultName { get; init; } = "New Page";
            public bool RequireNameInput { get; init; } = true;
            public bool IsTextType => Definition.Type == PageType.text;
            public override string ToString() => Name;
        }

        private bool _isClosing;
        public event Action<PageDefinition, NewTabCreateRequest>? CreateRequested;

        public NewTabWindow()
        {
            InitializeComponent();
            InitTypeOptions();
        }

        private void InitTypeOptions()
        {
            TypeListBox.Items.Add(new PageTypeOption { Name = "Start", Definition = PageDefinition.StartPage, DefaultName = "Start", RequireNameInput = false });
            TypeListBox.Items.Add(new PageTypeOption { Name = "Canvas", Definition = PageDefinition.Canvas, DefaultName = "Canvas" });
            TypeListBox.Items.Add(new PageTypeOption { Name = "Text", Definition = PageDefinition.Text, DefaultName = "new-text" });
            TypeListBox.Items.Add(new PageTypeOption { Name = "Material Manager", Definition = PageDefinition.MaterialManager, DefaultName = "Material Manager", RequireNameInput = false });
            TypeListBox.Items.Add(new PageTypeOption { Name = "Style Manager", Definition = PageDefinition.StyleManager, DefaultName = "Style Manager", RequireNameInput = false });
            TypeListBox.Items.Add(new PageTypeOption { Name = "Test", Definition = PageDefinition.TestPage, DefaultName = "Test" });
            TypeListBox.Items.Add(new PageTypeOption { Name = "Other", Definition = PageDefinition.OtherPage, DefaultName = "New Page" });

            TypeListBox.SelectedIndex = 6;
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            Activate();
            Topmost = true;
            NameInput.FocusPrimary();
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            RequestClose();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                RequestClose();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter)
            {
                SubmitCreate();
                e.Handled = true;
                return;
            }

            base.OnPreviewKeyDown(e);
        }

        private void TypeListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TypeListBox.SelectedItem is not PageTypeOption option)
            {
                return;
            }

            NameInput.IsTextMode = option.IsTextType;
            NameInput.Visibility = option.RequireNameInput ? Visibility.Visible : Visibility.Collapsed;

            if (option.IsTextType)
            {
                if (string.IsNullOrWhiteSpace(NameInput.Prefix))
                {
                    NameInput.Prefix = option.DefaultName;
                }

                if (string.IsNullOrWhiteSpace(NameInput.Suffix))
                {
                    NameInput.Suffix = "txt";
                }

                TypeSettingHint.Text = "Text page: input prefix and suffix below. Tab name and file name are always the same.";
            }
            else if (option.RequireNameInput)
            {
                NameInput.SingleName = option.DefaultName;
                TypeSettingHint.Text = "Input one name below. This name is used as tab name.";
            }
            else
            {
                TypeSettingHint.Text = "No name input required for this page type.";
            }

            NameInput.FocusPrimary();
        }

        private void CreateButton_Click(object sender, RoutedEventArgs e)
        {
            SubmitCreate();
        }

        private void SubmitCreate()
        {
            if (TypeListBox.SelectedItem is not PageTypeOption option)
            {
                return;
            }

            var request = new NewTabCreateRequest();

            if (option.IsTextType)
            {
                var prefix = string.IsNullOrWhiteSpace(NameInput.Prefix) ? option.DefaultName : NameInput.Prefix;
                var suffix = string.IsNullOrWhiteSpace(NameInput.Suffix) ? "txt" : NameInput.Suffix;
                suffix = suffix.StartsWith('.') ? suffix : "." + suffix;

                request.TextPrefix = prefix;
                request.TextExtension = suffix;
                request.Title = $"{prefix}{suffix}";
            }
            else
            {
                request.Title = option.RequireNameInput
                    ? (string.IsNullOrWhiteSpace(NameInput.SingleName) ? option.DefaultName : NameInput.SingleName)
                    : option.DefaultName;
            }

            CreateRequested?.Invoke(option.Definition, request);
            RequestClose();
        }

        private void RequestClose()
        {
            if (_isClosing || !IsLoaded)
            {
                return;
            }

            _isClosing = true;
            IsHitTestVisible = false;
            Visibility = Visibility.Hidden;

            if (Owner is MainWindow main)
            {
                main.CloseCreateTabWindowFromChild(this);
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsVisible)
                {
                    Close();
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosing = true;
            base.OnClosed(e);
        }
    }
}
