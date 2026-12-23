using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Claudexor.Client;
using Claudexor.Windows.Controls;

namespace Claudexor.Windows;

public partial class MainWindow
{
    private void ShowProjectMenu(Button target, string? requestedMode = null)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        foreach (var project in Model.Projects.Where(p => requestedMode is null || p != "No project"))
        {
            var item = new MenuItem { Header = project, IsCheckable = true, IsChecked = project == Model.Project };
            item.Click += (_, _) => { Model.Project = project; Model.Mode = Model.HasProject ? requestedMode ?? "Agent" : "Ask"; Model.Status = ""; };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Add project…", IsEnabled = !Model.Loading && !Model.Submitting };
        add.Click += (_, _) => AddProject(requestedMode);
        menu.Items.Add(add); menu.IsOpen = true;
    }

    private void AddProject(string? requestedMode)
    {
        if (Model.Selected is not null) return;
        if (Model.IsPreview) { Model.Status = "Project registration requires a connected engine. Preview uses sample projects."; return; }
        if (ConnectedGateway is not { } client) { Model.Status = "Connect to the engine before adding a project."; return; }
        var path = new TextBox { MinHeight = 32, Margin = new Thickness(0, 8, 0, 8) };
        AutomationProperties.SetName(path, "Project folder path");
        var browse = new Button { Content = "Browse…", HorizontalAlignment = HorizontalAlignment.Left };
        var message = Ui.Caption("Choose an existing folder on the engine host. For WSL or remote engines, enter the path used by that host.");
        var error = Ui.Caption("");
        var save = new Button { Content = "Add project", IsDefault = true, IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(cancel); buttons.Children.Add(save);
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(message); panel.Children.Add(path); panel.Children.Add(browse); panel.Children.Add(error); panel.Children.Add(buttons);
        var dialog = new Window { Owner = this, Title = "Add project", Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        dialog.SetResourceReference(BackgroundProperty, "Base");
        var registering = false;
        dialog.Closing += (_, e) => { if (registering) e.Cancel = true; };
        path.TextChanged += (_, _) => save.IsEnabled = path.IsEnabled && !string.IsNullOrWhiteSpace(path.Text);
        browse.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose an existing project folder" };
            if (picker.ShowDialog(dialog) == true) path.Text = picker.FolderName;
        };
        save.Click += async (_, _) =>
        {
            registering = true;
            save.IsEnabled = false; path.IsEnabled = false; browse.IsEnabled = false; cancel.IsEnabled = false;
            try
            {
                var project = await client.RegisterProjectAsync(path.Text, lifetime.Token);
                if (!ReferenceEquals(gateway, client)) { error.Text = "The connection changed. Reconnect to refresh projects."; return; }
                var label = project.Name + " — " + project.Root;
                projects[label] = project;
                if (!Model.Projects.Contains(label)) Model.Projects.Add(label);
                Model.Project = label; Model.Mode = requestedMode ?? "Agent";
                Model.Status = "Project added.";
                registering = false;
                dialog.DialogResult = true;
            }
            catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
            {
                error.Text = ex is GatewayException ? ex.Message : "Registration could not be confirmed. Reconnect to refresh projects before retrying.";
            }
            finally
            {
                registering = false;
                path.IsEnabled = true; browse.IsEnabled = true; cancel.IsEnabled = true;
                save.IsEnabled = !string.IsNullOrWhiteSpace(path.Text);
            }
        };
        dialog.Loaded += (_, _) => path.Focus();
        dialog.ShowDialog();
    }
}
