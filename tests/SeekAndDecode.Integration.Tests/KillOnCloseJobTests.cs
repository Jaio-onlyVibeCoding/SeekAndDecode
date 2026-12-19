using System.Diagnostics;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Spec/70: no child process outlives the app.</summary>
public class KillOnCloseJobTests
{
    private static Process StartLongProcess() => Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1")
    {
        CreateNoWindow = true,
        UseShellExecute = false,
        RedirectStandardOutput = true,
    })!;

    [Fact]
    public void Closing_the_job_ends_a_process_inside_it()
    {
        using var job = KillOnCloseJob.TryCreate();
        Assert.NotNull(job);
        using var process = StartLongProcess();
        try
        {
            Assert.True(job.TryAdd(process));
            Assert.False(process.HasExited);

            job.Dispose();

            Assert.True(process.WaitForExit(5000), "the process is still running");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }

    [Fact]
    public void A_process_outside_the_job_is_left_alone()
    {
        var job = KillOnCloseJob.TryCreate();
        Assert.NotNull(job);
        using var process = StartLongProcess();
        try
        {
            job.Dispose();

            Assert.False(process.WaitForExit(500));
        }
        finally
        {
            process.Kill();
        }
    }
}
