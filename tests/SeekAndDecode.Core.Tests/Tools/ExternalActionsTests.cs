using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Tools;

namespace SeekAndDecode.Core.Tests.Tools;

/// <summary>Which program opens a file, and what the icons say (spec/30, spec/50).</summary>
public class ExternalActionsTests
{
    private const string Vlc = @"C:\Program Files\VideoLAN\VLC\vlc.exe";
    private const string Player = @"C:\Data\bin\mpv.exe";

    private static readonly ToolAvailability Ready = new() { BundledPlayerPath = Player, FoundPrograms = new HashSet<string> { Vlc } };

    private static PlayerSettings WithOverrides(params PlayerOverride[] overrides) => new() { Overrides = new EquatableArray<PlayerOverride>(overrides) };

    [Fact]
    public void Out_of_the_box_every_file_opens_in_mpv()
    {
        var action = ExternalActions.Player(new PlayerSettings(), Ready, @"D:\M\clip.mov");

        Assert.True(action.IsEnabled);
        Assert.Equal("Open in mpv", action.Tip);
        Assert.Equal(Player, action.Command!.Program);
    }

    [Theory]
    [InlineData(@"\\nas\share\a, b è (1)\my clip, final.mov")]
    [InlineData(@"D:\m\f%03d.png")]
    [InlineData(@"D:\m\-dash ${filename}.mp4")]
    public void The_bundled_player_gets_the_path_as_one_argument_after_the_end_of_its_options(string file)
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), Ready, file).Command!.ArgumentsFor(file);

        Assert.Equal(file, arguments[^1]);
        Assert.Equal("--", arguments[^2]);
        Assert.Single(arguments, a => a == file);
    }

    [Fact]
    public void The_bundled_player_has_its_window_control_bar_and_one_to_one_key()
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), Ready, "c.mov").Command!.ArgumentsFor("c.mov");

        Assert.Contains("--no-config", arguments);
        Assert.Contains("--force-window=yes", arguments);
        Assert.Contains("--idle=yes", arguments);
        Assert.Contains("--keep-open=always", arguments);
        Assert.Contains("--loop-playlist=inf", arguments);
        Assert.Contains("--title=${filename}", arguments);
        Assert.Contains("--autofit-larger=60%x60%", arguments);
        Assert.Contains(arguments, a => a.StartsWith("--input-conf=memory://1 cycle-values video-unscaled yes no\n", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("1:1", "cycle-values video-unscaled yes no")]
    [InlineData("\u27F2", "cycle-values loop-file inf no")]
    [InlineData("\u23EE", "set pause yes; seek 0 absolute+exact")]
    [InlineData("\u23ED", "set pause yes; no-osd set loop-file no; seek 100 absolute-percent+exact")]
    [InlineData("\u25A6", "set background tiles; show-text \"Alpha on: checkerboard\"")]
    [InlineData("\u25A0", "set background color; show-text \"Alpha off: black\"")]
    public void The_control_bar_has_each_button_with_its_command(string content, string command)
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), Ready, "c.mov").Command!.ArgumentsFor("c.mov").ToList();

        var button = arguments.FindIndex(a => a.EndsWith("_content=" + content, StringComparison.Ordinal));

        Assert.True(button >= 0, content);
        Assert.EndsWith("_mbtn_left_command=" + command, arguments[button + 1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_previous_and_next_buttons_ask_the_list()
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), Ready, "c.mov").Command!.ArgumentsFor("c.mov");

        Assert.Contains("--script-opts-append=osc-playlist_prev_mbtn_left_command=script-message seekanddecode previous ${path:}", arguments);
        Assert.Contains("--script-opts-append=osc-playlist_next_mbtn_left_command=script-message seekanddecode next ${path:}", arguments);
    }

    [Fact]
    public void The_arrow_keys_of_the_player_move_one_frame_also_when_held()
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), Ready, "c.mov").Command!.ArgumentsFor("c.mov");
        var keys = Assert.Single(arguments, a => a.StartsWith("--input-conf=", StringComparison.Ordinal));

        Assert.Contains("\nRIGHT repeatable frame-step\n", keys, StringComparison.Ordinal);
        Assert.Contains("\nLEFT repeatable frame-back-step\n", keys, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<", "previous")]
    [InlineData("PREV", "previous")]
    [InlineData("MBTN_BACK", "previous")]
    [InlineData(">", "next")]
    [InlineData("NEXT", "next")]
    [InlineData("MBTN_FORWARD", "next")]
    [InlineData("ENTER", "next")]
    public void Every_key_of_the_playlist_of_mpv_goes_to_the_list(string key, string word)
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), Ready, "c.mov").Command!.ArgumentsFor("c.mov");
        var keys = Assert.Single(arguments, a => a.StartsWith("--input-conf=", StringComparison.Ordinal));

        Assert.Contains($"\n{key} script-message seekanddecode {word} ${{path:}}", keys, StringComparison.Ordinal);
    }

    private static readonly string[] _shown = [@"D:\m\a.mp4", @"D:\m\b.mov", @"D:\m\c.png"];

    [Theory]
    [InlineData(@"D:\m\a.mp4", true, @"D:\m\b.mov", null)]
    [InlineData(@"D:\m\b.mov", true, @"D:\m\c.png", null)]
    [InlineData(@"D:\m\b.mov", false, @"D:\m\a.mp4", null)]
    [InlineData(@"d:\M\B.MOV", false, @"D:\m\a.mp4", null)]
    [InlineData(@"D:\m\c.png", true, null, "Last file in the list")]
    [InlineData(@"D:\m\a.mp4", false, null, "First file in the list")]
    [InlineData(@"D:\m\gone.mp4", true, null, "This file is not in the list")]
    public void The_step_in_the_list_is_the_file_shown_next_to_it(string current, bool forward, string? file, string? message)
    {
        Assert.Equal(new PlayerListStep(file, message), PlayerList.Step(_shown, current, forward));
    }

    [Theory]
    [InlineData("""{"event":"client-message","args":["seekanddecode","next","D:\\m\\a b, c.mp4"]}""", true, @"D:\m\a b, c.mp4")]
    [InlineData("""{"event":"client-message","args":["seekanddecode","previous",""]}""", false, "")]
    [InlineData("""{"event":"client-message","args":["seekanddecode","next"]}""", true, "")]
    public void A_line_from_the_player_is_read_as_a_request(string line, bool forward, string current)
    {
        Assert.True(PlayerList.TryReadRequest(line, out var readForward, out var readCurrent));
        Assert.Equal(forward, readForward);
        Assert.Equal(current, readCurrent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"event":"file-loaded"}""")]
    [InlineData("""{"event":"client-message","args":["other","next","x"]}""")]
    [InlineData("""{"event":"client-message","args":["seekanddecode","sideways","x"]}""")]
    [InlineData("""{"event":"client-message","args":["seekanddecode",1]}""")]
    [InlineData("""{"event":"client-message","args":"seekanddecode"}""")]
    [InlineData("""{"request_id":1,"error":"success"}""")]
    public void Any_other_line_from_the_player_is_ignored(string line)
    {
        Assert.False(PlayerList.TryReadRequest(line, out _, out _));
    }

    [Fact]
    public void The_answer_goes_back_as_one_command_for_any_name()
    {
        Assert.Equal("""{"command":["loadfile","D:\\m\\\u0022a\u0022.mp4","replace"]}""", PlayerList.CommandFor(new PlayerListStep(@"D:\m\""a"".mp4", null)));
        Assert.Equal("""{"command":["show-text","Last file in the list"]}""", PlayerList.CommandFor(new PlayerListStep(null, "Last file in the list")));
    }

    [Theory]
    [InlineData("""{"event":"end-file","reason":"error","file_error":"unrecognized file format"}""", true)]
    [InlineData("""{"event":"end-file","reason":"stop"}""", false)]
    [InlineData("""{"event":"end-file"}""", false)]
    [InlineData("""{"event":"file-loaded"}""", false)]
    [InlineData("not json", false)]
    public void A_file_that_could_not_be_played_is_recognised(string line, bool expected)
    {
        Assert.Equal(expected, PlayerList.IsLoadFailure(line));
    }

    [Theory]
    [InlineData("""{"event":"file-loaded"}""", true)]
    [InlineData("""{"event":"end-file","reason":"error"}""", false)]
    [InlineData("", false)]
    public void A_file_that_loaded_is_recognised(string line, bool expected)
    {
        Assert.Equal(expected, PlayerList.IsFileLoaded(line));
    }

    [Theory]
    [InlineData(@"D:\m\a b.mp4", "Skipped, cannot be read: a b.mp4")]
    [InlineData("name.mp4", "Skipped, cannot be read: name.mp4")]
    public void The_message_for_a_skipped_file_has_its_name(string file, string message)
    {
        Assert.Equal(message, PlayerList.SkippedMessage(file));
    }

    [Fact]
    public void The_pipe_goes_among_the_options_never_after_their_end()
    {
        var arguments = PlayerList.WithPipe(["--no-config", "--", "--pipe.mp4"], "p1");

        Assert.Equal(["--no-config", @"--input-ipc-server=\\.\pipe\p1", "--", "--pipe.mp4"], arguments);
    }

    private const string Picture = @"C:\Users\u\AppData\Local\SeekAndDecode\player\audio.png";

    private static readonly ToolAvailability ReadyWithPicture = Ready with { PlayerAudioPicture = Picture };

    [Fact]
    public void The_bundled_player_gets_the_picture_for_audio_files_found()
    {
        Assert.Equal(Picture, ExternalActions.Player(new PlayerSettings(), ReadyWithPicture, "a.wav").Command!.AudioPicture);
        Assert.Null(ExternalActions.Player(new PlayerSettings(), Ready, "a.wav").Command!.AudioPicture);
    }

    [Theory]
    [InlineData(MediaKind.Audio, true)]
    [InlineData(MediaKind.Video, true)]
    [InlineData(MediaKind.Image, false)]
    public void The_picture_for_audio_files_is_never_given_to_an_image(MediaKind kind, bool given)
    {
        var command = ExternalActions.Player(new PlayerSettings(), ReadyWithPicture, "x").Command!;

        Assert.Equal(given ? Picture : null, command.AudioPictureFor(kind));
    }

    [Theory]
    [InlineData(@"\\nas\share\a, b è (1)\song; final.wav")]
    [InlineData(@"D:\m\${filename} %03d.mp3")]
    public void An_audio_file_gets_the_picture_for_itself_only(string file)
    {
        var arguments = ExternalActions.Player(new PlayerSettings(), ReadyWithPicture, file).Command!.ArgumentsFor(file, MediaKind.Audio);

        Assert.Equal(["--{", "--cover-art-files-append=" + Picture, file, "--}"], arguments.TakeLast(4));
        Assert.DoesNotContain("--", arguments);
        Assert.Single(arguments, a => a == file);
        Assert.Contains("--force-window=yes", arguments);
    }

    [Fact]
    public void An_image_a_name_starting_with_a_dash_and_a_player_without_a_picture_keep_the_plain_arguments()
    {
        var command = ExternalActions.Player(new PlayerSettings(), ReadyWithPicture, "x").Command!;
        var plain = ExternalActions.Player(new PlayerSettings(), Ready, "x").Command!;

        Assert.Equal(command.ArgumentsFor(@"D:\m\a.png"), command.ArgumentsFor(@"D:\m\a.png", MediaKind.Image));
        Assert.Equal(["--", "-a.wav"], command.ArgumentsFor("-a.wav", MediaKind.Audio).TakeLast(2));
        Assert.Equal(plain.ArgumentsFor(@"D:\m\a.wav"), plain.ArgumentsFor(@"D:\m\a.wav", MediaKind.Audio));
    }

    [Fact]
    public void Another_player_never_gets_the_picture()
    {
        var players = new PlayerSettings { DefaultPlayerPath = Vlc, DefaultPlayerArguments = "--loop" };
        var command = ExternalActions.Player(players, ReadyWithPicture, "a.wav").Command!;

        Assert.Null(command.AudioPictureFor(MediaKind.Audio));
        Assert.Equal(["--loop", "a.wav"], command.ArgumentsFor("a.wav", MediaKind.Audio));
    }

    [Fact]
    public void The_pipe_goes_before_the_options_of_one_file()
    {
        var arguments = PlayerList.WithPipe(["--no-config", "--{", "--cover-art-files-append=p.png", @"D:\a.wav", "--}"], "p1");

        Assert.Equal(["--no-config", @"--input-ipc-server=\\.\pipe\p1", "--{", "--cover-art-files-append=p.png", @"D:\a.wav", "--}"], arguments);
    }

    [Fact]
    public void A_file_of_the_list_gets_the_picture_as_its_own_option_quoted_by_length()
    {
        // 23 characters, 24 UTF-8 bytes: è counts two
        var picture = @"C:\pic, a=b;è\audio.png";
        using var line = System.Text.Json.JsonDocument.Parse(PlayerList.CommandFor(new PlayerListStep(@"D:\m\a.wav", null, picture)));

        Assert.Equal(
            ["loadfile", @"D:\m\a.wav", "replace", "-1", @"cover-art-files-append=%24%C:\pic, a=b;è\audio.png"],
            line.RootElement.GetProperty("command").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("""{"command":["loadfile","a.wav","replace"]}""", PlayerList.CommandFor(new PlayerListStep("a.wav", null, null)));
    }

    [Theory]
    [InlineData(0, 5, false)]
    [InlineData(0, 6, true)]
    [InlineData(4, 1, false)]
    [InlineData(5, 1, true)]
    [InlineData(3, 3, true)]
    public void The_app_asks_above_five_windows_open_together(int open, int toOpen, bool asks) =>
        Assert.Equal(asks, ExternalActions.AsksBeforeOpening(open, toOpen));

    [Theory]
    [InlineData(0, 6, "Open 6 files in mpv? Each file opens in its own window.")]
    [InlineData(5, 1, "5 player windows are already open. Open another one in mpv?")]
    [InlineData(4, 2, "4 player windows are already open. Open 2 more in mpv? Each file opens in its own window.")]
    public void The_question_says_why_it_is_asked(int open, int toOpen, string expected) =>
        Assert.Equal(expected, ExternalActions.OpenManyQuestion(open, toOpen, "mpv"));

    [Fact]
    public void An_external_player_gets_its_arguments_then_the_file()
    {
        var players = new PlayerSettings { DefaultPlayerPath = Vlc, DefaultPlayerArguments = "--fullscreen --sub-file \"a b.srt\"" };

        var action = ExternalActions.Player(players, Ready, @"D:\m v\c.mov");

        Assert.Equal("Open in vlc", action.Tip);
        Assert.Equal(["--fullscreen", "--sub-file", "a b.srt", @"D:\m v\c.mov"], action.Command!.ArgumentsFor(@"D:\m v\c.mov"));
    }

    [Fact]
    public void An_extension_can_have_its_own_player_whatever_the_case_of_the_name()
    {
        var action = ExternalActions.Player(WithOverrides(new PlayerOverride("mov", Vlc, "--loop")), Ready, @"D:\M\CLIP.MOV");

        Assert.Equal(Vlc, action.Command!.Program);
        Assert.Equal(["--loop", @"D:\M\CLIP.MOV"], action.Command.ArgumentsFor(@"D:\M\CLIP.MOV"));
    }

    [Fact]
    public void An_extension_without_its_own_program_uses_the_default_player()
    {
        var players = new PlayerSettings { DefaultPlayerPath = Vlc, DefaultPlayerArguments = "--loop", Overrides = new EquatableArray<PlayerOverride>([new PlayerOverride("mov", "", "--ignored")]) };

        Assert.Equal(["--loop", "c.mov"], ExternalActions.Player(players, Ready, "c.mov").Command!.ArgumentsFor("c.mov"));
    }

    [Fact]
    public void A_disabled_extension_has_no_player_and_says_so()
    {
        var action = ExternalActions.Player(WithOverrides(new PlayerOverride("mov", Disabled: true)), Ready, @"D:\M\clip.MOV");

        Assert.False(action.IsEnabled);
        Assert.Null(action.Command);
        Assert.Contains(".mov", action.Tip, StringComparison.Ordinal);
        Assert.True(ExternalActions.Player(WithOverrides(new PlayerOverride("mov", Disabled: true)), Ready, @"D:\M\clip.mp4").IsEnabled);
    }

    [Fact]
    public void A_missing_player_is_grey_with_its_path_and_no_fallback()
    {
        var action = ExternalActions.Player(new PlayerSettings { DefaultPlayerPath = @"C:\gone\player.exe" }, Ready, "c.mov");

        Assert.False(action.IsEnabled);
        Assert.Equal(@"Player not found: C:\gone\player.exe", action.Tip);
        Assert.Null(action.Command);
    }

    [Theory]
    [InlineData(true, "still being prepared")]
    [InlineData(false, "not available")]
    public void Without_mpv_the_tip_says_whether_it_is_coming(bool preparing, string expected)
    {
        var action = ExternalActions.Player(new PlayerSettings(), new ToolAvailability { ToolsPreparing = preparing }, "c.mov");

        Assert.False(action.IsEnabled);
        Assert.Contains(expected, action.Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void Checked_files_with_the_same_player_open_together()
    {
        var action = ExternalActions.CheckedFiles(new PlayerSettings(), Ready, ["a.mov", "b.mp4", "c.PNG"]);

        Assert.True(action.IsEnabled);
        Assert.Equal(Player, action.Command!.Program);
    }

    [Fact]
    public void Checked_files_with_different_players_do_not()
    {
        var action = ExternalActions.CheckedFiles(WithOverrides(new PlayerOverride("mov", Vlc)), Ready, ["a.mp4", "b.mov"]);

        Assert.False(action.IsEnabled);
        Assert.Equal(ExternalActions.DifferentPlayersTip, action.Tip);
    }

    [Fact]
    public void Same_program_with_other_arguments_is_another_player()
    {
        var players = new PlayerSettings { DefaultPlayerPath = Vlc, Overrides = new EquatableArray<PlayerOverride>([new PlayerOverride("mov", Vlc, "--loop")]) };

        Assert.False(ExternalActions.CheckedFiles(players, Ready, ["a.mp4", "b.mov"]).IsEnabled);
    }

    [Fact]
    public void A_file_with_no_player_among_checked_files_stops_them_all()
    {
        var action = ExternalActions.CheckedFiles(WithOverrides(new PlayerOverride("mov", Disabled: true)), Ready, ["a.mp4", "b.mov"]);

        Assert.False(action.IsEnabled);
    }

    [Fact]
    public void Checked_files_that_all_miss_their_player_keep_the_reason()
    {
        var action = ExternalActions.CheckedFiles(new PlayerSettings { DefaultPlayerPath = @"C:\gone.exe" }, Ready, ["a.mp4", "b.mov"]);

        Assert.False(action.IsEnabled);
        Assert.Equal(@"Player not found: C:\gone.exe", action.Tip);
    }

    [Fact]
    public void No_checked_files_say_what_to_do() =>
        Assert.Equal(ExternalActions.NoCheckedFilesTip, ExternalActions.CheckedFiles(new PlayerSettings(), Ready, []).Tip);

    [Fact]
    public void MediaInfo_found_opens_and_missing_says_why()
    {
        Assert.True(ExternalActions.MediaInfo(new PlayerSettings(), new ToolAvailability { MediaInfoPath = @"C:\M\MediaInfo.exe" }).IsEnabled);
        Assert.Equal(new ToolAction(false, "MediaInfo is not available: see Diagnostics"), ExternalActions.MediaInfo(new PlayerSettings(), new ToolAvailability()));
        Assert.Equal(new ToolAction(false, "MediaInfo is still being prepared"), ExternalActions.MediaInfo(new PlayerSettings(), new ToolAvailability { ToolsPreparing = true }));
        Assert.Equal(@"MediaInfo not found: C:\x.exe", ExternalActions.MediaInfo(new PlayerSettings { MediaInfoPath = @"C:\x.exe" }, new ToolAvailability()).Tip);
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("  ", new string[0])]
    [InlineData("--a --b", new[] { "--a", "--b" })]
    [InlineData("  --a   --b  ", new[] { "--a", "--b" })]
    [InlineData("--name \"a b\" c", new[] { "--name", "a b", "c" })]
    [InlineData("--name=\"a b\"", new[] { "--name=a b" })]
    [InlineData("\"\"", new[] { "" })]
    [InlineData("\"open", new[] { "open" })]
    public void Arguments_split_at_spaces_and_quotes_keep_them(string text, string[] expected) =>
        Assert.Equal(expected, ExternalActions.SplitArguments(text));

    [Fact]
    public void Settings_are_cleaned_and_an_extension_appears_once()
    {
        var players = new PlayerSettings
        {
            DefaultPlayerPath = "  \"C:\\p\\a.exe\" ",
            Overrides = new EquatableArray<PlayerOverride>([new PlayerOverride(".MOV", "\"C:\\v.exe\""), new PlayerOverride("mov", "C:\\w.exe"), new PlayerOverride("*.mp4"), new PlayerOverride(""), new PlayerOverride("a b")]),
        }.Normalized();

        Assert.Equal(@"C:\p\a.exe", players.DefaultPlayerPath);
        Assert.Equal([new PlayerOverride("mov", @"C:\v.exe"), new PlayerOverride("mp4")], players.Overrides);
    }
}
