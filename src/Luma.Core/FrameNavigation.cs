using System.Globalization;

namespace Luma.Core;

public sealed partial class MpvPlayer
{
    private int _frameSeekCommands;
    private bool _frameSeekPending;
    private bool? _pendingStep;

    private void ResetFrameNavigation()
    {
        _frameSeekCommands = 0;
        _frameSeekPending = false;
        _pendingStep = null;
    }

    private void CompleteFrameSeek()
    {
        var step = _pendingStep;
        ResetFrameNavigation();
        if (step.HasValue) StepFrame(step.Value);
    }

    // Crossing B forces a seek that cancels mpv's pending step and can unpause
    // the video. A pending start marker alone is safe for finding B by frame.
    public bool CanStepFrame => CanSeek && HasVideoFrames && Width > 0 && Height > 0 && !Segment.Active;

    public bool StepFrame(bool backward)
    {
        if (!CanStepFrame) return false;
        // time-pos can report the destination while the decoder is still
        // rebuilding the frame. mpv then ignores or consumes the step. Keep
        // only the most recent direction until MPV_EVENT_PLAYBACK_RESTART.
        if (_frameSeekPending)
        {
            _pendingStep = backward;
            return true;
        }
        if (backward)
        {
            _leavingEnd = Ended;
            Send(Request.Seek, "frame-back-step");
        }
        else if (Ended && !_leavingEnd) return false;
        else if (Duration - (_seekTarget ?? Position) <= Math.Max(1, FrameDuration * 2))
        {
            // Near EOF, playing a frame can drain the decoder and advance the
            // playlist. Include slow slideshows with seconds between frames.
            Send(Request.Seek, "frame-step", "1", "seek");
        }
        else
        {
            // Advance by decoding one actual frame, including variable-rate video.
            Send(Request.Control, "frame-step");
        }
        return true;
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
