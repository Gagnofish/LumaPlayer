using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static readonly string[] SubtitleTypes = [".srt", ".ass", ".ssa", ".vtt", ".sub", ".sup", ".idx", ".smi", ".lrc"];
    private static bool IsSubtitle(string path) => !MpvPlayer.IsWebMedia(path) && SubtitleTypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private async void PickFiles(bool subtitles = false, AddTarget? add = null)
    {
        if (_picking || _closing) return;
        _picking = true;
        try
        {
            var target = subtitles ? _player?.Segment : null;
            var picker = new FileOpenPicker(AppWindow.Id)
            {
                CommitButtonText = add != null ? Pick("Add", "添加") : Pick("Open", "打开"),
                SuggestedStartLocation = PickerLocationId.VideosLibrary,
                ViewMode = PickerViewMode.List
            };
            if (subtitles)
                foreach (var extension in SubtitleTypes) picker.FileTypeFilter.Add(extension);
            else if (add != null)
            {
                foreach (var group in Enum.GetValues<MediaGroup>())
                {
                    if (group == MediaGroup.Pictures && add.Playlist != null) continue;
                    foreach (var extension in MediaLibrary.Extensions(group)) picker.FileTypeFilter.Add(extension);
                }
            }
            else picker.FileTypeFilter.Add("*");
            var files = await ShowPickerAsync(() => picker.PickMultipleFilesAsync().AsTask());
            if (files == null || files.Count == 0 || _closing || subtitles && target?.Current != true) return;
            if (add != null) await AddSelectionAsync(add, files.Select(f => f.Path));
            else Accept(files.Select(f => f.Path));
        }
        catch (Exception e) { Notify(Pick($"Couldn't select a file. {e.Message}", $"无法选择文件。{e.Message}"), true); }
        finally { _picking = false; }
    }

    private void SetupInput()
    {
        // The root owns the window-wide shortcuts, not a visible command.
        // Auto would attach the first one (Alt+Left) to the whole client area.
        _root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_stage, NowPlayingTitle);
        _root.AllowDrop = true;
        _root.DragOver += (_, args) =>
        {
            args.AcceptedOperation = !_modal && args.DataView.Contains(StandardDataFormats.StorageItems)
                ? DataPackageOperation.Copy : DataPackageOperation.None;
            args.Handled = true;
        };
        _root.Drop += async (_, args) =>
        {
            if (_modal || !args.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var deferral = args.GetDeferral();
            try
            {
                args.Handled = true;
                var items = await args.DataView.GetStorageItemsAsync();
                Accept(items.OfType<StorageFile>().Select(f => f.Path));
            }
            catch (Exception e) { Notify(Pick($"Couldn't read the dropped files. {e.Message}", $"无法读取拖入的文件。{e.Message}"), true); }
            finally { deferral.Complete(); }
        };

        _stage.Tapped += (_, args) =>
        {
            if (args.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch || !_playingView) return;
            if (!_motion.Visible) RevealControls();
            else if (_stillImage || _player is { Paused: false, Width: > 0 }) _hideControlsAt = 0;
        };
        _stage.DoubleTapped += (_, args) =>
        {
            args.Handled = true;
            ToggleFullScreen();
        };
        _stage.PointerWheelChanged += (_, args) =>
        {
            int delta = args.GetCurrentPoint(_stage).Properties.MouseWheelDelta;
            if (delta != 0 && _player != null) SetVolume(_volume.Value + Math.Sign(delta) * 5);
            args.Handled = true;
        };

        AddKey(VirtualKey.Left, Back, alt: true);
        AddKey(VirtualKey.O, () => PickFiles(), ctrl: true);
        AddKey(VirtualKey.O, () => PickFolder(play: true), ctrl: true, shift: true);
        AddKey(VirtualKey.U, () => OpenUrl(), ctrl: true);
        AddKey(VirtualKey.I, () => PickFiles(add: QueueTarget), ctrl: true, shift: true);
        AddKey(VirtualKey.D, () => PickFolder(add: QueueTarget), ctrl: true, shift: true);
        AddKey(VirtualKey.U, () => OpenUrl(QueueTarget), ctrl: true, shift: true);
        AddKey(VirtualKey.Escape, () =>
        {
            if (_full) SetFullScreen(false);
            else if (_mini) MiniMode();
            else if (!_playingView && _librarySelection.Count > 0)
            {
                _librarySelection.Clear();
                RenderSelection();
            }
        });
        AddKey(VirtualKey.F, () => Navigate(Location.Home), ctrl: true, shift: true);
        AddKey(VirtualKey.N, ToggleNowPlaying, ctrl: true);
        AddKey(VirtualKey.R, () => Navigate(Location.Music), ctrl: true);
        AddKey(VirtualKey.D, () => Navigate(Location.Videos), ctrl: true);
        AddKey(VirtualKey.Q, () => Navigate(Location.Queue), ctrl: true);
        AddKey(VirtualKey.Y, () => Navigate(Location.Playlists), ctrl: true);
        AddKey(VirtualKey.G, () => Navigate(Location.Settings), ctrl: true);
        void Control(VirtualKey key, Action action, bool shift = false) =>
            AddKey(key, action, ctrl: true, inPlayback: true, shift: shift);
        Control(VirtualKey.I, CurrentProperties);
        Control(VirtualKey.B, () => Advance(-1));
        Control(VirtualKey.F, () => Advance(1));
        Control(VirtualKey.Left, () => Jump(-10));
        Control(VirtualKey.Right, () => Jump(30));
        Control(VirtualKey.H, Shuffle);
        Control(VirtualKey.T, CycleRepeat);
        Control(VirtualKey.P, PlayPause);
        Control(VirtualKey.K, CastToDevice);
        Control(VirtualKey.M, MiniMode);
        Control(VirtualKey.L, ShowCaptions);
        Control(VirtualKey.E, Equalizer, true);
        Control(VirtualKey.V, VideoEnhancements, true);
        Control(VirtualKey.R, () => { if (_player?.Width > 0) RotateVideo(); }, true);
        Control(VirtualKey.Z, () => { if (_player?.Width > 0) ToggleFill(); }, true);
        foreach (var (rate, key) in Speeds)
            if (key is { } shortcut) Control(shortcut, () => { if (!_stillImage) _player?.SetSpeed(rate); }, true);
        AddKey(VirtualKey.Space, PlayPause, inPlayback: true);
        AddKey(VirtualKey.F11, ToggleFullScreen, inPlayback: true);
        AddKey(VirtualKey.F, ToggleFullScreen, inPlayback: true);
        AddKey(VirtualKey.M, Mute, inPlayback: true);
        AddKey(VirtualKey.Number0, Mute, ctrl: true);
        AddKey(VirtualKey.S, ShowCaptions, inPlayback: true);
        AddKey(VirtualKey.V, () =>
        {
            if (_stillImage || _player is not { Loaded: true } player) return;
            if (!player.ToggleSubtitles()) ShowCaptions();
        }, inPlayback: true);
        AddKey(VirtualKey.A, ShowCaptions, inPlayback: true);
        AddKey(VirtualKey.G, ShowTimeEntry, inPlayback: true);
        AddKey(VirtualKey.L, CycleSegment, inPlayback: true);
        // Win32 VK_OEM_COMMA and VK_OEM_PERIOD have no VirtualKey names.
        AddKey((VirtualKey)0xBC, () => StepVideo(true), inPlayback: true);
        AddKey((VirtualKey)0xBE, () => StepVideo(false), inPlayback: true);
        AddKey(VirtualKey.Left, () => Jump(-10), inPlayback: true);
        AddKey(VirtualKey.Right, () => Jump(10), inPlayback: true);
        AddKey(VirtualKey.Up, () => SetVolume(_volume.Value + 5), inPlayback: true);
        AddKey(VirtualKey.Down, () => SetVolume(_volume.Value - 5), inPlayback: true);
    }

    private void AddKey(VirtualKey key, Action action, bool ctrl = false, bool inPlayback = false, bool shift = false, bool alt = false)
    {
        var accelerator = new KeyboardAccelerator
        {
            Key = key, Modifiers = (ctrl ? VirtualKeyModifiers.Control : 0) |
                (shift ? VirtualKeyModifiers.Shift : 0) | (alt ? VirtualKeyModifiers.Menu : 0)
        };
        accelerator.Invoked += (_, args) =>
        {
            if (_closing || _picking || _installing) return;
            if (inPlayback && CurrentFile == null &&
                (_files.Length == 0 || key is not (VirtualKey.P or VirtualKey.Space))) return;
            var focused = FocusManager.GetFocusedElement(_root.XamlRoot);
            if (focused is TextBox or AutoSuggestBox or NumberBox && (inPlayback || !ctrl || key == VirtualKey.Y)) return;
            if (!ctrl && !alt && (_otherFlyouts > 0 || _flyouts.ContainsValue(true))) return;
            args.Handled = true;
            action();
        };
        _root.KeyboardAccelerators.Add(accelerator);
    }
}
