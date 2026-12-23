using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Claudexor.Windows.Presentation;

public static class Appearance
{
    public static string Mode { get; private set; } = "Dark";
    public static void Apply(string mode)
    {
        Mode = mode;
        var light = mode == "Light" || (mode == "System" && (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) as int? ?? 0) == 1);
        var values = new Dictionary<string, string>
        {
            ["Base"] = light ? "#F3F4F5" : "#151619", ["Raised"] = light ? "#FFFFFF" : "#34373D",
            ["RaisedHi"] = light ? "#F6F7F8" : "#40434B", ["Code"] = light ? "#F7F7F9" : "#0F1013",
            ["Chrome"] = light ? "#E8EAEE" : "#222429", ["Foreground"] = light ? "#23252B" : "#E9E9EC",
            ["Secondary"] = light ? "#666974" : "#A1A2AA", ["Hairline"] = light ? "#14000000" : "#14FFFFFF",
            ["Stroke"] = light ? "#2E000000" : "#2EFFFFFF", ["Accent"] = light ? "#4266B8" : "#7391D1",
            ["AccentSolid"] = light ? "#335CB3" : "#4D73C7", ["Selection"] = light ? "#2E4266B8" : "#2E7391D1",
            ["UserBubble"] = light ? "#CCDBFA" : "#38476B", ["Positive"] = light ? "#1C9C59" : "#57CF87",
            ["Caution"] = light ? "#A5761A" : "#F7BD54", ["Codex"] = light ? "#0D8C73" : "#38B899",
            ["Claude"] = light ? "#C76642" : "#DE7D5C"
        };
        foreach (var (key, value) in values) Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
    }
}
