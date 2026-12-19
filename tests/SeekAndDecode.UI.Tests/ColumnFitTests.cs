using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.UI.Tests;

/// <summary>A double click on the line at the right of a title fits the column to its longest file (spec/40).</summary>
public class ColumnFitTests
{
    private const double Letter = 10;

    private static TestHost Sample()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mov", 10).File(@"D:\M\a_rather_long_name_of_a_file.mp4", 20);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        return host;
    }

    private static double Measure(string text, bool semiBold) => text.Length * Letter * (semiBold ? 2 : 1);

    private static double WidthOf(TestHost host, ListColumn column) =>
        host.ViewModel.Files.Columns.Visible.First(c => c.Column == column).Width;

    private static Thumb Grip(TestHost host, ListColumn column) =>
        host.Window.GetVisualDescendants().OfType<Thumb>().First(t => t.Tag is ListColumn c && c == column);

    private static void DoubleClick(TestHost host, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        for (var i = 0; i < 2; i++)
        {
            host.Window.MouseDown(centre, MouseButton.Left);
            host.Window.MouseUp(centre, MouseButton.Left);
        }

        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void A_double_click_on_the_line_fits_the_longest_text_of_the_files()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Window.UpdateLayout();
        files.Columns.SetWidth(ListColumn.VideoCodec, 300);
        host.Window.UpdateLayout();

        DoubleClick(host, Grip(host, ListColumn.VideoCodec));
        host.Window.UpdateLayout();

        var longest = files.Rows.Where(r => r.IsFile).Max(r => r.CellFor(ListColumn.VideoCodec).Text.Length);
        Assert.InRange(WidthOf(host, ListColumn.VideoCodec), 40, 300 - 1);
        Assert.True(longest > 0);
        Assert.Equal(WidthOf(host, ListColumn.VideoCodec), host.Settings.Current.Ui.Columns.First(c => c.Column == ListColumn.VideoCodec).Width);
    }

    [AvaloniaFact]
    public void The_text_of_the_widest_file_fits_without_being_cut()
    {
        var host = Sample();
        host.Window.UpdateLayout();

        DoubleClick(host, Grip(host, ListColumn.Name));
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var name = host.Window.GetVisualDescendants().OfType<SeekAndDecode.App.Views.AlertNameText>().First(t => t.Inlines?.Text?.StartsWith("a_rather", StringComparison.Ordinal) == true || t.Text?.StartsWith("a_rather", StringComparison.Ordinal) == true);
        Assert.False(name.TextLayout.TextLines[0].HasOverflowed);
    }

    [AvaloniaFact]
    public void The_title_does_not_count_and_a_short_column_can_go_narrower_than_its_title()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.FitColumnToFiles(ListColumn.Size, (t, _) => t.Length);

        var width = WidthOf(host, ListColumn.Size);
        var longest = files.Rows.Where(r => r.IsFile).Max(r => r.CellFor(ListColumn.Size).Text.Length);
        Assert.Equal(Math.Clamp(Math.Ceiling(longest + (2 * ListColumns.CellPadding) + 2d), ListColumns.MinWidth, ListColumns.MaxWidth), width);
    }

    [AvaloniaFact]
    public void The_cells_of_folders_do_not_count()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var seen = new List<string>();

        files.FitColumnToFiles(ListColumn.Size, (t, _) =>
        {
            seen.Add(t);
            return t.Length;
        });

        var folderOnly = files.Rows.Where(r => !r.IsFile).Select(r => r.CellFor(ListColumn.Size).Text).Except(files.Rows.Where(r => r.IsFile).Select(r => r.CellFor(ListColumn.Size).Text));
        Assert.NotEmpty(seen);
        Assert.Empty(seen.Intersect(folderOnly));
    }

    [AvaloniaFact]
    public void The_name_counts_indent_and_icons_and_grows_with_the_longest_name()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var longest = files.Rows.Where(r => r.IsFile).OrderByDescending(r => r.Name.Length).First();

        files.FitColumnToFiles(ListColumn.Name, Measure);

        Assert.True(WidthOf(host, ListColumn.Name) >= (longest.Name.Length * Letter) + longest.Indent.Left + 46);
    }

    [AvaloniaFact]
    public void A_coloured_cell_is_measured_semibold_as_it_is_drawn()
    {
        var host = new TestHost(savedSettings: s => s with
        {
            Highlight = new SeekAndDecode.Core.Media.HighlightSettings
            {
                Rules = new([new SeekAndDecode.Core.Media.HighlightRule(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.IsNot, "nothing", "", "#FF9933")]),
            },
        });
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mov", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var semiBold = false;

        host.ViewModel.Files.FitColumnToFiles(ListColumn.VideoCodec, (t, bold) =>
        {
            semiBold |= bold;
            return t.Length;
        });

        Assert.True(semiBold);
    }

    [AvaloniaFact]
    public void With_no_file_or_no_text_the_width_stays()
    {
        var host = new TestHost();
        host.Window.Show();
        var before = WidthOf(host, ListColumn.VideoCodec);

        host.ViewModel.Files.FitColumnToFiles(ListColumn.VideoCodec, Measure);

        Assert.Equal(before, WidthOf(host, ListColumn.VideoCodec));
    }

    [Fact]
    public void Only_the_longest_cells_are_measured_on_a_long_list()
    {
        var cells = Enumerable.Range(0, 50_000).Select(i => new string('x', (i % 300) + 1)).ToList();

        var widest = ColumnFit.Widest(cells, c => c.Length);

        Assert.Equal(ColumnFit.MaxMeasured, widest.Count);
        Assert.Equal(300, widest[0].Length);
    }

    [AvaloniaFact]
    public void A_single_click_on_the_line_changes_nothing()
    {
        var host = Sample();
        host.Window.UpdateLayout();
        var before = WidthOf(host, ListColumn.Name);
        var grip = Grip(host, ListColumn.Name);
        var centre = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), host.Window)!.Value;

        host.Window.MouseDown(centre, MouseButton.Left);
        host.Window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, WidthOf(host, ListColumn.Name));
        Assert.Null(host.ViewModel.Files.Sort); // the line is not the title
    }
}
