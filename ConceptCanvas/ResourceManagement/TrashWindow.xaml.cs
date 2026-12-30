using System.Windows;

namespace ConceptCanvas.ResourceManagement;

public partial class TrashWindow : Window
{
    internal TrashWindow(ResourceStore.TrashPlan[] plans)
    {
        InitializeComponent();
        Heading.Text = $"将 {plans.Length} 张全局原图移入回收站？";
        Items.ItemsSource = plans;
    }

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
