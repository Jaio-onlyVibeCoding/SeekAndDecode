using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.BugReports;

namespace SeekAndDecode.Integration.Tests;

public class BugReportStoreTests
{
    [Fact]
    public void Reports_are_saved_without_overwriting_and_the_log_tail_is_read_while_the_log_is_open()
    {
        using var temp = new TempFolder();
        var location = new AppDataLocation(temp.Path);
        var store = new BugReportStore(location);

        var first = store.Save("bug-1.md", "one");
        var second = store.Save("bug-1.md", "two");

        Assert.Equal(Path.Combine(location.BugReportsFolder, "bug-1.md"), first);
        Assert.Equal(Path.Combine(location.BugReportsFolder, "bug-1-2.md"), second);
        Assert.Equal("one", File.ReadAllText(first));
        Assert.Equal("two", File.ReadAllText(second));
        Assert.Empty(store.ReadLogTail(10));

        Directory.CreateDirectory(location.LogsFolder);
        var log = Path.Combine(location.LogsFolder, "SeekAndDecode.log");
        using (var writer = new StreamWriter(new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.Read)))
        {
            for (var i = 1; i <= 30; i++)
            {
                writer.WriteLine($"line {i}");
            }

            writer.Flush();
            Assert.Equal(["line 28", "line 29", "line 30"], store.ReadLogTail(3));
        }
    }
}
