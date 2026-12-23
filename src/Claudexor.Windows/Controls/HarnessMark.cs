using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Claudexor.Windows.Controls;

/// <summary>Original upstream vector marks, retaining their viewBox and family tint.</summary>
public sealed class HarnessMark : Viewbox
{
    public static readonly DependencyProperty FamilyProperty = DependencyProperty.Register(nameof(Family), typeof(string), typeof(HarnessMark), new PropertyMetadata("Codex", Changed));
    public string Family { get => (string)GetValue(FamilyProperty); set => SetValue(FamilyProperty, value); }
    private static readonly Lazy<Dictionary<string, Mark>> Marks = new(() =>
    {
        using var stream = Application.GetResourceStream(new Uri("/Claudexor.Windows;component/Resources/harness-marks.json", UriKind.Relative))!.Stream;
        return JsonSerializer.Deserialize<Dictionary<string, Mark>>(stream)!;
    });
    public HarnessMark() { Width = 14; Height = 14; Stretch = Stretch.Uniform; Update(); }
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((HarnessMark)d).Update();
    private void Update()
    {
        var key = Family.ToLowerInvariant();
        if (!Marks.Value.TryGetValue(key, out var mark))
        {
            var symbol = new Symbol { Kind = "terminal" }; symbol.SetResourceReference(Symbol.StrokeProperty, "Accent"); Child = symbol; return;
        }
        var path = new Path { Data = Geometry.Parse(mark.Path) };
        path.SetResourceReference(Shape.FillProperty, key == "claude" ? "Claude" : key == "codex" ? "Codex" : "Accent");
        var canvas = new Canvas { Width = mark.Width, Height = mark.Height }; canvas.Children.Add(path); Child = canvas;
    }
    private sealed record Mark(double Width, double Height, string Path);
}
