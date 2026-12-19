namespace SeekAndDecode.Core.Media;

/// <summary>
/// How many files on network disks are analysed at once (spec/40). Starts low, rises while files answer quickly and falls back at the
/// first slow answer, so a fast share is read faster without burying a slow one. Measured on a 1 Gbps share with a mechanical disk and
/// an empty server cache: 4 at once is the fastest, 8 is slower and each file takes three times as long. Not thread-safe.
/// </summary>
public sealed class AdaptiveNetworkLimit
{
    public const int Minimum = 2;
    public const int Maximum = 4;

    /// <summary>Files in a row that must answer quickly to allow one more at once.</summary>
    public const int FastAnswersToRise = 8;

    public static readonly TimeSpan FastAnswer = TimeSpan.FromSeconds(0.5);
    public static readonly TimeSpan SlowAnswer = TimeSpan.FromSeconds(2);

    private int _fastInARow;

    public int Current { get; private set; } = Minimum;

    /// <summary>A file finished after this long, or gave no answer in time.</summary>
    public void Report(TimeSpan duration, bool timedOut)
    {
        if (timedOut || duration >= SlowAnswer)
        {
            Current = Minimum;
            _fastInARow = 0;
            return;
        }

        if (duration >= FastAnswer)
        {
            _fastInARow = 0;
            return;
        }

        if (++_fastInARow >= FastAnswersToRise)
        {
            _fastInARow = 0;
            Current = Math.Min(Current + 1, Maximum);
        }
    }
}
