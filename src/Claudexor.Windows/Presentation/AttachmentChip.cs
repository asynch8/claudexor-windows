using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Claudexor.Client;

namespace Claudexor.Windows.Presentation;

/// <summary>Composer presentation of one admitted attachment; previews decode at bounded size.</summary>
public sealed class AttachmentChip(PendingAttachment attachment)
{
    public PendingAttachment Attachment { get; } = attachment;
    public string Name => Attachment.Name;
    public bool IsImage => Attachment.Kind == "image";
    public bool IsFile => !IsImage;
    public string Detail => $"{Attachment.Mime} · {AttachmentAdmission.FormatBytes(Attachment.Data.LongLength)}";
    public string RemoveHelp => "Remove " + Name;
    private ImageSource? thumbnail, preview;
    public ImageSource? Thumbnail => thumbnail ??= Decode(56);
    public ImageSource? Preview => preview ??= Decode(360);

    // A corrupt or unsupported image still uploads; the engine owns validation, the chip just omits its preview.
    private ImageSource? Decode(int width)
    {
        if (!IsImage) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.StreamSource = new MemoryStream(Attachment.Data, writable: false);
            image.EndInit(); image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException or IOException) { return null; }
    }
}
