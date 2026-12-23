using System.Windows;
using System.Windows.Controls;
using Claudexor.Windows.Presentation;

namespace Claudexor.Windows;

public sealed class AccountsView : StackPanel
{
    public AccountsView(WorkspaceModel model)
    {
        Children.Add(Ui.Label("Accounts", 15, true));
        Children.Add(Ui.Rule());
        if (!model.IsPreview)
        {
            Children.Add(Ui.Caption(model.Ready ? "Account and quota loading is not yet connected in this port." : "Accounts and quota are unavailable while the engine is offline."));
            return;
        }
        Children.Add(Ui.Caption("UI preview · sample accounts and usage"));
        foreach (var (name, usage, tint) in new[] { ("Codex default", 9, "Codex"), ("Claude default", 28, "Claude"), ("Cursor default", -1, "Accent") })
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 12) };
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(40) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(65) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(20) });
            var panel = new StackPanel();
            var title = Ui.Label("●  " + name, 13, true); title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(title);
            panel.Children.Add(Ui.Caption(usage < 0 ? "Quota unknown" : $"{usage}% used · Subscription"));
            row.Children.Add(panel);
            var enabled = new CheckBox { IsChecked = true, IsEnabled = false, ToolTip = "Account changes are not connected in preview." };
            Grid.SetColumn(enabled, 1); row.Children.Add(enabled);
            var manage = new Button { Content = "Manage", FontSize = 11, Padding = new Thickness(4), IsEnabled = false, ToolTip = "Account login is not ported yet." };
            Grid.SetColumn(manage, 2); row.Children.Add(manage);
            var remove = new Button { Content = new Controls.Symbol { Kind = "trash", Width = 13, Height = 13 }, IsEnabled = false, Padding = new Thickness(1), ToolTip = "Account deletion is not ported yet." };
            Grid.SetColumn(remove, 3); row.Children.Add(remove);
            Children.Add(row);
        }
        Children.Add(Ui.Rule()); Children.Add(Ui.Label("Add another account", 13, true));
        var add = new Grid { Margin = new Thickness(0, 5, 0, 10) };
        add.ColumnDefinitions.Add(new() { Width = new GridLength(120) }); add.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        add.Children.Add(Ui.Choice(["Claude", "Codex", "Cursor", "Antigravity"], "Claude"));
        var input = new TextBox { ToolTip = "name (optional, e.g. Work)", Margin = new Thickness(8, 0, 0, 0) }; Grid.SetColumn(input, 1); add.Children.Add(input); Children.Add(add);
        Children.Add(new Button { Content = "Add & log in", Style = (Style)FindResource("PrimaryButton"), IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "Account login is not ported yet." });
        Children.Add(new CheckBox { Content = "Auto-switch accounts at quota limit", IsEnabled = false, Margin = new Thickness(0, 18, 0, 6) });
        Children.Add(Ui.Caption("When one account hits quota, runs continue on another registered account."));
    }
}
