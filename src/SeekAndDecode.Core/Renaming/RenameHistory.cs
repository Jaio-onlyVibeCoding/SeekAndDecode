namespace SeekAndDecode.Core.Renaming;

/// <summary>
/// The renames that Ctrl+Z can take back (spec/35), newest last: one step per batch or single rename, for this session only. The oldest
/// step goes when <see cref="MaxSteps"/> is passed. Not thread-safe: the app uses it on one thread.
/// </summary>
public sealed class RenameHistory
{
    public const int MaxSteps = 100;

    private readonly List<IReadOnlyList<(string OldPath, string NewPath)>> _steps = [];

    public int Count => _steps.Count;

    public bool CanUndo => _steps.Count > 0;

    /// <summary>The newest step, or an empty list.</summary>
    public IReadOnlyList<(string OldPath, string NewPath)> Latest => _steps.Count > 0 ? _steps[^1] : [];

    /// <summary>Adds a step. A rename that changed nothing is no step: it leaves the earlier ones reachable.</summary>
    public void Push(IEnumerable<(string OldPath, string NewPath)> renames)
    {
        ArgumentNullException.ThrowIfNull(renames);
        var step = renames.ToList();
        if (step.Count == 0)
        {
            return;
        }

        _steps.Add(step);
        if (_steps.Count > MaxSteps)
        {
            _steps.RemoveAt(0);
        }
    }

    /// <summary>Takes the newest step out; empty when there is none.</summary>
    public IReadOnlyList<(string OldPath, string NewPath)> Pop()
    {
        if (_steps.Count == 0)
        {
            return [];
        }

        var step = _steps[^1];
        _steps.RemoveAt(_steps.Count - 1);
        return step;
    }
}
