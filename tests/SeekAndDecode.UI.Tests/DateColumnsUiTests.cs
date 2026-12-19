using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.UI.Tests;

/// <summary>Columns Date modified and Date created in the Files list (spec/40, decision R2-8).</summary>
public class DateColumnsUiTests
{
    private static readonly DateTime Modified = new(2026, 11, 15, 13, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Created = new(2026, 1, 2, 3, 4, 0, DateTimeKind.Utc);

    [AvaloniaFact]
    public void The_date_columns_are_off_at_first_and_once_shown_give_the_listed_dates_and_sort()
    {
        var host = new TestHost();
        host.Window.Width = 1400;
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 10, modifiedUtc: Modified, createdUtc: Created)
            .File(@"D:\M\b.mp4", 10, modifiedUtc: Modified.AddDays(-3), createdUtc: Created);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        Dispatcher.UIThread.RunJobs();
        var files = host.ViewModel.Files;

        Assert.DoesNotContain(files.Columns.Visible, c => c.Column is ListColumn.DateModified or ListColumn.DateCreated);
        files.ColumnChoices.Single(c => c.Column == ListColumn.DateModified).IsVisible = true;
        files.ColumnChoices.Single(c => c.Column == ListColumn.DateCreated).IsVisible = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Columns.Visible, c => c.Column == ListColumn.DateModified);

        var a = files.Rows.Single(r => r.IsFile && r.Name == "a.mp4");
        Assert.Equal(Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), a.CellFor(ListColumn.DateModified).Text);
        Assert.Equal(Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), a.CellFor(ListColumn.DateCreated).Text);

        files.SortByColumn(ListColumn.DateModified);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["b.mp4", "a.mp4"], files.Rows.Where(r => r.IsFile).Select(r => r.Name));
    }
}
