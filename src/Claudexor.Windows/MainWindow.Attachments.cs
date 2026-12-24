using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Claudexor.Client;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public partial class MainWindow
{
    /// <summary>Ports ComposerAttachments.swift lanes: explicit pool or available Auto lanes for the current intent.</summary>
    private AttachmentContext CurrentAttachmentContext()
    {
        string[]? pool;
        try { pool = TurnOptions.ExplicitPool(optionValues); }
        catch (GatewayException ex) { return new(true, [], ex.Message); }
        if (gateway?.LastHarnesses is not { } snapshot)
            return new(pool is not null, [], "Harness capabilities have not loaded yet. Reconnect, or recheck in Settings → Harnesses.");
        var intent = AttachmentAdmission.RequiredIntent(Model.Mode.ToLowerInvariant(), optionValues.GetValueOrDefault("strategy"));
        return new(pool is not null, AttachmentAdmission.Lanes(snapshot, intent, pool));
    }

    private async Task RefreshHarnessesAsync(GatewayClient client)
    {
        // A successful read notifies the composer through HarnessesChanged.
        try { await client.ReadHarnessesAsync(ct: lifetime.Token); }
        catch (Exception ex) when (ex is GatewayException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            // Without manifest truth Attach stays disabled and explains why.
        }
    }

    private void Attach_Click(object sender, RoutedEventArgs e)
    {
        if (!Model.CanAttach) { Model.AttachmentNotice = Model.AttachHelp; return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, CheckFileExists = true, Title = "Attach files or images" };
        if (dialog.ShowDialog(this) == true) _ = StageAttachmentsAsync(dialog.FileNames.Select(AttachmentSource.File).ToArray());
    }

    /// <summary>Metadata admission and bounded reads run off the UI thread; results publish only into the originating composer.</summary>
    internal async Task StageAttachmentsAsync(IReadOnlyList<AttachmentSource> sources)
    {
        if (sources.Count == 0) return;
        if (!Model.CanAttach) { Model.AttachmentNotice = Model.AttachHelp; return; }
        var context = CurrentAttachmentContext();
        // Admission used this connection's manifests; a reconnect meanwhile discards the result.
        var lease = Model.BeginAttachments(gateway);
        var existing = Model.AttachmentDescriptors;
        AttachmentStagingResult? staged = null;
        try { staged = await Task.Run(() => AttachmentStager.Stage(sources, existing, context.ExplicitPool, context.Lanes, lease.Token), lease.Token); }
        catch (OperationCanceledException) { }
        Model.FinishAttachments(lease, staged, gateway);
    }

    // Settings → Harnesses and account checks read harnesses directly; every snapshot must reach the composer.
    private void OnHarnessesChanged(GatewayClient client) =>
        Dispatcher.BeginInvoke(() => { if (ReferenceEquals(client, gateway)) Model.RefreshAttachments(); });

    private void CancelAttachments_Click(object sender, RoutedEventArgs e) => Model.CancelAttachments("Attachment preparation cancelled.");

    private void RemoveAttachment_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AttachmentChip chip) { Model.Attachments.Remove(chip); Prompt.Focus(); }
    }

    // Preview events: the TextBox would otherwise claim file drops as text.
    private void Composer_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = Model.CanAttach ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Composer_PreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Handled = true;
        _ = StageAttachmentsAsync(Sources(paths));
    }

    /// <summary>Ctrl+V / Shift+Insert: files and images become attachments; text pastes normally.</summary>
    private void Prompt_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var paste = (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) || (e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.Shift);
        if (!paste) return;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                e.Handled = true;
                _ = StageAttachmentsAsync(Sources(Clipboard.GetFileDropList().Cast<string>()));
            }
            else if (!Clipboard.ContainsText() && ClipboardPng() is { } png)
            {
                e.Handled = true;
                _ = StageAttachmentsAsync([AttachmentSource.PastedImage(png)]);
            }
        }
        catch (System.Runtime.InteropServices.ExternalException) { Model.AttachmentNotice = "The clipboard is in use by another program. Try pasting again."; e.Handled = true; }
    }

    private static AttachmentSource[] Sources(IEnumerable<string> paths) => [.. paths.Select(AttachmentSource.File)];

    // Prefer the lossless PNG stream that browsers and Snipping Tool publish; fall back to the device-independent bitmap.
    private static byte[]? ClipboardPng()
    {
        if (Clipboard.GetData("PNG") is MemoryStream stream) return stream.ToArray();
        if (!Clipboard.ContainsImage() || Clipboard.GetImage() is not { } image) return null;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
