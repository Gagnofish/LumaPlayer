using Microsoft.UI.Xaml.Automation;
using Windows.Foundation;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private bool _assigningDefaults;

    private DefaultAppsPanel DefaultAppSettings(InfoBar result)
    {
        var choices = new DefaultAppsPanel();
        int generation = 0;
        var counters = new Dictionary<DefaultAppRegistration, Action<int>>();
        void Add(MediaGroup group, string title, string glyph)
        {
            var app = new DefaultAppRegistration(group, Environment.ProcessPath!);
            int total = app.Extensions.Count;
            var content = Columns(24, 0, -1, 14);
            content.ColumnSpacing = 8;
            content.Place(Icon(glyph, 20));
            content.Place(WrappedText(title), 1);
            var count = content.Place(Text($"–/{total}", 12, opacity: .75), 2);
            count.MinWidth = 36;
            count.TextAlignment = TextAlignment.Right;
            content.Place(Icon("\uE76C", 12), 3).Opacity = .75;

            var button = new Button
            {
                Content = content, MinHeight = 52, MinWidth = 0, Padding = new(16, 10, 16, 10),
                HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch,
                VerticalAlignment = V.Stretch, VerticalContentAlignment = V.Center
            };
            var help = Pick($"Set Luma Player as the default for {title.ToLowerInvariant()}.",
                $"将 Luma Player 设为{title}文件的默认应用。");
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetHelpText(button, help);
            AutomationProperties.SetAutomationId(button, "Defaults" + group);
            ToolTipService.SetToolTip(button, help);
            void Report(int remaining)
            {
                int done = total - remaining;
                count.Text = $"{done}/{total}";
                var description = Pick($"Luma Player opens {done} of {total} file types by default.",
                    $"共 {total} 种{title}格式，已有 {done} 种默认使用 Luma Player 打开。");
                AutomationProperties.SetItemStatus(button, description);
                ToolTipService.SetToolTip(button, description);
            }
            counters.Add(app, Report);
            button.Click += async (_, _) =>
            {
                if (_assigningDefaults || _picking || _closing) return;
                generation++;
                await SetDefaults(app, title, choices, result, Report);
                if (choices.IsLoaded) RefreshCounts();
            };
            choices.Children.Add(button);
        }

        Add(MediaGroup.Video, Pick("Video", "视频"), "\uE8B2");
        Add(MediaGroup.Music, Pick("Music", "音乐"), "\uE8D6");
        Add(MediaGroup.Pictures, Pick("Pictures", "图片"), "\uE8B9");
        // Only query the Shell here. Opening Settings or returning from another
        // app must never start or resume a default-app change.
        async void RefreshCounts()
        {
            if (_assigningDefaults || _closing) return;
            int current = ++generation;
            foreach (var (app, report) in counters)
            {
                try
                {
                    int remaining = await Task.Run(() => app.Remaining().Length);
                    if (_closing || !choices.IsLoaded || current != generation || _assigningDefaults) return;
                    report(remaining);
                }
                catch (Exception e) { StartupLog.Mark($"Default apps check: {e.GetType().Name}"); }
            }
        }
        void OnActivated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) RefreshCounts();
        }
        choices.Loaded += (_, _) => { Activated += OnActivated; RefreshCounts(); };
        choices.Unloaded += (_, _) => { Activated -= OnActivated; generation++; };
        return choices;
    }

    private static StackPanel DefaultConsent(DefaultAppRegistration app, string title, string[] pending)
    {
        var body = new StackPanel { Spacing = 12 };
        int total = app.Extensions.Count;
        body.Children.Add(WrappedText(Pick(
            $"This will change {pending.Length} of {total} file types in {title}. The other categories will stay the same.",
            $"共 {total} 种{title}格式，其中 {pending.Length} 种将改用 Luma Player 打开。其他类别不变。")));
        var formats = new Expander
        {
            Header = Pick("File types to change", "将更改的文件类型"),
            Content = FormatList(pending),
            HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch
        };
        AutomationProperties.SetAutomationId(formats, "DefaultFormats");
        body.Children.Add(formats);
        body.Children.Add(WrappedText(Pick(
            "Windows requires its Settings window to stay in front. Luma Player will select and confirm each type there. Switch windows to stop and keep completed changes.",
            "将打开 Windows 设置，Luma Player 会在前台逐项选择并确认。切换窗口会停止操作，已完成的更改会保留。"),
            13, opacity: .8));
        return body;
    }

    private static DefaultFormatList FormatList(string[] extensions)
    {
        var files = new DefaultFormatList();
        foreach (var ext in extensions) files.Children.Add(Text(ext, 13));
        return files;
    }

    private async Task SetDefaults(DefaultAppRegistration app, string title, DefaultAppsPanel choices,
        InfoBar result, Action<int> report)
    {
        _assigningDefaults = true;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_shutdownToken.Token);
        void Unloaded(object sender, RoutedEventArgs args) => stop.Cancel();
        choices.Unloaded += Unloaded;
        void Status(string message, InfoBarSeverity severity, Button? action = null, string[]? outstanding = null)
        {
            result.Severity = severity;
            result.Message = message;
            result.ActionButton = action;
            result.Content = outstanding == null ? null : FormatList(outstanding);
            if (result.Content is DefaultFormatList files) files.Margin = new(0, 0, 8, 12);
            result.IsClosable = severity != InfoBarSeverity.Informational;
            result.IsOpen = true;
            // The row can be at the very bottom of the Settings viewport.
            // Bring the outcome into view without changing keyboard focus.
            if (severity != InfoBarSeverity.Informational)
            {
                result.UpdateLayout();
                result.StartBringIntoView();
            }
        }
        Button WindowsSettings() => CommandButton(Pick("Open Windows Settings", "打开 Windows 设置"),
            () => OpenWindowsSettings(app));
        void Finish(string[] remaining, bool stopped = false)
        {
            int total = app.Extensions.Count;
            report(remaining.Length);
            if (StartupLog.Diagnostic) StartupLog.Mark($"Default apps {app.Group} verified {total - remaining.Length}/{total}");
            if (remaining.Length == 0)
            {
                Status(Pick($"All {total} file types in {title} open with Luma Player.",
                    $"全部 {total} 种{title}格式已默认使用 Luma Player 打开。"), InfoBarSeverity.Success);
                return;
            }
            var message = Pick(
                $"{total - remaining.Length} of {total} set. Select {title} to retry the types below.",
                $"已设置 {total - remaining.Length} / {total} 项。点击“{title}”可继续设置以下格式。");
            if (stopped) message = Pick("Stopped. ", "已停止。") + message;
            Status(message, InfoBarSeverity.Warning, stopped ? null : WindowsSettings(), remaining);
        }

        try
        {
            // Keep the page stable during the shell query. The guard above
            // already prevents double clicks. A transient InfoBar here would
            // push the next section down for a frame before the dialog opens.
            var pending = await Task.Run(() => app.Installed() ? app.Remaining() : null);
            if (stop.IsCancellationRequested) return;
            if (pending == null)
            {
                Status(Pick("Run the Luma Player installer again to register these file types.",
                    "请重新运行 Luma Player 安装程序，注册这些文件类型。"), InfoBarSeverity.Warning, WindowsSettings());
                return;
            }
            if (pending.Length == 0) { Finish(pending); return; }

            report(pending.Length);
            if (GetForegroundWindow() != _hwnd) return;
            if (!await Confirm(Pick($"Open {title.ToLowerInvariant()} with Luma Player?",
                    $"默认用 Luma Player 打开{title}？"), DefaultConsent(app, title, pending),
                    Pick("Apply in Settings", "打开设置并应用"), accentPrimary: true) || stop.IsCancellationRequested) return;

            foreach (var button in choices.Children.OfType<Button>()) button.IsEnabled = false;
            var cancel = CommandButton(Pick("Stop", "停止"), stop.Cancel);
            Status(Pick("Opening Windows Settings…", "正在打开 Windows 设置…"), InfoBarSeverity.Informational, cancel);
            int count = 0;
            var progress = new Progress<string>(ext =>
            {
                if (stop.IsCancellationRequested || result.ActionButton != cancel) return;
                count++;
                result.Message = Pick($"Setting defaults in Windows   {count} / {pending.Length}   {ext}",
                    $"正在设置默认应用   {count} / {pending.Length}   {ext}");
            });
            bool stopped = false;
            try
            {
                var visibleBefore = WindowsDefaultPicker.VisibleWindows();
                if (stop.IsCancellationRequested || GetForegroundWindow() != _hwnd) return;
                if (await Launcher.LaunchUriAsync(app.Settings) && !stop.IsCancellationRequested)
                    await Task.Run(() => new WindowsDefaultPicker(app, stop.Token).Apply(pending, progress, visibleBefore));
            }
            catch (OperationCanceledException) { stopped = true; }
            catch (Exception e) { StartupLog.Mark($"Default apps: {e.GetType().Name}"); }
            if (_closing || !choices.IsLoaded) return;
            var remaining = await Task.Run(app.Remaining);
            if (_closing || !choices.IsLoaded) return;
            Finish(remaining, stopped || stop.IsCancellationRequested);
        }
        catch (Exception)
        {
            if (!_closing) Status(Pick("Couldn’t verify your default apps. Check Windows Settings.",
                "无法验证当前默认应用，请在 Windows 设置中检查。"), InfoBarSeverity.Warning, WindowsSettings());
        }
        finally
        {
            choices.Unloaded -= Unloaded;
            if (result.Severity == InfoBarSeverity.Informational) result.IsOpen = false;
            foreach (var button in choices.Children.OfType<Button>()) button.IsEnabled = true;
            _assigningDefaults = false;
        }
    }

    private async void OpenWindowsSettings(DefaultAppRegistration app)
    {
        if (_closing || GetForegroundWindow() != _hwnd) return;
        try
        {
            if (await Launcher.LaunchUriAsync(app.Settings)) return;
        }
        catch (Exception) { }
        Notify(Pick("Open Settings > Apps > Default apps in Windows and search for Luma Player.",
            "请在 Windows 设置的“应用 > 默认应用”中搜索 Luma Player。"), true);
    }
}

// One unbroken extension per cell. Use measured widths so that a narrow
// confirmation dialog and larger text both get fewer columns automatically.
internal sealed partial class DefaultFormatList : Panel
{
    private int _columns;
    private double _height;

    protected override Size MeasureOverride(Size available)
    {
        double width = 0;
        _height = 0;
        foreach (var label in Children)
        {
            label.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            width = Math.Max(width, label.DesiredSize.Width);
            _height = Math.Max(_height, Math.Ceiling(label.DesiredSize.Height) + 6);
        }
        double cell = Math.Ceiling(width) + 16;
        double desiredWidth = Math.Min(available.Width, cell * Math.Min(7, Children.Count));
        _columns = Math.Max(1, (int)Math.Floor(desiredWidth / cell));
        return new(desiredWidth, Math.Ceiling((double)Children.Count / _columns) * _height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double width = size.Width / _columns;
        for (int i = 0; i < Children.Count; i++)
            Children[i].Arrange(new(i % _columns * width, i / _columns * _height, width, _height));
        return size;
    }
}

// Measure localized text at the user's text scale before choosing a layout.
// Keep all three targets equal and never leave a single button on a second line.
internal sealed partial class DefaultAppsPanel : Panel
{
    private const double Gap = 8;
    private bool _stack;

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count == 0) return default;
        double widest = 0;
        foreach (var item in Children)
        {
            item.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, Math.Ceiling(item.DesiredSize.Width));
        }
        var gaps = Gap * (Children.Count - 1);
        var rowWidth = widest * Children.Count + gaps;
        _stack = available.Width < rowWidth;
        double height = 0;
        foreach (var item in Children)
        {
            if (_stack) item.Measure(new(available.Width, double.PositiveInfinity));
            height = Math.Max(height, item.DesiredSize.Height);
        }
        return _stack ? new(available.Width, height * Children.Count + gaps) : new(rowWidth, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Children.Count == 0) return size;
        double gaps = Gap * (Children.Count - 1);
        double width = _stack ? size.Width : Math.Max(0, size.Width - gaps) / Children.Count;
        double height = _stack ? Math.Max(0, size.Height - gaps) / Children.Count : size.Height;
        for (var i = 0; i < Children.Count; i++)
            Children[i].Arrange(new(_stack ? 0 : i * (width + Gap), _stack ? i * (height + Gap) : 0, width, height));
        return size;
    }
}
