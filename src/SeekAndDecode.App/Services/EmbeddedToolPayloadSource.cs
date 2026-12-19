using System.Runtime.CompilerServices;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Tools;
using SeekAndDecode.Payload;

namespace SeekAndDecode.App.Services;

/// <summary>
/// Reads the small manifest from this assembly at startup; the large archive lives in SeekAndDecode.Payload and is only
/// loaded when <see cref="OpenArchive"/> is called (i.e. when an extraction is needed).
/// </summary>
public sealed class EmbeddedToolPayloadSource : IToolPayloadSource
{
    public const string ManifestResourceName = "SeekAndDecode.Tools.manifest.json";

    public EmbeddedToolPayloadSource()
    {
        using var stream = typeof(EmbeddedToolPayloadSource).Assembly.GetManifestResourceStream(ManifestResourceName);
        if (stream is null)
        {
            ManifestError = null; // not embedded: development build
            return;
        }

        using var reader = new StreamReader(stream);
        Manifest = ToolPayloadManifest.TryParse(reader.ReadToEnd(), out var error);
        ManifestError = error;
    }

    public ToolPayloadManifest? Manifest { get; }

    public string? ManifestError { get; }

    public Stream OpenArchive() => OpenPayloadAssemblyArchive() ?? throw new InvalidDataException("The embedded ffmpeg archive is missing.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Stream? OpenPayloadAssemblyArchive() => ToolArchive.Open();
}
