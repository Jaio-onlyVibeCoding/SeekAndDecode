using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

public class SizeFormatterTests
{
    [Theory]
    [InlineData(0L, "0 bytes")]
    [InlineData(1L, "1 byte")]
    [InlineData(1023L, "1023 bytes")]
    [InlineData(1024L, "1.00 KB")]
    [InlineData(1536L, "1.50 KB")]
    [InlineData(1048575L, "1023 KB")]
    [InlineData(1048576L, "1.00 MB")]
    [InlineData(13002342L, "12.3 MB")]
    [InlineData(536870912L, "512 MB")]
    [InlineData(1300000000L, "1.21 GB")]
    [InlineData(5497558138880L, "5.00 TB")]
    [InlineData(-5L, "0 bytes")]
    public void Formats_like_explorer(long bytes, string expected)
    {
        Assert.Equal(expected, SizeFormatter.Format(bytes));
    }

    [Fact]
    public void Exact_and_summary_texts()
    {
        Assert.Equal("1,234,567 bytes", SizeFormatter.FormatExact(1234567));
        Assert.Equal("1,234 files - 12.3 MB", SizeFormatter.Summary(1234, 13002342, 0, 0));
        Assert.Equal("1 file - 100 bytes - 1 checked - 100 bytes", SizeFormatter.Summary(1, 100, 1, 100));
    }
}

public class NaturalNameComparerTests
{
    [Fact]
    public void Sorts_like_explorer()
    {
        string[] names = ["clip10.mp4", "Clip2.mp4", "clip1.mp4", "b.mp4", "A.mp4", "clip02.mp4", "clip 3.mp4"];

        var sorted = names.Order(NaturalNameComparer.Instance).ToArray();

        Assert.Equal(["A.mp4", "b.mp4", "clip 3.mp4", "clip1.mp4", "Clip2.mp4", "clip02.mp4", "clip10.mp4"], sorted);
    }

    [Fact]
    public void Very_long_digit_runs_do_not_overflow()
    {
        Assert.True(NaturalNameComparer.Instance.Compare("a99999999999999999999999", "a100000000000000000000000") < 0);
    }
}

public class MediaTypeClassifierTests
{
    [Theory]
    [InlineData("clip.MP4", MediaKind.Video)]
    [InlineData("still.png", MediaKind.Image)]
    [InlineData("song.Wav", MediaKind.Audio)]
    [InlineData(@"C:\a.b\clip.mov", MediaKind.Video)]
    public void Known_extensions_are_classified(string name, MediaKind expected)
    {
        Assert.Equal(expected, new MediaTypeClassifier(new ImportSettings()).Classify(name));
    }

    [Theory]
    [InlineData("readme.txt")]
    [InlineData("noextension")]
    [InlineData("trailingdot.")]
    [InlineData(@"C:\a.mp4\file")]
    [InlineData("desktop.ini")]
    [InlineData("~sad-copy-1~clip.mp4")]
    [InlineData(@"D:\Watched\~SAD-rename-2~clip.mov")]
    public void Unsupported_names_are_rejected(string name)
    {
        Assert.Null(new MediaTypeClassifier(new ImportSettings()).Classify(name));
    }

    [Fact]
    public void Custom_extension_lists_are_used()
    {
        var classifier = new MediaTypeClassifier(new ImportSettings
        {
            VideoExtensions = new EquatableArray<string>(["xyz"]),
            ImageExtensions = new EquatableArray<string>([]),
            AudioExtensions = new EquatableArray<string>([".ABC"]),
        });

        Assert.Equal(MediaKind.Video, classifier.Classify("a.XYZ"));
        Assert.Equal(MediaKind.Audio, classifier.Classify("a.abc"));
        Assert.Null(classifier.Classify("a.mp4"));
    }
}

public class ListDiffTests
{
    [Fact]
    public void Edits_turn_old_rows_into_new_rows_without_a_reset()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\b.mp4", 1, MediaKind.Video), new FoundFile(@"D:\M\d.mp4", 1, MediaKind.Video)]);
        var before = list.Flatten();

        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video), new FoundFile(@"D:\M\c.mp4", 1, MediaKind.Video)]);
        list.Remove([list.FindFile(@"D:\M\d.mp4")!]);
        var after = list.Flatten();

        var edits = ListDiff.Compute(before, after);
        var target = before.ToList();
        ListDiff.Apply(target, edits);

        Assert.Equal(after, target);
        Assert.Equal(3, edits.Count);
    }

    [Fact]
    public void A_row_that_moves_is_taken_out_and_put_back_alone_and_any_new_order_converges()
    {
        // The "Selected" view (decision R5-2): a check moves one row to the top; the other rows stay
        var list = new MediaList { View = ListViewMode.FilesOnly };
        list.Add(@"D:\M", [.. Enumerable.Range(0, 10).Select(i => new FoundFile($@"D:\M\f{i}.mp4", 1, MediaKind.Video))]);
        var rows = list.Flatten().ToList();
        List<ListRow> moved = [rows[6], .. rows.Where((_, i) => i != 6)];
        var edits = ListDiff.Compute(rows, moved);
        Assert.Equal(2, edits.Count);
        var target = rows.ToList();
        ListDiff.Apply(target, edits);
        Assert.Equal(moved, target);

        var random = new Random(7);
        for (var round = 0; round < 100; round++)
        {
            var shuffled = rows.OrderBy(_ => random.Next()).Take(random.Next(1, 11)).ToList();
            var current = rows.ToList();
            ListDiff.Apply(current, ListDiff.Compute(rows, shuffled));
            Assert.Equal(shuffled, current);
        }
    }

    [Fact]
    public void Moving_under_a_new_root_is_handled()
    {
        var list = new MediaList();
        list.Add(@"D:\M\S", [new FoundFile(@"D:\M\S\x.mp4", 1, MediaKind.Video)]);
        var before = list.Flatten();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video)]);
        var after = list.Flatten();

        var target = before.ToList();
        ListDiff.Apply(target, ListDiff.Compute(before, after));

        Assert.Equal(after, target);
    }

    [Fact]
    public void Random_changes_always_converge()
    {
        var random = new Random(42);
        var list = new MediaList();
        var shown = new List<ListRow>();
        for (var round = 0; round < 200; round++)
        {
            var action = random.Next(4);
            if (action == 0 && list.FileCount > 0)
            {
                var files = list.Files.ToList();
                list.Remove([files[random.Next(files.Count)]]);
            }
            else if (action == 1 && list.Roots.Count > 0)
            {
                var root = list.Roots[random.Next(list.Roots.Count)];
                MediaList.SetExpanded(root, !root.IsExpanded);
            }
            else
            {
                var folder = $@"D:\R{random.Next(3)}" + (random.Next(2) == 0 ? "" : $@"\S{random.Next(3)}");
                list.Add(folder, [new FoundFile($@"{folder}\f{random.Next(30)}.mp4", 1, MediaKind.Video)]);
            }

            var onlyAlerts = random.Next(5) == 0;
            var next = list.Flatten(onlyAlerts);
            ListDiff.Apply(shown, ListDiff.Compute(shown, next));
            Assert.Equal(next, shown);
        }
    }
}
