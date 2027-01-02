using Windows.Media;
using WinRT.Interop;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _mediaDispatcher =
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    private SystemMediaTransportControls? _systemControls;
    private bool _systemUnavailable;
    private string? _displayedFile;
    private long _timelineAt;

    // Optional integration for media keys and Windows' Quick Settings playback flyout.
    // A missing desktop interop service must not interrupt the mpv session.
    private void SyncSystemControls(long now)
    {
        if (_stillImage)
        {
            ReleaseSystemControls();
            return;
        }
        if (_systemUnavailable || _player is not { Loaded: true } p || CurrentFile is not { } file) return;
        try
        {
            if (_systemControls == null)
            {
                _systemControls = SystemMediaTransportControlsInterop.GetForWindow(_hwnd);
                _systemControls.IsPlayEnabled = _systemControls.IsPauseEnabled = _systemControls.IsStopEnabled = true;
                _systemControls.ButtonPressed += MediaButton;
                _systemControls.PlaybackPositionChangeRequested += MediaPosition;
            }
            var controls = _systemControls;
            if (_displayedFile != file)
            {
                controls.IsEnabled = true;
                var info = controls.DisplayUpdater;
                info.ClearAll();
                if (MediaLibrary.IsAudio(file))
                {
                    info.Type = MediaPlaybackType.Music;
                    info.MusicProperties.Title = _audioTitle.Text;
                    if (_songs.TryGetValue(file, out var song))
                    {
                        info.MusicProperties.Artist = song.Artist;
                        info.MusicProperties.AlbumTitle = song.Album;
                    }
                }
                else
                {
                    info.Type = MediaPlaybackType.Video;
                    info.VideoProperties.Title = _audioTitle.Text;
                }
                info.Update();
                _displayedFile = file;
                _timelineAt = 0;
            }
            if (controls.IsPreviousEnabled != _previous.IsEnabled) controls.IsPreviousEnabled = _previous.IsEnabled;
            if (controls.IsNextEnabled != _next.IsEnabled) controls.IsNextEnabled = _next.IsEnabled;
            var status = p.Paused || p.Ended ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;
            if (controls.PlaybackStatus != status)
            {
                controls.PlaybackStatus = status;
                _timelineAt = 0;
            }
            if (now >= _timelineAt && p.CanSeek)
            {
                _timelineAt = now + 1000;
                controls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
                {
                    EndTime = TimeSpan.FromSeconds(p.Duration), MaxSeekTime = TimeSpan.FromSeconds(p.Duration),
                    Position = TimeSpan.FromSeconds(Math.Clamp(p.Position, 0, p.Duration))
                });
            }
        }
        catch (Exception)
        {
            ReleaseSystemControls();
            _systemUnavailable = true;
            StartupLog.Mark("无法连接系统媒体控件");
        }
    }

    private void MediaButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        var button = args.Button;
        _mediaDispatcher.TryEnqueue(() =>
        {
            if (_closing || _stillImage || _player is not { Loaded: true } p) return;
            switch (button)
            {
                case SystemMediaTransportControlsButton.Play: FinishScrub(); p.SetPaused(false); break;
                case SystemMediaTransportControlsButton.Pause: FinishScrub(); p.SetPaused(true); break;
                case SystemMediaTransportControlsButton.Stop: StopPlayback(); break;
                case SystemMediaTransportControlsButton.Next: Advance(1); break;
                case SystemMediaTransportControlsButton.Previous: Advance(-1); break;
            }
        });
    }

    private void MediaPosition(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs args)
    {
        double seconds = args.RequestedPlaybackPosition.TotalSeconds;
        _mediaDispatcher.TryEnqueue(() =>
        {
            if (!_closing && !_stillImage && _player is { CanSeek: true }) _seek.Value = seconds;
        });
    }

    private void ReleaseSystemControls()
    {
        if (_systemControls == null) return;
        try
        {
            _systemControls.ButtonPressed -= MediaButton;
            _systemControls.PlaybackPositionChangeRequested -= MediaPosition;
            _systemControls.PlaybackStatus = MediaPlaybackStatus.Stopped;
            _systemControls.IsEnabled = false;
        }
        catch (Exception) { /* Windows may already have disconnected the session. */ }
        _displayedFile = null;
        _systemControls = null;
    }
}
