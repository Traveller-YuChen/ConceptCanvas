using ConceptCanvas.Shell;
using ConceptCanvas.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.Dialogs
{
    public partial class NewTabWindow : Window
    {
        private sealed class PageTypeOption
        {
            public string Name { get; init; } = string.Empty;
            public PageDefinition Definition { get; init; } = PageDefinition.OtherPage;
            public string DefaultName { get; init; } = "新页面";
            public bool RequireNameInput { get; init; } = true;
            public bool PreviewStart => Definition == PageDefinition.StyleManager;
            public bool Preview => Definition != PageDefinition.ResourceManager && Definition != PageDefinition.Canvas && !IsTextType && Definition != PageDefinition.StartPage;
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
            TypeListBox.Items.Add(new PageTypeOption { Name = "主页", Definition = PageDefinition.StartPage, DefaultName = "主页", RequireNameInput = false });
            TypeListBox.Items.Add(new PageTypeOption { Name = "画布", Definition = PageDefinition.Canvas, DefaultName = "画布" });
            TypeListBox.Items.Add(new PageTypeOption { Name = "文本", Definition = PageDefinition.Text, DefaultName = "new-text" });
            TypeListBox.Items.Add(new PageTypeOption { Name = "资源管理器", Definition = PageDefinition.ResourceManager, DefaultName = "资源管理器", RequireNameInput = false });
            TypeListBox.Items.Add(new PageTypeOption { Name = "样式管理器 · 预览", Definition = PageDefinition.StyleManager, DefaultName = "样式管理器 · 预览", RequireNameInput = false });
            TypeListBox.Items.Add(new PageTypeOption { Name = "测试页 · 预览", Definition = PageDefinition.TestPage, DefaultName = "测试页 · 预览" });
            TypeListBox.Items.Add(new PageTypeOption { Name = "其他 · 预览", Definition = PageDefinition.OtherPage, DefaultName = "新页面" });

            TypeListBox.SelectedIndex = 2;
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            Activate();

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

            PageHeading.Text = option.Name;
            CreateAction.Content = option.Preview ? "打开预览" : option.RequireNameInput ? "创建" : "打开主页";
            NameLabel.Visibility = option.RequireNameInput ? Visibility.Visible : Visibility.Collapsed;
            NameLabel.Text = option.IsTextType ? "文件名与扩展名" : option.Definition == PageDefinition.Canvas ? "画布名称（.ccanvas）" : "名称";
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
                    NameInput.Suffix = "md";
                }

                TypeSettingHint.Text = "记录灵感、整理设定，或撰写独立的文本。";
            }
            else if (option.RequireNameInput)
            {
                NameInput.SingleName = option.DefaultName;
                TypeSettingHint.Text = option.Definition.Type == PageType.canvas
                    ? "用节点和连线梳理人物、地点与事件。"
                    : "输入显示在标签栏中的名称。";
            }
            else
            {
                TypeSettingHint.Text = "返回主页，新建页面或打开本地文件。";
            }

            if (option.Preview) TypeSettingHint.Text = "此页面仍在开发中，仅供预览。";
            if (option.RequireNameInput) NameInput.FocusPrimary();
        }

        private void CancelCreate(object sender, RoutedEventArgs e) => RequestClose();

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
                var suffix = string.IsNullOrWhiteSpace(NameInput.Suffix) ? "md" : NameInput.Suffix;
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
