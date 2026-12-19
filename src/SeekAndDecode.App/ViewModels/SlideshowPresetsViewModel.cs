using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Settings > Slideshow (decision M5e-5): the named presets of the Slideshow Builder, renamed or deleted here; they are made on its page.</summary>
public sealed partial class SlideshowPresetsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private IReadOnlyList<SlideshowPreset> _shown = [];

    public SlideshowPresetsViewModel(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Reload();
        _settings.Changed += (_, _) => Reload();
        _settings.Reset += (_, _) => Reload();
    }

    public ObservableCollection<SlideshowPresetRowViewModel> Presets { get; } = [];

    [ObservableProperty]
    public partial bool HasPresets { get; private set; }

    /// <summary>Renames a preset; refused (with the reason on the row) when the name is empty or taken by another one.</summary>
    public void Rename(SlideshowPresetRowViewModel row, string newName)
    {
        ArgumentNullException.ThrowIfNull(row);
        var name = SlideshowSettings.CutName(newName);
        row.Error = name.Length == 0 ? "Type a name"
            : Presets.Any(p => p != row && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ? "Another preset has this name"
            : null;
        if (row.Error is not null)
        {
            return;
        }

        _settings.Update(s => s with
        {
            Slideshow = s.Slideshow with
            {
                Presets = SlideshowSettings.NormalizePresets(s.Slideshow.Presets.Select(p =>
                    string.Equals(p.Name, row.Name, StringComparison.OrdinalIgnoreCase) ? p with { Name = name } : p)),
            },
        });
    }

    public void Delete(SlideshowPresetRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _settings.Update(s => s with
        {
            Slideshow = s.Slideshow with
            {
                Presets = SlideshowSettings.NormalizePresets(s.Slideshow.Presets.Where(p => !string.Equals(p.Name, row.Name, StringComparison.OrdinalIgnoreCase))),
            },
        });
    }

    private void Reload()
    {
        var saved = _settings.Current.Slideshow.Presets;
        if (saved.SequenceEqual(_shown))
        {
            return;
        }

        _shown = [.. saved];
        Presets.Clear();
        foreach (var preset in saved)
        {
            Presets.Add(new SlideshowPresetRowViewModel(this, preset));
        }

        HasPresets = Presets.Count > 0;
    }
}

/// <summary>One preset of Settings > Slideshow: its name (typed to rename it), Rename and Delete.</summary>
public sealed partial class SlideshowPresetRowViewModel : ObservableObject
{
    private readonly SlideshowPresetsViewModel _owner;

    public SlideshowPresetRowViewModel(SlideshowPresetsViewModel owner, SlideshowPreset preset)
    {
        _owner = owner;
        ArgumentNullException.ThrowIfNull(preset);
        Name = preset.Name;
        EditName = preset.Name;
        Summary = Describe(preset);
    }

    public string Name { get; }

    /// <summary>"HAP, 1920 x 1080, 25 fps, crossfade 1 s": what the preset sets.</summary>
    public string Summary { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial string EditName { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    private bool CanRename() => !string.Equals(SlideshowSettings.CutName(EditName), Name, StringComparison.Ordinal);

    [RelayCommand(CanExecute = nameof(CanRename))]
    private void Rename() => _owner.Rename(this, EditName);

    [RelayCommand]
    private void Delete() => _owner.Delete(this);

    private static string Describe(SlideshowPreset preset)
    {
        var o = preset.Output;
        var q = preset.Sequence;
        var what = o.Kind == Core.Slideshow.SlideshowOutputKind.Audio
            ? $"Audio {o.AudioFormat.ToString().ToUpperInvariant()}"
            : $"{Core.Slideshow.SlideshowCodecs.Find(o.VideoFunction)?.Label ?? o.VideoFunction}, {o.Width} x {o.Height}, {o.Rate.Label} fps";
        return $"{what}, images {Core.Slideshow.SlideshowTimelineBuilder.Seconds(q.ImageSeconds)}, crossfade {Core.Slideshow.SlideshowTimelineBuilder.Seconds(q.CrossfadeSeconds)}";
    }
}
