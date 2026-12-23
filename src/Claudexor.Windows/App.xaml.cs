using System.Windows;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        Appearance.Apply(args.Contains("--light") ? "Light" : "Dark");
        var preview = args.Contains("--preview");
        var window = new MainWindow(preview);
        MainWindow = window;
        if (args.Contains("--verify-ui"))
        {
            if (!preview) throw new ArgumentException("UI checks require --preview.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var report = UiSmokeChecks.Run(window) + await Claudexor.Windows.MainWindow.RunExecutionChecksAsync() + await AccountsWindow.RunChecksAsync();
            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/ui-checks.txt", report);
            Shutdown(); return;
        }
        if (args.Contains("--empty")) window.Model.NewThread();
        if (args.Contains("--workspace")) window.ShowWorkspace(true);
        var render = Array.IndexOf(args, "--render");
        if (render >= 0)
        {
            if (!preview || render + 1 >= args.Length) throw new ArgumentException("--render requires --preview and an output PNG path.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            FrameworkElement surface = (FrameworkElement)window.Content;
            double width = args.Contains("--workspace") ? 1440 : args.Contains("--narrow") ? 850 : 1180;
            double height = 800;
            if (args.Contains("--harnesses")) { var settings = new SettingsWindow(window, "http://127.0.0.1:62717", ""); settings.ShowHarnessPreview(); surface = (FrameworkElement)settings.Content; width = 900; height = 900; }
            else if (args.Contains("--settings")) { surface = (FrameworkElement)new SettingsWindow(window, "", "").Content; width = 820; height = 660; }
            else if (args.Contains("--options")) { surface = PopupSurface(new ComposerOptions(window.Model, [])); width = 380; height = 650; }
            else if (args.Contains("--accounts")) { surface = PopupSurface(new AccountsView(window.Model)); width = 400; height = 530; }
            surface.Measure(new Size(width, height)); surface.Arrange(new Rect(0, 0, width, height)); surface.UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var path = Path.GetFullPath(args[render + 1]); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(path)) encoder.Save(stream);
            Shutdown(); return;
        }
        window.Show();
    }

    private static System.Windows.Controls.Border PopupSurface(UIElement child)
    {
        var border = new System.Windows.Controls.Border { Child = child, Padding = new Thickness(16), CornerRadius = new CornerRadius(16) };
        border.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Chrome");
        System.Windows.Documents.TextElement.SetFontFamily(border, new FontFamily("Segoe UI"));
        System.Windows.Documents.TextElement.SetFontSize(border, 13);
        return border;
    }
}
