using System.Windows;
using System.Windows.Media;

namespace Claudexor.Windows.Controls;

// Small outline glyphs use a shared 24-unit grid, mirroring the SF Symbol roles upstream.
public sealed class Symbol : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Symbol), new FrameworkPropertyMetadata("chat", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Symbol), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Symbol() { Width = 18; Height = 18; IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        var path = Kind switch
        {
            "chat" => "M3,4 L16,4 Q18,4 18,6 L18,13 Q18,15 16,15 L8,15 4,19 4,15 Q2,15 2,13 L2,6 Q2,4 3,4 M8,8 L14,8 M8,11 L13,11 M20,9 L22,9 22,20 18,17 12,17",
            "compose" => "M14,4 L5,4 Q3,4 3,6 L3,19 Q3,21 5,21 L18,21 Q20,21 20,19 L20,11 M11,13 L10,17 14,16 22,8 18,4 Z M16,6 L20,10",
            "workspace" => "M4,3 L20,3 Q22,3 22,5 L22,19 Q22,21 20,21 L4,21 Q2,21 2,19 L2,5 Q2,3 4,3 M15,3 L15,21",
            "settings" => "M9,2 L15,2 16,6 20,6 23,11 20,14 20,18 15,21 12,18 8,20 3,17 4,13 1,10 4,5 8,6 Z M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12",
            "moon" => "M19,16 A9,9 0 1 1 8,3 A8,8 0 0 0 19,16 M17,2 L17,8 M14,5 L20,5",
            "folder" => "M2,6 L9,6 11,8 22,8 22,20 2,20 Z M2,6 L2,4 9,4 11,6 21,6",
            "chevron" => "M6,9 L12,15 18,9",
            "tune" => "M3,5 L9,5 M13,5 L21,5 M3,12 L15,12 M19,12 L21,12 M3,19 L5,19 M9,19 L21,19 M9,2 L9,8 13,8 13,2 Z M15,9 L15,15 19,15 19,9 Z M5,16 L5,22 9,22 9,16 Z",
            "attach" => "M8,14 L15,7 Q18,4 20,7 Q22,9 19,12 L10,21 Q6,24 3,20 Q1,17 4,14 L15,3 Q20,-1 23,4",
            "camera" => "M3,7 L7,7 9,4 15,4 17,7 21,7 21,20 3,20 Z M16,13 A4,4 0 1 1 8,13 A4,4 0 1 1 16,13",
            "check" => "M4,12 L9,17 20,6",
            "terminal" => "M4,6 L10,12 4,18 M13,18 L21,18",
            "cpu" => "M5,5 L19,5 19,19 5,19 Z M8,8 L16,8 16,16 8,16 Z M8,1 L8,5 M12,1 L12,5 M16,1 L16,5 M8,19 L8,23 M12,19 L12,23 M16,19 L16,23 M1,8 L5,8 M1,12 L5,12 M1,16 L5,16 M19,8 L23,8 M19,12 L23,12 M19,16 L23,16",
            "refresh" => "M20,8 A9,9 0 1 0 21,15 M20,2 L20,8 14,8",
            "person" => "M16,6 A4,4 0 1 1 8,6 A4,4 0 1 1 16,6 M4,22 L4,19 Q4,13 12,13 Q20,13 20,19 L20,22",
            "network" => "M3,8 Q12,0 21,8 M6,12 Q12,6 18,12 M9,16 Q12,13 15,16 M12,20 L12,21",
            "archive" => "M3,3 L21,3 21,8 3,8 Z M5,8 L5,21 19,21 19,8 M9,12 L15,12",
            "trash" => "M3,5 L21,5 M9,5 L9,2 15,2 15,5 M6,5 L7,22 17,22 18,5 M10,9 L10,18 M14,9 L14,18",
            "plus" => "M12,4 L12,20 M4,12 L20,12",
            "close" => "M6,6 L18,18 M18,6 L6,18",
            _ => "M5,5 L19,5 19,19 5,19 Z"
        };
        dc.PushTransform(new ScaleTransform(ActualWidth / 24, ActualHeight / 24));
        dc.DrawGeometry(null, new Pen(Stroke, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(path));
        dc.Pop();
    }
}
