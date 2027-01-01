using System.Windows;

namespace ConceptCanvas.ResourceManagement;

public partial class FolderConflictWindow : Window
{
    internal FolderChoice Choice { get; private set; }
    internal FolderConflictWindow(string path)
    {
        InitializeComponent();
        Destination.Text = path;
    }

    private void Select(FolderChoice choice) { Choice = choice; DialogResult = true; }
    private void Merge(object sender, RoutedEventArgs e) => Select(FolderChoice.Merge);
    private void Rename(object sender, RoutedEventArgs e) => Select(FolderChoice.Rename);
    private void Skip(object sender, RoutedEventArgs e) => Select(FolderChoice.Skip);
}
