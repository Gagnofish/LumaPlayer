using static Luma.Core.MpvNative;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("LumaPlayer")]

namespace Luma.Core;

// Only the diagnostic clip uses this. Read mpv's rendered output directly,
// without capturing any windows or writing frames to disk.
internal record TestFrame(int Width, int Height, int Stride, byte[] Pixels);

public sealed partial class MpvPlayer
{
    private TaskCompletionSource<TestFrame>? _testFrame;

    internal void ShowTestSubtitles(bool visible)
    {
        if (!StartupLog.Diagnostic) throw new InvalidOperationException("Test only");
        Send(Request.Control, "set", "sub-visibility", visible ? "yes" : "no");
    }

    internal Task<TestFrame> ReadTestFrameAsync()
    {
        if (!StartupLog.Diagnostic || !Loaded || IsDisposed || _testFrame != null)
            throw new InvalidOperationException("Test frame unavailable");
        Check(Command(_handle, (_generation << 8) | (byte)Request.TestFrame,
            ["screenshot-raw", "window", "bgr0"]), "Test frame");
        _testFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return _testFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private void CancelTestFrame()
    {
        _testFrame?.TrySetCanceled();
        _testFrame = null;
    }

    private unsafe void CompleteTestFrame(Event ev)
    {
        var pending = _testFrame;
        if (pending == null) return;
        _testFrame = null;
        // mpv_event_command has one member, an mpv_node result. Its backing
        // memory expires at the next mpv_wait_event, including in this poll.
        var result = ev.Error >= 0 && ev.Data != null ? *(Node*)ev.Data : default;
        int w = (int)result["w"].Number, h = (int)result["h"].Number, stride = (int)result["stride"].Number;
        var bytes = result["data"].Bytes;
        if (w < 1 || h < 1 || stride < 4L * w || bytes.Length < (long)(h - 1) * stride + w * 4L)
            pending.TrySetException(new InvalidOperationException($"Invalid test frame {w}x{h}/{stride}: {ErrorText(ev.Error)}"));
        else
            pending.TrySetResult(new(w, h, stride, bytes.ToArray()));
    }
}
