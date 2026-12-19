using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>
/// The standard Windows colour dialog (ChooseColor, the one pixl Grid uses; decision M5b-4), opened fully (custom colour area shown) with its 16 custom colours.
/// It runs on its own thread, modal to the owner window, so the UI thread never waits on it.
/// </summary>
public static partial class WindowsColorDialog
{
    private const int CcRgbInit = 0x1;
    private const int CcFullOpen = 0x2;
    private const int CcAnyColor = 0x100;
    private const int CustomCount = 16;

    /// <summary>A colour as 0xRRGGBB and the 16 custom colours (0xRRGGBB each).</summary>
    public sealed record Result(int? Color, IReadOnlyList<int> CustomColors);

    /// <summary>Opens the dialog at <paramref name="initial"/> (0xRRGGBB). Color is null when the user cancels; the custom colours come back either way.</summary>
    public static Task<Result> PickAsync(IntPtr owner, int initial, IReadOnlyList<int> customColors)
    {
        ArgumentNullException.ThrowIfNull(customColors);
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromException<Result>(new PlatformNotSupportedException("The colour dialog needs Windows."));
        }

        var tcs = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(Show(owner, initial, customColors));
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Colour dialog",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    /// <summary>0xRRGGBB to the dialog's COLORREF (0x00BBGGRR) and back: the same swap both ways.</summary>
    public static int Swap(int rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);

    private static Result Show(IntPtr owner, int initial, IReadOnlyList<int> customColors)
    {
        var custom = Marshal.AllocHGlobal(CustomCount * sizeof(int));
        try
        {
            for (var i = 0; i < CustomCount; i++)
            {
                Marshal.WriteInt32(custom, i * sizeof(int), Swap(i < customColors.Count ? customColors[i] : 0xFFFFFF));
            }

            var cc = new ChooseColorStruct
            {
                StructSize = Marshal.SizeOf<ChooseColorStruct>(),
                Owner = owner,
                Result = Swap(initial & 0xFFFFFF),
                CustomColors = custom,
                Flags = CcRgbInit | CcFullOpen | CcAnyColor,
            };
            var ok = ChooseColorW(ref cc);
            var back = new int[CustomCount];
            for (var i = 0; i < CustomCount; i++)
            {
                back[i] = Swap(Marshal.ReadInt32(custom, i * sizeof(int)));
            }

            return new Result(ok ? Swap(cc.Result) : null, back);
        }
        finally
        {
            Marshal.FreeHGlobal(custom);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ChooseColorStruct
    {
        public int StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public int Result;
        public IntPtr CustomColors;
        public int Flags;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
    }

    [LibraryImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChooseColorW(ref ChooseColorStruct chooseColor);
}
