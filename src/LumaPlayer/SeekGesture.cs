namespace LumaPlayer;

// Preview the newest position at a bounded rate. Releasing the thumb always
// commits the exact target, including when it was the last previewed value.
internal sealed class SeekGesture
{
    private double? _target;
    private long _previewAt;
    private bool _changed, _deferredEnd;
    public bool Active { get; private set; }
    public bool ResumeOnRelease { get; private set; }

    public void Begin(long now)
    {
        Active = true;
        _previewAt = now + 125;
    }

    public void Move(double target)
    {
        if (!Active) return;
        _target = target;
        _changed = true;
    }

    public double? TakePreview(long now)
    {
        if (!_changed || now < _previewAt || _deferredEnd) return null;
        _changed = false;
        _previewAt = now + 125;
        return _target;
    }

    // Only the first decoded preview interrupts playback. A click, a short
    // drag or a video the user had already paused needs no pause command.
    public bool PauseForPreview(bool paused)
    {
        if (!Active || paused || ResumeOnRelease) return false;
        ResumeOnRelease = true;
        return true;
    }

    public bool DeferEnd()
    {
        if (!Active) return false;
        _deferredEnd = true;
        return true;
    }

    public (double? Target, bool Ended) Finish()
    {
        var result = (_target, _deferredEnd);
        _target = null;
        Active = _changed = _deferredEnd = ResumeOnRelease = false;
        return result;
    }
}
