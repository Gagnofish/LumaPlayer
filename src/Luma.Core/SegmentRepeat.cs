using static Luma.Core.MpvNative;

namespace Luma.Core;

public sealed partial class MpvPlayer
{
    private SegmentRepeat? _segment;
    private ulong _segmentVersion;

    // Capture this object when opening a menu. Its actions expire with the file.
    public SegmentRepeat Segment => _segment ??= new(this);

    private void ResetSegment() => _segment = null;

    private double TimelinePosition(double seconds)
    {
        // During gapless audio-only repeat, mpv subtracts queued audio from
        // the next iteration's timestamp. The listener is still hearing the
        // tail of the previous iteration. Unwrap that delay for the readout
        // without changing playback, including at high speeds on short loops.
        if (!HasVideoFrames && _segment is { Active: true, A: double a, B: double b })
        {
            // A paused seek in a coarsely indexed file can land slightly
            // before A. There is no previous iteration draining at that point.
            if (Paused || _seekTarget.HasValue) return Math.Clamp(seconds, a, b);
            if (_frameSeekPending && seconds == a) return Position;
            if (seconds < a) return seconds + Math.Ceiling((a - seconds) / (b - a)) * (b - a);
        }
        return seconds;
    }

    private void CancelSegmentOutside(double seconds)
    {
        if (_segment is { Active: true, A: double a, B: double b } && (seconds < a || seconds >= b))
            _segment.Clear();
    }

    private void SegmentFailed(ulong request, int status)
    {
        // A previous loop may fail after the user has already marked another.
        if (request >> 8 != _segmentVersion || _segment?.Active != true) return;
        _segment.Clear();
        ReportFailure(Request.Segment, status);
    }

    public sealed class SegmentRepeat
    {
        public const double MinimumLength = .5;
        private readonly MpvPlayer _player;
        internal SegmentRepeat(MpvPlayer player) => _player = player;

        public bool Current => _player._segment == this && !_player.IsDisposed && _player.Loaded;
        public bool Available => Current && _player.CanSeek && _player.Duration >= MinimumLength;
        public double? A { get; private set; }
        public double? B { get; private set; }
        public bool Active => Current && B.HasValue;
        public bool CanMarkStart => Available && Here + MinimumLength <= _player.Duration;
        public bool CanMarkEnd => Available && A is double a && !B.HasValue && Here >= a + MinimumLength;
        // The user can mark the position shown on the slider before the
        // decoder has presented the corresponding frame.
        private double Here => Math.Clamp(_player._seekTarget ??
            (_player.Ended ? _player.Duration : _player.Position), 0, _player.Duration);

        public bool MarkStart()
        {
            if (!CanMarkStart) return false;
            if (Active) Clear();
            // Staging A locally leaves normal seeking and end-of-file behavior intact.
            A = Here;
            return true;
        }

        public bool MarkEnd()
        {
            if (!CanMarkEnd || A is not double a) return false;
            double b = Here;
            B = b;
            ulong request = (++_player._segmentVersion << 8) | (byte)Request.Segment;
            bool Set(string name, double seconds)
            {
                int status = Command(_player._handle, request, ["set", name, Number(seconds)]);
                if (status >= 0) return true;
                _player.SegmentFailed(request, status);
                return false;
            }

            if (!Set("ab-loop-a", a) || !Set("ab-loop-b", b)) return false;
            // mpv intentionally skips repetitions after a seek past B. Return to
            // A once, preserving pause, then let the decoder handle every wrap.
            _player.Seek(a);
            return true;
        }

        public bool Clear()
        {
            if (!Current || !A.HasValue) return false;
            bool running = Active;
            A = B = null;
            if (running)
            {
                // Disable B first. Cleanup failures use the ordinary control path
                // so an unsupported custom engine cannot trigger a retry loop.
                _player.Send(Request.Control, "set", "ab-loop-b", "no");
                _player.Send(Request.Control, "set", "ab-loop-a", "no");
            }
            return true;
        }
    }
}
