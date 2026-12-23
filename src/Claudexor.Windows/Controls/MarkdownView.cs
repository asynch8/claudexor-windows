using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Claudexor.Windows.Controls;

/// <summary>A selectable, bounded prose renderer. HTML is always treated as text.</summary>
public sealed class MarkdownView : RichTextBox
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MarkdownView), new PropertyMetadata("", Changed));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    private static readonly Regex InlineTokens = new(@"(\*\*[^*\r\n]+\*\*|`[^`\r\n]+`)", RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
    public MarkdownView()
    {
        IsReadOnly = true; BorderThickness = new Thickness(0); Padding = new Thickness(0);
        Background = Brushes.Transparent; FontSize = 14;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        SetResourceReference(ForegroundProperty, "Foreground");
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Document = new FlowDocument { PagePadding = new Thickness(0) };
    }
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((MarkdownView)d).Render();
    private void Render()
    {
        var doc = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 14, ColumnWidth = double.PositiveInfinity };
        var text = Text ?? "";
        if (text.Length > 100_000) text = text[..100_000] + "\n\n[Output truncated for display]";
        var code = false; var codeLines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (code) { AddCode(); code = false; } else code = true;
                continue;
            }
            if (code) { codeLines.Add(raw); continue; }
            if (string.IsNullOrWhiteSpace(raw)) { doc.Blocks.Add(new Paragraph { Margin = new Thickness(0, 0, 0, 7), FontSize = 1 }); continue; }
            var line = raw;
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 3), LineHeight = 22 };
            var heading = line.TakeWhile(c => c == '#').Count();
            if (heading is > 0 and <= 6 && line.Length > heading && line[heading] == ' ')
            { paragraph.FontSize = Math.Max(14, 22 - heading * 2); paragraph.FontWeight = FontWeights.SemiBold; paragraph.Margin = new Thickness(0, 5, 0, 8); line = line[(heading + 1)..]; }
            else if (line.StartsWith("- ") || line.StartsWith("* ")) line = "• " + line[2..];
            try
            {
                foreach (var token in InlineTokens.Split(line))
                {
                    if (token.StartsWith("**") && token.EndsWith("**") && token.Length > 4) paragraph.Inlines.Add(new Bold(new Run(token[2..^2])));
                    else if (token.StartsWith('`') && token.EndsWith('`') && token.Length > 2)
                    {
                        var run = new Run(token[1..^1]) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12 };
                        run.SetResourceReference(TextElement.BackgroundProperty, "Code"); paragraph.Inlines.Add(run);
                    }
                    else paragraph.Inlines.Add(new Run(token));
                }
            }
            catch (RegexMatchTimeoutException) { paragraph.Inlines.Clear(); paragraph.Inlines.Add(new Run(line)); }
            doc.Blocks.Add(paragraph);
        }
        if (code) AddCode();
        Document = doc;
        void AddCode()
        {
            var block = new Paragraph(new Run(string.Join('\n', codeLines))) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Padding = new Thickness(10), Margin = new Thickness(0, 5, 0, 8) };
            block.SetResourceReference(TextElement.BackgroundProperty, "Code"); doc.Blocks.Add(block); codeLines.Clear();
        }
    }
}
