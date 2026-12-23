using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Claudexor.Client;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public partial class MainWindow
{
    private async Task ChangeThreadDefaultAsync(string key, string? wireValue, Action apply)
    {
        if (Model.IsPreview || Model.Selected is null) { apply(); return; }
        if (gateway is not { } client || Model.Loading || Model.Submitting) return;
        var row = Model.Selected;
        Model.Submitting = true;
        try
        {
            var patch = new Dictionary<string, string?> { [key] = wireValue };
            if (key == "primaryHarness") patch["credentialProfileId"] = null;
            var result = await client.UpdateThreadAsync(row.Id, patch, lifetime.Token);
            if (ReferenceEquals(gateway, client))
            {
                row.UpdatedAt = Timestamp(result, "updatedAt") ?? row.UpdatedAt;
                Model.RefreshFilters();
                if (ReferenceEquals(Model.Selected, row)) apply();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        { Model.Status = ex is GatewayException ? ex.Message : "Thread preference could not be saved. Reopen the thread to refresh it."; }
        finally { Model.Submitting = false; }
    }

    private async Task MutateThreadAsync(ThreadRow row, string action)
    {
        if (gateway is not { } client || Model.IsPreview) return;
        string? title = null;
        if (action == "Rename…")
        {
            var entry = new TextBox { Text = row.Title, Margin = new Thickness(0, 0, 0, 16) };
            var save = new Button { Content = "Save", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(entry); panel.Children.Add(save);
            var dialog = new Window { Owner = this, Title = "Rename thread", Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
            dialog.SetResourceReference(BackgroundProperty, "Base");
            save.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(entry.Text)) dialog.DialogResult = true; };
            dialog.Loaded += (_, _) => { entry.Focus(); entry.SelectAll(); };
            if (dialog.ShowDialog() != true) return;
            title = entry.Text.Trim();
        }
        try
        {
            JsonElement result = action switch
            {
                "restore" => await client.RestoreThreadAsync(row.Id, lifetime.Token),
                "Move to Trash" => await client.TrashThreadAsync(row.Id, lifetime.Token),
                "Rename…" => await client.UpdateThreadAsync(row.Id, new { title }, lifetime.Token),
                _ => await client.UpdateThreadAsync(row.Id, new { state = action == "Archive" ? "closed" : "active" }, lifetime.Token)
            };
            if (!ReferenceEquals(gateway, client)) return;
            var state = Text(result, "state") ?? throw new GatewayException("The engine returned an invalid thread state.");
            var wasSelected = ReferenceEquals(Model.Selected, row);
            row.Title = Text(result, "title") ?? row.Title; row.State = state;
            row.UpdatedAt = Timestamp(result, "updatedAt") ?? row.UpdatedAt;
            Model.Threads.Remove(row); Model.Archived.Remove(row); Model.Trash.Remove(row);
            if (Text(result, "trashedAt") is not null) Model.Trash.Insert(0, row);
            else if (state == "closed") Model.Archived.Insert(0, row);
            else Model.Threads.Insert(0, row);
            if (wasSelected)
            {
                if (action == "Move to Trash") NewThread_Click(this, new RoutedEventArgs());
                else { Model.Selected = row; Model.RefreshSelection(); }
            }
            NoThreads.Visibility = Model.Threads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Model.Status = action == "Move to Trash" ? "Thread moved to recoverable trash." : "Thread updated.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        { Model.Status = ex is GatewayException ? ex.Message : "Thread update could not be confirmed. Reconnect to refresh its state."; }
    }
}
