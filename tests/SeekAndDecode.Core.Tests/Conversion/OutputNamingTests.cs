using SeekAndDecode.Core.Conversion;

namespace SeekAndDecode.Core.Tests.Conversion;

public class OutputNamingTests
{
    private static ConversionFunction F(string id) => ConversionCatalog.Find(id)!;

    [Fact]
    public void Default_output_is_the_source_name_with_the_new_extension_in_the_source_folder()
    {
        var target = OutputNaming.Target(@"D:\clips\Intro shot.mxf", F("hap"), OutputPart.Whole, new OutputRules());

        Assert.Equal(@"D:\clips\Intro shot.mov", target.Path);
        Assert.True(target.IsValid);
    }

    [Fact]
    public void Suffix_and_part_suffix_go_before_the_extension()
    {
        var rules = new OutputRules { Suffix = "_hap" };

        Assert.Equal(@"D:\clips\a_hap.mov", OutputNaming.Target(@"D:\clips\a.mov", F("hap"), OutputPart.Whole, rules).Path);
        Assert.Equal(@"D:\clips\a_hap_a2.wav", OutputNaming.Target(@"D:\clips\a.mov", F("wav"), new OutputPart("_a2", 1), rules).Path);
    }

    [Fact]
    public void A_chosen_folder_is_used_when_the_source_folder_is_off()
    {
        var rules = new OutputRules { SaveInSourceFolder = false, Folder = @"\\server\share\out" };

        Assert.Equal(@"\\server\share\out\a.mp4", OutputNaming.Target(@"D:\clips\a.mov", F("mp4"), OutputPart.Whole, rules).Path);
        Assert.Equal(OutputNaming.NoFolder, OutputNaming.Target(@"D:\clips\a.mov", F("mp4"), OutputPart.Whole, rules with { Folder = " " }).Problem);
    }

    [Theory]
    [InlineData(@"D:\a\song.wav", "wav")]
    [InlineData(@"D:\a\SONG.WAV", "wav")]
    [InlineData(@"D:\a\pic.png", "png")]
    [InlineData(@"D:\a\clip.mov", "prores")]
    public void Output_equal_to_the_source_is_blocked(string source, string function)
    {
        var target = OutputNaming.Target(source, F(function), OutputPart.Whole, new OutputRules());

        Assert.Null(target.Path);
        Assert.Equal(OutputNaming.SameAsSource, target.Problem);
    }

    [Fact]
    public void A_suffix_or_another_folder_unblocks_it()
    {
        Assert.Equal(@"D:\a\song_2.wav", OutputNaming.Target(@"D:\a\song.wav", F("wav"), OutputPart.Whole, new OutputRules { Suffix = "_2" }).Path);
        Assert.Equal(@"E:\song.wav", OutputNaming.Target(@"D:\a\song.wav", F("wav"), OutputPart.Whole, new OutputRules { SaveInSourceFolder = false, Folder = @"E:\" }).Path);
    }

    [Theory]
    [InlineData("a/b", "\"/\" is not allowed in file names")]
    [InlineData("x?", "\"?\" is not allowed in file names")]
    public void An_invalid_suffix_is_explained(string suffix, string reason)
    {
        var target = OutputNaming.Target(@"D:\a\clip.mov", F("mp4"), OutputPart.Whole, new OutputRules { Suffix = suffix });

        Assert.Null(target.Path);
        Assert.Contains(reason, target.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Template_tokens_are_replaced_unknown_ones_stay()
    {
        Assert.Equal("clip_x", OutputNaming.ApplyTemplate("{name}", "clip", "_x"));
        Assert.Equal("v-clip-{date}", OutputNaming.ApplyTemplate("v-{NAME}-{date}", "clip", ""));
        Assert.Equal("clip", OutputNaming.ApplyTemplate("", "clip", ""));
    }

    [Fact]
    public void Numbered_names_skip_those_taken()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\o\a_2.mov", @"D:\o\A_3.mov" };

        Assert.Equal(@"D:\o\a_4.mov", OutputNaming.NumberedPath(@"D:\o\a.mov", taken.Contains));
    }

    [Fact]
    public void Conflict_answers_skip_overwrite_and_rename()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\o\a.mov" };
        static bool None(string _) => false;

        Assert.Equal(new ConflictOutcome(null, true, null), OutputNaming.Resolve(@"D:\o\a.mov", ConflictChoice.Skip, taken.Contains, None));
        Assert.Equal(new ConflictOutcome(@"D:\o\a.mov", false, null), OutputNaming.Resolve(@"D:\o\a.mov", ConflictChoice.Overwrite, taken.Contains, None));
        Assert.Equal(new ConflictOutcome(@"D:\o\a_2.mov", false, null), OutputNaming.Resolve(@"D:\o\a.mov", ConflictChoice.RenameAutomatically, taken.Contains, None));
    }

    [Fact]
    public void Overwrite_never_touches_a_protected_file()
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\o\a.mov", @"D:\o\a_2.mov" };

        var outcome = OutputNaming.Resolve(@"D:\o\a.mov", ConflictChoice.Overwrite, sources.Contains, sources.Contains);

        Assert.Equal(@"D:\o\a_3.mov", outcome.Path);
        Assert.Equal(OutputNaming.ProtectedNote, outcome.Note);
    }

    [Fact]
    public void Temporary_name_is_next_to_the_output_and_never_taken()
    {
        Assert.Equal(@"D:\o\a.mov.part", OutputNaming.TemporaryPath(@"D:\o\a.mov", _ => false));
        var taken = new HashSet<string> { @"D:\o\a.mov.part", @"D:\o\a.mov.2.part" };
        Assert.Equal(@"D:\o\a.mov.3.part", OutputNaming.TemporaryPath(@"D:\o\a.mov", taken.Contains));
    }

    [Fact]
    public void Apply_to_all_remembers_the_choice()
    {
        var answers = new ConflictAnswers();
        answers.Answer(ConflictChoice.Skip, applyToAll: false);
        Assert.Null(answers.Remembered);

        answers.Answer(ConflictChoice.RenameAutomatically, applyToAll: true);
        Assert.Equal(ConflictChoice.RenameAutomatically, answers.Remembered);
    }

    [Fact]
    public void Default_rules_save_in_the_source_folder()
    {
        Assert.True(new OutputRules().SaveInSourceFolder);
        Assert.Equal("", new OutputRules().Suffix);
    }
}
