using System.Diagnostics;
using System.Text;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// The bundled FFmpeg carries a patch for the alpha of NotchLC (spec/50). A frame built byte by byte, with no compression: stock FFmpeg gives one value to the whole first 4x4 block,
/// and reads the second block from the data of the first. If this fails, the package was built without the patch.
/// </summary>
public sealed class NotchLcAlphaTests
{
    private const int Header = 16;
    private const int RowOffsets = Header + 40;
    private const int LumaControl = RowOffsets + (4 * 4);
    private const int UvOffsets = LumaControl + (16 * 4);
    private const int UvData = UvOffsets + 4;
    private const int AlphaControl = UvData + 12;
    private const int AlphaData = AlphaControl + 8;
    private const int LumaData = AlphaData + 16;
    private const int End = LumaData + 16;

    private static byte[] Frame()
    {
        var frame = new byte[End + 64];
        void Put(int at, uint value) => BitConverter.TryWriteBytes(frame.AsSpan(at), value);

        Encoding.ASCII.GetBytes("1CLN").CopyTo(frame, 0);
        Put(4, (uint)frame.Length);
        Put(8, (uint)frame.Length);
        Put(12, 2); // Not compressed; the offsets count from the start of the packet
        uint[] blocks = [16, 16, UvOffsets / 4, LumaControl / 4, AlphaControl / 4, UvData / 4, 16, (AlphaData - UvData) / 4, 16 / 4, End];
        for (var i = 0; i < blocks.Length; i++)
        {
            Put(Header + (i * 4), blocks[i]);
        }

        Put(AlphaControl, 0b1010); // The first two 4x4 blocks are partial, the others transparent

        // First block: from 0 to 255, each pixel with its own index, 0 to 7 twice
        var indices = 0UL;
        for (var pixel = 0; pixel < 16; pixel++)
        {
            indices |= (ulong)(pixel % 8) << (3 * pixel);
        }

        BitConverter.TryWriteBytes(frame.AsSpan(AlphaData), 255UL << 8 | indices << 16);

        // Second block: its own 8 bytes, all pixels at the second value, 255 (index 7)
        var allSeven = 0UL;
        for (var pixel = 0; pixel < 16; pixel++)
        {
            allSeven |= 7UL << (3 * pixel);
        }

        BitConverter.TryWriteBytes(frame.AsSpan(AlphaData + 8), 255UL << 8 | allSeven << 16);
        return frame;
    }

    [Theory]
    [InlineData("LICENSE.txt")] // Shown in About
    [InlineData("mpv-LICENSE.txt")]
    [InlineData("THIRD-PARTY-LICENSES.txt")]
    [InlineData("ffmpeg-notchlc-alpha.patch")]
    [InlineData("packages.txt")]
    [InlineData("mediainfo/MediaInfo.exe")]
    [InlineData("mediainfo/License.html")]
    public void The_package_has_the_licenses_and_the_change(string file)
    {
        Assert.True(new FileInfo(Path.Combine(TestEnvironment.FfmpegDir, file)).Length > 0, file);
    }

    [Fact]
    public async Task The_bundled_ffmpeg_reads_the_alpha_of_each_pixel()
    {
        var folder = Directory.CreateTempSubdirectory("sad-nlc-").FullName;
        try
        {
            var input = Path.Combine(folder, "frame.nlc");
            var output = Path.Combine(folder, "alpha.raw");
            await File.WriteAllBytesAsync(input, Frame(), TestContext.Current.CancellationToken);

            var start = new ProcessStartInfo(Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe")) { UseShellExecute = false, RedirectStandardError = true };
            foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-f", "image2", "-pattern_type", "none", "-c:v", "notchlc", "-i", input, "-frames:v", "1", "-vf", "alphaextract", "-pix_fmt", "gray12le", "-f", "rawvideo", "-y", output })
            {
                start.ArgumentList.Add(argument);
            }

            using var ffmpeg = Process.Start(start)!;
            var errors = await ffmpeg.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await ffmpeg.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(ffmpeg.ExitCode == 0, errors);

            var alpha = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
            Assert.Equal(16 * 16 * 2, alpha.Length);
            int At(int x, int y) => BitConverter.ToUInt16(alpha, ((y * 16) + x) * 2);

            for (var pixel = 0; pixel < 16; pixel++)
            {
                var index = pixel % 8;
                Assert.Equal((index * 255 * 4095 + 892) / 1785, At(pixel % 4, pixel / 4));
                Assert.Equal(4095, At(4 + (pixel % 4), pixel / 4));
                Assert.Equal(0, At(8 + (pixel % 4), pixel / 4));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
