using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Versioning (spec/30, decisions R2-8, R5-2, requests 6).</summary>
public class VersionSearchTests
{
    private static readonly VersioningSettings Defaults = new();

    private static MediaList List(params string[] paths)
    {
        var list = new MediaList();
        list.Add(@"D:\M", [.. paths.Select(p => new FoundFile(p, 10, MediaKind.Video))]);
        return list;
    }

    private static string[] Checked(MediaList list) => [.. list.Files.Where(f => f.IsChecked).Select(f => f.Name).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("clip_V1.mov", "clip", 1)]
    [InlineData("clip_v01.mov", "clip", 1)]
    [InlineData("clip_V001.mov", "clip", 1)]
    [InlineData("my_clip_V12", "my_clip", 12)]
    [InlineData("clip_V0.mov", "clip", 0)]
    [InlineData("a b_v7.final.mov", null, 0)]
    [InlineData("BDVDALLARIVA_v02_frame784.mov", "BDVDALLARIVA", 2)]
    [InlineData("SHOW1_CANTOLIBERO_v03_frame5890.mov", "SHOW1_CANTOLIBERO", 3)]
    [InlineData("SHOW1_CANTOLIBERO_V03_FRAME5890.mov", "SHOW1_CANTOLIBERO", 3)]
    [InlineData("clip_v03_frame.mov", null, 0)]
    [InlineData("clip_v03_frame12x.mov", null, 0)]
    [InlineData("clip_v03_take2.mov", null, 0)]
    [InlineData("clip_v2_v03.mov", "clip_v2", 3)]
    [InlineData("clip_v8bit_v2.mov", "clip_v8bit", 2)]
    [InlineData("clip_v8bit.mov", null, 0)]
    [InlineData("clip_V.mov", null, 0)]
    [InlineData("clipV1.mov", null, 0)]
    [InlineData("_V1.mov", null, 0)]
    [InlineData("clip_V1a.mov", null, 0)]
    [InlineData("clip_V1234567890.mov", null, 0)]
    [InlineData("clip_v0000000000001.mov", "clip", 1)]
    public void With_the_defaults_a_version_is_v_and_digits_at_the_end_of_the_name_or_before_frame_and_a_number(string name, string? expectedBase, int expectedVersion)
    {
        var parsed = VersionSearch.Parse(name, Defaults);
        if (expectedBase is null)
        {
            Assert.Null(parsed);
        }
        else
        {
            Assert.Equal((expectedBase, expectedVersion), parsed);
        }
    }

    [Theory]
    [InlineData("-ver", "", false, "clip-ver3.mov", "clip", 3)]
    [InlineData("-ver", "", false, "clip-VER3.mov", "clip", 3)]
    [InlineData("-ver", "", true, "clip-VER3.mov", null, 0)]
    [InlineData("_v", "_final", false, "clip_v002_final.mov", "clip", 2)]
    [InlineData("_v", "_final", false, "clip_v002.mov", "clip", 2)] // the number may end the name (requests 6)
    [InlineData("_v", "_final", false, "clip_v002_frame4.mov", null, 0)]
    [InlineData("_v", "_FINAL", false, "clip_v002_final.mov", "clip", 2)]
    [InlineData("_v", "_FINAL", true, "clip_v002_final.mov", null, 0)]
    [InlineData("_v", "_final|_frame<n>|_take<n>b", false, "clip_v4_take12b.mov", "clip", 4)] // one or the other (requests 6)
    [InlineData("_v", "_final|_frame<n>|_take<n>b", false, "clip_v4_frame9.mov", "clip", 4)]
    [InlineData("_v", "_final|_frame<n>|_take<n>b", false, "clip_v4_final_frame9.mov", null, 0)] // never two of them
    [InlineData("_v", "<n>.<n>", false, "clip_v4_12.5.mov", null, 0)]
    [InlineData("_v", "_<n>.<n>", false, "clip_v4_12.5.mov", "clip", 4)]
    [InlineData("_v", "(x)", false, "clip_v4(x).mov", "clip", 4)] // regex characters are plain text
    [InlineData("(", ")", false, "clip (4).mov", "clip ", 4)]
    [InlineData("", "", false, "clip_v1.mov", null, 0)]
    public void The_suffixes_and_capital_letters_follow_the_settings(string begin, string ends, bool caseSensitive, string name, string? expectedBase, int expectedVersion)
    {
        var options = new VersioningSettings { SuffixBegin = begin, SuffixEnds = [.. ends.Split('|')], CaseSensitive = caseSensitive }.Normalized();
        var parsed = VersionSearch.Parse(name, options);
        if (expectedBase is null)
        {
            Assert.Null(parsed);
        }
        else
        {
            Assert.Equal((expectedBase, expectedVersion), parsed);
        }
    }

    [Fact]
    public void Every_lower_version_is_checked_and_the_highest_unchecked_whatever_the_padding_and_case()
    {
        var list = List(@"D:\M\clip_V1.mov", @"D:\M\CLIP_v02.mov", @"D:\M\clip_V010.mov", @"D:\M\other.mov");
        list.SetChecked(list.FindFile(@"D:\M\clip_V010.mov")!, true);
        list.SetChecked(list.FindFile(@"D:\M\other.mov")!, true);

        var pick = list.CheckVersions(Defaults);

        Assert.Equal(1, pick.Sets);
        Assert.Equal(["CLIP_v02.mov", "clip_V1.mov", "other.mov"], Checked(list)); // other files keep their check mark
        Assert.Equal("clip_V010.mov", Assert.Single(pick.Latest).Name);
        Assert.Equal("2 older versions of 1 file checked; the latest version of each is left unchecked.", VersionSearch.Describe(pick, Defaults));
    }

    [Fact]
    public void The_extension_does_not_count_but_another_folder_or_another_name_is_another_set()
    {
        // User report R5-1: clip_v1.mov and clip_v2.mp4 are versions of one file
        var list = List(@"D:\M\a_V1.mov", @"D:\M\Sub\a_V2.mov", @"D:\M\a_V3.mp4", @"D:\M\b_V4.mov", @"D:\M\a_V2.mov", @"D:\M\b_V5.mxf");

        var pick = list.CheckVersions(Defaults);

        Assert.Equal(2, pick.Sets);
        Assert.Equal(["a_V1.mov", "a_V2.mov", "b_V4.mov"], Checked(list));
        Assert.Equal(["a_V3.mp4", "b_V5.mxf"], pick.Latest.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal("3 older versions of 2 files checked; the latest version of each is left unchecked.", VersionSearch.Describe(pick, Defaults));
    }

    [Fact]
    public void Numbers_compare_as_numbers()
    {
        var list = List(@"D:\M\a_v9.mov", @"D:\M\a_v10.mov", @"D:\M\a_v2.mov");

        var pick = list.CheckVersions(Defaults);

        Assert.Equal("a_v10.mov", Assert.Single(pick.Latest).Name);
        Assert.Equal(["a_v2.mov", "a_v9.mov"], Checked(list));
    }

    [Fact]
    public void Check_latest_checks_only_the_highest_version_and_unchecks_the_older_ones()
    {
        var options = Defaults with { Check = VersioningCheck.Latest };
        var list = List(@"D:\M\a_v1.mov", @"D:\M\a_v2.mov", @"D:\M\a_v3.mp4", @"D:\M\b_v1.mov", @"D:\M\b_v2.mov", @"D:\M\other.mov");
        list.SetChecked(list.FindFile(@"D:\M\a_v1.mov")!, true);
        list.SetChecked(list.FindFile(@"D:\M\other.mov")!, true);

        var pick = list.CheckVersions(options);

        Assert.Equal(["a_v3.mp4", "b_v2.mov", "other.mov"], Checked(list));
        Assert.Equal("2 latest versions of 2 files checked; the older versions are left unchecked.", VersionSearch.Describe(pick, options));
    }

    [Fact]
    public void Case_sensitive_names_make_separate_sets()
    {
        var options = Defaults with { CaseSensitive = true };
        var list = List(@"D:\M\Clip_v1.mov", @"D:\M\clip_v2.mov", @"D:\M\clip_v3.mov", @"D:\M\clip_V4.mov");

        var pick = list.CheckVersions(options);

        Assert.Equal(1, pick.Sets);
        Assert.Equal(["clip_v2.mov"], Checked(list));
    }

    [Fact]
    public void Only_the_files_shown_count_and_nothing_found_or_off_says_so()
    {
        var list = List(@"D:\M\a_V1.mov", @"D:\M\a_V2.mov");
        list.Filter = f => f.Name.Contains("V1", StringComparison.Ordinal);

        var pick = list.CheckVersions(Defaults);

        Assert.Equal(0, pick.Sets);
        Assert.Empty(Checked(list));
        Assert.StartsWith("No versions among the files shown", VersionSearch.Describe(pick, Defaults), StringComparison.Ordinal);
        Assert.Contains("name_v01, name_v02", VersionSearch.Describe(pick, Defaults), StringComparison.Ordinal);

        list.Filter = null;
        var off = Defaults with { SuffixBegin = "" };
        Assert.Equal(0, list.CheckVersions(off).Sets);
        Assert.Empty(Checked(list));
        Assert.StartsWith("Versioning is off", VersionSearch.Describe(VersionPick.None, off), StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_from_an_old_file_get_the_defaults_and_long_suffixes_are_cut()
    {
        Assert.Equal(new VersioningSettings(), SettingsCodec.Normalize(new AppSettings { Versioning = null! }).Versioning);
        var odd = new VersioningSettings { SuffixBegin = null!, SuffixEnds = [new string('x', 50), "", "_f", "_f"], Check = (VersioningCheck)9 }.Normalized();
        Assert.Equal("", odd.SuffixBegin);
        Assert.Equal([new string('x', VersioningSettings.MaxSuffixLength), "_f"], odd.SuffixEnds);
        Assert.Equal(VersioningCheck.Older, odd.Check);
        Assert.False(odd.IsOn);
    }

    [Fact]
    public void Requests_6_a_name_without_tag_is_version_0_and_frame_n_may_follow_the_number()
    {
        // From the user's list (tests/user/list.txt): only 4 sets were found before
        var list = List(
            @"D:\M\lights0n.mov", @"D:\M\lights0n_v02.mov",
            @"D:\M\BDVDALLARIVA.mov", @"D:\M\BDVDALLARIVA_v02_frame784.mov",
            @"D:\M\SHOW04_COSEDELLAVITA.mov", @"D:\M\SHOW04_COSEDELLAVITA_CORNICE.mov", @"D:\M\SHOW04_COSEDELLAVITA_CORNICE_v02.mov",
            @"D:\M\SHOW04_COSEDELLAVITA_v02_frame3642.mov", @"D:\M\SHOW04_COSEDELLAVITA_v03.mov",
            @"D:\M\SHOW06_DUEVITE_BW_v02_frame05324.mov", @"D:\M\SHOW06_DUEVITE_BW_v04_frame05324.mov",
            @"D:\M\SHOW01_MERAVIGLIOSO_MASCHERA_LIVE.png", @"D:\M\SHOW01_MERAVIGLIOSO_MASCHERA_LIVE_v02.mov",
            @"D:\M\06_U_UNITED_1_V02.mov", @"D:\M\06_U_UNITED_1_v03.mov",
            @"D:\M\SHOW00_EVERYBODY_EXTRA_v01.mov", @"D:\M\BANDIERAITALIANA.mov", @"D:\M\SHOWLIGHT_FINOAFRAME04383.mov");

        var pick = list.CheckVersions(Defaults);

        Assert.Equal(7, pick.Sets);
        Assert.Equal(
            ["06_U_UNITED_1_V02.mov", "BDVDALLARIVA.mov", "SHOW01_MERAVIGLIOSO_MASCHERA_LIVE.png", "SHOW04_COSEDELLAVITA.mov",
             "SHOW04_COSEDELLAVITA_CORNICE.mov", "SHOW04_COSEDELLAVITA_v02_frame3642.mov", "SHOW06_DUEVITE_BW_v02_frame05324.mov", "lights0n.mov"],
            Checked(list));

        var latest = list.CheckVersions(Defaults with { Check = VersioningCheck.Latest });
        Assert.Contains(latest.Latest, f => f.Name == "SHOW04_COSEDELLAVITA_v03.mov");
        Assert.DoesNotContain(latest.Latest, f => f.Name == "SHOW00_EVERYBODY_EXTRA_v01.mov");
    }

    [Fact]
    public void The_extensions_kept_apart_make_sets_of_their_own()
    {
        var list = List(@"D:\M\clip.wav", @"D:\M\clip_v02.WAV", @"D:\M\clip.mov", @"D:\M\clip_v03.mp4", @"D:\M\clip_v04.mp3", @"D:\M\song.mp3", @"D:\M\song_v2.mov");

        var pick = list.CheckVersions(Defaults);

        Assert.Equal(2, pick.Sets);
        Assert.Equal(["clip.mov", "clip.wav"], Checked(list));

        var together = new MediaList();
        together.Add(@"D:\M", [.. list.Files.Select(f => new FoundFile(f.Path, 10, MediaKind.Video))]);
        Assert.Equal(2, together.CheckVersions(Defaults with { SeparateExtensions = "" }).Sets);
        Assert.Equal(["clip.mov", "clip.wav", "clip_v02.WAV", "clip_v03.mp4", "song.mp3"], Checked(together));
    }

    [Fact]
    public void The_extensions_kept_apart_are_written_without_dot_in_lower_case()
    {
        Assert.Equal("wav, mp3", new VersioningSettings().SeparateExtensions);
        Assert.Equal("wav, mp3, aif", (Defaults with { SeparateExtensions = "WAV;.mp3 .wav  ,aif ,. */x" }).Normalized().SeparateExtensions);
        Assert.Equal("wav, mp3", (Defaults with { SeparateExtensions = ".wav, .mp3" }).Normalized().SeparateExtensions); // saved by the build before
        Assert.Equal("", (Defaults with { SeparateExtensions = null! }).Normalized().SeparateExtensions);
        Assert.Contains(".wav", Defaults.SeparateExtensionSet());
        Assert.Empty((Defaults with { SeparateExtensions = "" }).SeparateExtensionSet());
    }

    [Fact]
    public void Requests_6_files_with_the_same_number_are_all_checked_and_get_an_alert()
    {
        var list = List(@"D:\M\a_V1.mov", @"D:\M\a_v01.mov", @"D:\M\b_V1.mov", @"D:\M\b_V2.mov", @"D:\M\b_v002.mov", @"D:\M\b.png", @"D:\M\b.mov", @"D:\M\c.png", @"D:\M\c.mov");

        var pick = list.CheckVersions(Defaults);

        // a: only equal numbers, still a set (both tagged); b: a tie on the highest, b.png and b.mov (no tag, version 0) are older, not twins.
        // c.png and c.mov have no tag: not versions
        Assert.Equal(2, pick.Sets);
        Assert.Equal(["a_V1.mov", "a_v01.mov", "b.mov", "b.png", "b_V1.mov", "b_V2.mov", "b_v002.mov"], Checked(list));
        Assert.Equal("", list.FindFile(@"D:\M\b.png")!.VersionTwinTip);
        Assert.Equal(4, pick.Twins.Count);
        Assert.Equal("Same version number (2) as b_v002.mov: check which one to keep.", list.FindFile(@"D:\M\b_V2.mov")!.VersionTwinTip);
        Assert.Equal("", list.FindFile(@"D:\M\b_V1.mov")!.VersionTwinTip);
        Assert.Contains("4 files share their version number", VersionSearch.Describe(pick, Defaults), StringComparison.Ordinal);

        // In Latest the twins are checked too; the next Versioning clears the alerts of files that are no twins any more
        var latest = Defaults with { Check = VersioningCheck.Latest };
        list.Remove([list.FindFile(@"D:\M\a_v01.mov")!]);
        list.CheckVersions(latest);
        Assert.Equal("", list.FindFile(@"D:\M\a_V1.mov")!.VersionTwinTip);
        Assert.NotEqual("", list.FindFile(@"D:\M\b_v002.mov")!.VersionTwinTip);
        Assert.Equal(["a_V1.mov", "b_V2.mov", "b_v002.mov"], Checked(list));
    }

    [Fact]
    public void Requests_6_across_folders_makes_one_set_of_the_same_name_in_different_folders()
    {
        var list = List(@"D:\M\A\clip_v1.mov", @"D:\M\B\clip_v2.mov", @"D:\M\B\clip.png");

        Assert.Equal(1, list.CheckVersions(Defaults).Sets); // B alone: clip.png and clip_v2.mov
        Assert.Equal(["clip.png"], Checked(list));

        list.SetChecked(list.FindFile(@"D:\M\B\clip.png")!, false);
        var across = Defaults with { AcrossFolders = true };
        var pick = list.CheckVersions(across);
        Assert.Equal(1, pick.Sets);
        Assert.Equal(["clip.png", "clip_v1.mov"], Checked(list));
        Assert.DoesNotContain("same folder", VersionSearch.Describe(VersionPick.None, across), StringComparison.Ordinal);
    }
}
