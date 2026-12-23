using System.Windows;
using System.Windows.Controls;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public sealed class ComposerOptions : ScrollViewer
{
    public ComposerOptions(WorkspaceModel model, Dictionary<string, string> values)
    {
        MaxHeight = 620; VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var panel = new StackPanel(); Content = panel;
        panel.Children.Add(Ui.Label("Harness pool", 13, true));
        panel.Children.Add(Ui.Caption("Best-of runs these; the primary answers in chat"));
        var pool = new WrapPanel();
        foreach (var family in new[] { "Auto", "Codex", "Claude", "Cursor", "OpenCode" })
        {
            var chip = new Button { Margin = new Thickness(0, 3, 6, 5), Padding = new Thickness(9, 5, 9, 5), FontSize = 11 };
            void UpdateChip()
            {
                var included = values.GetValueOrDefault("pool:" + family, "True") == "True";
                chip.Content = (included ? "✓ " : "") + family;
                chip.SetResourceReference(BackgroundProperty, included ? "Selection" : "RaisedHi");
            }
            chip.Click += (_, _) => { values["pool:" + family] = values.GetValueOrDefault("pool:" + family, "True") == "True" ? "False" : "True"; UpdateChip(); };
            UpdateChip(); pool.Children.Add(chip);
        }
        panel.Children.Add(pool); panel.Children.Add(Ui.Caption("Auto routes across every available harness.")); panel.Children.Add(Ui.Rule());
        panel.Children.Add(Ui.Label("Models — per harness for THIS turn", 13, true));
        panel.Children.Add(Ui.Row(model.Harness == "Auto" ? "Primary" : model.Harness, Choice("model", ["Harness default"], "Harness default")));
        panel.Children.Add(Ui.Caption("Model catalogs will come from the connected harness."));
        panel.Children.Add(Ui.Rule());
        var budget = new TextBox { Width = 100, Text = values.GetValueOrDefault("budget", ""), ToolTip = "Empty uses the engine / thread default" };
        budget.TextChanged += (_, _) => values["budget"] = budget.Text;
        panel.Children.Add(Ui.Row("Budget ($)", budget));
        panel.Children.Add(Ui.Row("Web", Choice("web", ["Auto", "Off", "Cached", "Live"], "Auto")));
        panel.Children.Add(Ui.Row("Effort", Choice("effort", ["Harness default"], "Harness default")));
        panel.Children.Add(Ui.Row("Auth route", Choice("auth", ["Thread default", "Auto", "Subscription", "API key"], "Thread default")));
        if (model.HasProject)
        {
            panel.Children.Add(Ui.Rule());
            var workspace = Choice("workspace", ["In-place", "Isolated"], "In-place");
            workspace.IsEnabled = model.Selected is null;
            panel.Children.Add(Ui.Row("Workspace", workspace));
            if (model.Mode == "Agent")
            {
                panel.Children.Add(Ui.Row("Strategy", Choice("strategy", ["Single", "Best-of", "Until-clean", "Create"], "Single")));
                foreach (var label in new[] { "Review changes", "Browser", "Delegate" })
                {
                    var check = new CheckBox { Content = label, IsChecked = values.GetValueOrDefault(label) == "True" };
                    check.Click += (_, _) => values[label] = check.IsChecked.ToString() ?? "False";
                    panel.Children.Add(check);
                }
                panel.Children.Add(Ui.Caption("No internal reviewers unless review is enabled."));
            }
        }
        panel.Children.Add(Ui.Rule());
        panel.Children.Add(Ui.Caption(model.IsPreview ? "UI preview · choices stay in this preview session." : "Options apply to the next turn. Best-of currently uses two candidates."));

        ComboBox Choice(string key, string[] options, string fallback) => Ui.Choice(options, values.GetValueOrDefault(key, fallback), v => values[key] = v);
    }
}
