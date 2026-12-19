using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using SeekAndDecode.App.Views;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Toolbar of Files and Conversion shows icons only; the tooltip has the name in bold and the full text under it (decision M6-7).</summary>
public class ToolbarIconTests
{
    /// <summary>The lines of a tooltip made of a title and a text.</summary>
    internal static IReadOnlyList<string?> TipLines(Control control) =>
        [.. Assert.IsType<StackPanel>(ToolTip.GetTip(control)).Children.OfType<TextBlock>().Select(t => t.Text)];

    [AvaloniaFact]
    public void Every_tool_shows_an_icon_and_its_name_in_bold_in_the_tooltip()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Window.UpdateLayout();
        var toolbar = host.Window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "FunctionsToolbar");
        var tools = ((WrapPanel)toolbar.Child!).Children.OfType<ContentControl>()
            .Where(b => b.Name != "ExportListButton").ToList();

        Assert.Equal(["Rename", "Name alerts", "Versioning", "Convert", "Add to Slideshow", "Copy to...", "Move to...", "Compare frames", "Analyse selected", "Remove from list"],
            tools.Select(AutomationProperties.GetName));
        Assert.All(tools, tool =>
        {
            Assert.IsType<IconPath>(tool.Content);
            Assert.Empty(tool.GetVisualDescendants().OfType<TextBlock>());
            ToolTip.SetIsOpen(tool, true); // the bound texts follow the button once the tooltip shows
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var tip = Assert.IsType<StackPanel>(ToolTip.GetTip(tool));
            var lines = tip.Children.OfType<TextBlock>().ToList();
            Assert.Equal(2, lines.Count);
            Assert.Equal(AutomationProperties.GetName(tool), lines[0].Text);
            Assert.Equal(FontWeight.Bold, lines[0].FontWeight);
            Assert.False(string.IsNullOrWhiteSpace(lines[1].Text), AutomationProperties.GetName(tool));
            ToolTip.SetIsOpen(tool, false);
        });

        // Export list opens a menu and keeps its text (decision M6-7)
        Assert.Contains(toolbar.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Export list");
    }
}
