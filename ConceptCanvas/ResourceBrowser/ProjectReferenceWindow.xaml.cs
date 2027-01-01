using System.Windows;

namespace ConceptCanvas.ResourceManagement;

public partial class ProjectReferenceWindow : Window
{
    private readonly string _project;
    private readonly ImageResource _item;
    private readonly bool _edit;

    internal ProjectReferenceWindow(string project, ImageResource item, bool edit, string[] folders)
    {
        InitializeComponent();
        _project = project;
        _item = item;
        _edit = edit;
        Title = edit ? "编辑项目别名" : "添加到项目";
        ImageName.Text = item.Caption;
        ImageName.ToolTip = item.Caption;
        Destination.Items.Add("项目资源库");
        foreach (string path in folders) Destination.Items.Add("项目资源库/" + path);
        Destination.SelectedIndex = edit ? Array.IndexOf(folders,item.Folder)+1 : 0;
        Destination.IsEnabled = !edit;
        CustomFolder.Visibility = edit ? Visibility.Collapsed : Visibility.Visible;
        Alias.Text = item.Alias;
        Loaded += (_,_) => { if (edit) Alias.Focus(); else Destination.Focus(); };
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        string folder = _edit ? _item.Folder : Destination.SelectedIndex == 0 ? "" :
            ((string)Destination.SelectedItem)["项目资源库/".Length..];
        if (!_edit && !string.IsNullOrWhiteSpace(Subfolder.Text))
            folder = (folder + "/" + Subfolder.Text.Trim()).Trim('/');
        try
        {
            ResourceManager.Shared.Store.Link(_project,_item.Id,folder,Alias.Text,_edit);
            DialogResult = true;
        }
        catch (Exception ex) { Error.Text = ex.Message; }
    }
}
