using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.ResourceManagement;

// Notices retain a scoped dialog. Normal browsing embeds the same pane in the current page.
public partial class RecycleWindow : Window
{
    private readonly ArchivePane _pane;
    internal Task Pending => _pane.Pending;
    internal ListBox Entries => _pane.Entries;
    internal Button Copy => _pane.Copy;
    internal Button Swap => _pane.Swap;
    internal Button Fix => _pane.Fix;
    internal Button Audit => _pane.Audit;

    internal RecycleWindow(ResourceManager manager, string? warning = null, bool versions = false)
    {
        InitializeComponent();
        Content = _pane = new ArchivePane(manager, warning, versions);
        Title = _pane.Heading.Text;
        Closing += (_, e) => e.Cancel = _pane.Restoring;
    }
}
