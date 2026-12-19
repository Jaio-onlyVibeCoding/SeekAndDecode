using SeekAndDecode.Infrastructure.Minigame;

namespace SeekAndDecode.Integration.Tests;

/// <summary>The exe named as the minigame process (spec/90): made once, made again when the app exe changes, the app exe when it cannot be.</summary>
public sealed class MinigameExeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sad-minigame-exe-" + Guid.NewGuid().ToString("N"));

    public MinigameExeTests() => Directory.CreateDirectory(Path.Combine(_root, "app"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string App => Path.Combine(_root, "app", "Seek.exe");

    private string Folder => Path.Combine(_root, "data", "minigame");

    [Fact]
    public void The_game_runs_from_a_file_with_the_minigame_name_made_again_only_when_the_app_changes()
    {
        File.WriteAllBytes(App, [1, 2, 3]);
        var path = MinigameExe.Prepare(App, Folder);
        Assert.Equal(Path.Combine(Folder, MinigameExe.FileName), path);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(App)); // the app exe is never changed

        var made = File.GetCreationTimeUtc(path);
        Assert.Equal(path, MinigameExe.Prepare(App, Folder));
        Assert.Equal(made, File.GetCreationTimeUtc(path)); // the same exe: kept

        File.WriteAllBytes(App, [4, 5, 6, 7]); // a new version of the app
        File.SetLastWriteTimeUtc(App, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(path, MinigameExe.Prepare(App, Folder));
        Assert.Equal([4, 5, 6, 7], File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".partial"));
    }

    [Fact]
    public void A_build_with_its_dll_beside_it_or_a_missing_exe_runs_the_app_exe_itself()
    {
        File.WriteAllBytes(App, [1]);
        File.WriteAllBytes(Path.ChangeExtension(App, ".dll"), [1]);
        Assert.Equal(App, MinigameExe.Prepare(App, Folder));
        Assert.False(Directory.Exists(Folder));

        var missing = Path.Combine(_root, "none.exe");
        Assert.Equal(missing, MinigameExe.Prepare(missing, Folder));
    }
}
