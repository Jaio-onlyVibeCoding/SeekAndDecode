using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Infrastructure.Ltc;

namespace SeekAndDecode.App.Services;

/// <summary>Stands in when no reader was given (tests that do not use the Read tab): every file says the reader is not available.</summary>
internal sealed class UnavailableLtcReader : ILtcFileReader
{
    private const string Reason = "The timecode reader is not available";

    public Task<LtcFileInfo> ProbeAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(new LtcFileInfo(path, "", null, [], null, Reason));

    public Task<LtcReadOutcome> ReadAsync(LtcFileInfo file, LtcAudioTrack stream, LtcChannel channel, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.FromResult(new LtcReadOutcome(null, Reason, false));
}
