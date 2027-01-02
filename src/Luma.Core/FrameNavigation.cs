using System.Globalization;

namespace Luma.Core;

public sealed partial class MpvPlayer
{
    private int _frameSeekCommands;
    private bool _frameSeekPending;
    private int _pendingSteps;
    private double? _forwardFrom;
    private double? _backwardFrom;
    private long _backwardRestartedAt;
    private long _lastStepAt;

    internal bool FrameStepsPending => _forwardFrom.HasValue || _backwardFrom.HasValue || _pendingSteps != 0;
    internal bool DisplayPaused => Paused && !WaitingForPresentation || Ended || FrameStepsPending;

    private void ClearFrameSteps()
    {
        _pendingSteps = 0;
        _forwardFrom = _backwardFrom = null;
    }

    private void ResetFrameNavigation()
    {
        _frameSeekCommands = 0;
        _frameSeekPending = false;
        ClearFrameSteps();
    }

    private void InterruptFrameSteps()
    {
        // Forward stepping uses mpv's play-and-pause mode. Cancel that
        // transient play before a seek or an explicit Play command, even
        // when mpv has not sent its first pause change yet.
        if (_forwardFrom.HasValue) Send(Request.Control, "set", "pause", "yes");
        ClearFrameSteps();
    }

    // Crossing B forces a seek that cancels mpv's pending step and can unpause
    // the video. A pending start marker alone is safe for finding B by frame.
    public bool CanStepFrame => CanSeek && HasVideoFrames && Width > 0 && Height > 0 && !Segment.Active;

    public bool StepFrame(bool backward)
    {
        if (!CanStepFrame || !backward && Ended && !_leavingEnd && _pendingSteps >= 0) return false;
        WaitingForPresentation = false;

        // If the seek finishes while still playing, the first decoded frame
        // can advance before we poll its restart. Freeze the target now,
        // even if opposite presses then cancel each other out.
        if (_frameSeekPending && !Paused && !FrameStepsPending)
            Send(Request.Control, "set", "pause", "yes");

        // mpv ignores another backstep during a precise seek. Combine rapid
        // taps while the decoder is busy. Reversing direction cancels waiting
        // steps, and holding a key cannot queue an unbounded amount of work.
        _lastStepAt = Environment.TickCount64;
        _pendingSteps = Math.Clamp(_pendingSteps + (backward ? -1 : 1), -8, 8);
        DispatchFrameSteps();
        return true;
    }

    private void DispatchFrameSteps()
    {
        if (!FrameStepsPending) return;
        if (!CanStepFrame || Environment.TickCount64 - _lastStepAt > 2500)
        {
            ClearFrameSteps();
            return;
        }
        if (_frameSeekPending) return;
        // A backstep can restart playback before mpv reports the previous
        // picture's timestamp. Reversing from the stale timestamp would make
        // a forward step appear to have never finished.
        if (_backwardFrom is double previous && _pendingSteps >= 0 && Position == previous)
        {
            // A video stream can start after the audio. At its first picture
            // mpv restarts at the same nonzero time and sends no time-pos
            // change. Bound the wait from restart, excluding decoder latency.
            if (_backwardRestartedAt == 0) _backwardRestartedAt = Environment.TickCount64;
            if (Environment.TickCount64 - _backwardRestartedAt < 350) return;
        }
        _backwardFrom = null;
        // Normal forward stepping briefly plays and pauses in mpv. Sending
        // a seek during that transition would discard the current frame.
        if (_forwardFrom is double from && (!Paused || Position == from)) return;
        _forwardFrom = null;
        if (_pendingSteps == 0) return;
        if (_pendingSteps < 0)
        {
            _pendingSteps++;
            _leavingEnd = Ended;
            _backwardRestartedAt = 0;
            if (Position > 0) _backwardFrom = Position;
            Send(Request.Seek, "frame-back-step");
        }
        else if (Ended && !_leavingEnd) ClearFrameSteps();
        else if (Duration - Position <= Math.Max(1, FrameDuration * (_pendingSteps + 1)))
        {
            // Request one frame at a time near EOF to avoid playing through
            // the last frame and advancing the queue on a slow slideshow.
            _pendingSteps--;
            Send(Request.Seek, "frame-step", "1", "seek");
        }
        else
        {
            // Let mpv count decoded frames, even with variable frame rates.
            int count = _pendingSteps;
            _pendingSteps = 0;
            _forwardFrom = Position;
            Send(Request.FrameForward, "frame-step", Number(count), "play");
        }
    }
}

public static class PlaybackTime
{
    public static string Format(double seconds)
    {
        long ms = seconds > 0 && seconds <= TimeSpan.MaxValue.TotalSeconds
            ? (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero) : 0;
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        return $"{ms / 3600000}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}{separator}{ms % 1000:000}";
    }

    // Absolute seconds, m:ss or h:mm:ss with an optional millisecond fraction.
    // Accept the system decimal separator and timestamps copied with a dot.
    public static bool TryParse(string? text, double duration, out double seconds)
    {
        seconds = 0;
        if (!(duration > 0 && duration <= TimeSpan.MaxValue.TotalSeconds) ||
            string.IsNullOrWhiteSpace(text) || text.Length > 32)
            return false;

        // Chinese keyboards can enter full-width digits, colons and stops.
        var input = text.Trim().ToCharArray();
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] is >= '\uFF01' and <= '\uFF5E') input[i] = (char)(input[i] - 0xFEE0);
            if (input[i] == '。') input[i] = '.';
        }
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var value = new string(input).Replace(separator, ".", StringComparison.Ordinal);
        if (value.Any(c => !char.IsAsciiDigit(c) && c is not (':' or '.'))) return false;
        var parts = value.Split('.');
        int fraction = 0;
        if (parts.Length > 2) return false;
        if (parts.Length == 2)
        {
            if (parts[1].Length is < 1 or > 3) return false;
            if (!int.TryParse(parts[1].PadRight(3, '0'), NumberStyles.None, CultureInfo.InvariantCulture, out fraction))
                return false;
        }

        var fields = parts[0].Split(':');
        if (fields.Length > 3) return false;
        long total = 0;
        for (var i = 0; i < fields.Length; i++)
        {
            if (!int.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out int component) ||
                i > 0 && (fields[i].Length > 2 || component >= 60)) return false;
            total = total * 60 + component;
        }
        double result = (total * 1000 + fraction) / 1000d;
        if (result >= duration) return false;
        seconds = result;
        return true;
    }
}
