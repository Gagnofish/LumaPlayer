using Interop.UIAutomationClient;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static Interop.UIAutomationClient.UIA_ControlTypeIds;
using static Interop.UIAutomationClient.UIA_PatternIds;
using static Interop.UIAutomationClient.UIA_PropertyIds;
using static Interop.UIAutomationClient.TreeScope;
using Element = Interop.UIAutomationClient.IUIAutomationElement;

namespace LumaPlayer;

// A foreground, user-requested walk through the visible Windows Settings UI.
// Never send keys, click coordinates, write file associations or dismiss other
// prompts. Stop on a focus change or an unrecognized version of the chooser.
// Run on a worker in the MTA, away from the player's own XAML message pump.
internal sealed class WindowsDefaultPicker
{
    private const string ListId = "SystemSettings_DefaultApps_DefaultApplicationAssociations_ListView";
    private readonly IUIAutomation _ui = new CUIAutomation8();
    private readonly DefaultAppRegistration _registration;
    private readonly CancellationToken _cancel;
    private readonly string _prefix;
    private nint _settings;
    private int _settingsPid;

    internal WindowsDefaultPicker(DefaultAppRegistration registration, CancellationToken cancel)
    {
        _registration = registration;
        _cancel = cancel;
        _prefix = $"SystemSettings_DefaultApps_App_User_{registration.Name}";
        if (_ui is IUIAutomation2 timeouts)
        {
            timeouts.ConnectionTimeout = 2000;
            timeouts.TransactionTimeout = 2500;
        }
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    private delegate bool VisitWindow(nint hwnd, nint context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(VisitWindow visit, nint context);

    // Windows reuses an existing Settings process, including when the user
    // previously minimized its window. Only remember visible window handles
    // for this request, without reading other apps' titles or contents.
    internal static IReadOnlySet<nint>? VisibleWindows()
    {
        var windows = new HashSet<nint>();
        return EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && !IsIconic(hwnd)) windows.Add(hwnd);
            return true;
        }, 0) ? windows : null;
    }

    private static bool Host(int pid, string relativePath)
    {
        if (pid <= 0) return false;
        using var process = Process.GetProcessById(pid);
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), relativePath);
        return string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSettings(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return Host(pid, @"System32\ApplicationFrameHost.exe") || Host(pid, @"ImmersiveControlPanel\SystemSettings.exe");
    }

    private void RequireForeground(nint hwnd)
    {
        _cancel.ThrowIfCancellationRequested();
        if (hwnd == 0 || GetForegroundWindow() != hwnd) throw new OperationCanceledException();
    }

    private void Wait(int milliseconds = 75)
    {
        if (_cancel.WaitHandle.WaitOne(milliseconds)) _cancel.ThrowIfCancellationRequested();
    }

    private Element? Find(Element parent, string id) => parent.FindFirst(TreeScope_Descendants,
        _ui.CreatePropertyCondition(UIA_AutomationIdPropertyId, id));

    private bool HasHeading(Element window, int pid) =>
        window.FindFirst(TreeScope_Descendants, _ui.CreatePropertyCondition(UIA_NamePropertyId,
            _registration.Name))?.CurrentProcessId == pid;

    private Element? OpenedList()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return null;
        if (!IsSettings(hwnd)) throw new OperationCanceledException();
        var window = _ui.ElementFromHandle(hwnd);
        var list = Find(window, ListId);
        if (list == null || !Host(list.CurrentProcessId, @"ImmersiveControlPanel\SystemSettings.exe")) return null;
        if (!HasHeading(window, list.CurrentProcessId)) return null;
        _settings = hwnd;
        _settingsPid = list.CurrentProcessId;
        return list;
    }

    private Element SettingsList()
    {
        RequireForeground(_settings);
        var window = _ui.ElementFromHandle(_settings);
        var list = Find(window, ListId);
        if (list?.CurrentProcessId != _settingsPid || !HasHeading(window, _settingsPid))
            throw new OperationCanceledException();
        return list;
    }

    private void Invoke(Element button, nint owner)
    {
        if (button.CurrentIsEnabled == 0 || button.CurrentIsOffscreen != 0 ||
            button.CurrentControlType != UIA_ButtonControlTypeId ||
            button.GetCurrentPattern(UIA_InvokePatternId) is not IUIAutomationInvokePattern action)
            throw new InvalidOperationException("Unavailable Windows button");
        RequireForeground(owner);
        action.Invoke();
    }

    private string? RowExtension(Element row, HashSet<string> pending)
    {
        var id = row.CurrentAutomationId;
        if (!id.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase)) return null;
        foreach (string ext in pending)
        {
            if (id.Equals($"{_prefix}{ext}DefaultAssociation_ButtonEntityItem", StringComparison.OrdinalIgnoreCase) ||
                id.Equals($"{_prefix}{ext}ChooseDefault_ButtonEntityItem", StringComparison.OrdinalIgnoreCase)) return ext;
        }
        return null;
    }

    private IUIAutomationScrollPattern? Scroll(Element list)
    {
        // The virtualizing repeater exposes a scroll pattern even on builds
        // where its surrounding Settings panel owns the actual scrollbar.
        Element? element = list;
        for (int i = 0; i < 5 && element?.CurrentProcessId == _settingsPid; i++)
        {
            if ((i == 0 || element.CurrentAutomationId == "ItemsControlScrollViewer") &&
                element.GetCurrentPattern(UIA_ScrollPatternId) is IUIAutomationScrollPattern scroll &&
                scroll.CurrentVerticallyScrollable == 1) return scroll;
            element = _ui.ControlViewWalker.GetParentElement(element);
        }
        return null;
    }

    internal void Apply(IReadOnlyList<string> requested, IProgress<string> progress, IReadOnlySet<nint>? visibleBefore)
    {
        // Operate on the confirmed list only, even if another application is
        // installed or chosen between the prompt and the opening of Settings.
        var unattempted = _registration.Extensions.Intersect(requested).ToHashSet();
        if (unattempted.Count == 0 || !_registration.Installed()) return;
        var timer = Stopwatch.StartNew();
        Element? list = null;
        while (timer.ElapsedMilliseconds < 10000)
        {
            _cancel.ThrowIfCancellationRequested();
            list = OpenedList();
            if (list != null) break;
            Wait(125);
        }
        if (list == null) throw new TimeoutException("Windows Settings was unavailable");
        // On a category switch the heading can appear before the virtualized
        // rows return to the top. Revisit only still-unseen rows once.
        Wait(550);
        for (int pass = 0; pass < 2 && unattempted.Count > 0; pass++)
        {
            RequireForeground(_settings);
            // A shell query can resolve before Settings has finished refreshing.
            // Recheck skipped entries, but never reopen an attempted choice.
            var pending = unattempted.Where(ext => !_registration.IsDefault(ext)).ToHashSet();
            if (pending.Count > 0) VisitRows(pending, unattempted, progress, recover: pass == 1);
        }
        if (visibleBefore?.Contains(_settings) == false &&
            _registration.Remaining().Length == 0) ReturnFromSettings();
    }

    private void ReturnFromSettings()
    {
        // Only restore a window we opened or unminimized if it still shows
        // the confirmed category. Never force the player to the foreground.
        RequireForeground(_settings);
        var window = _ui.ElementFromHandle(_settings);
        if (Find(window, ListId)?.CurrentProcessId != _settingsPid ||
            !HasHeading(window, _settingsPid) ||
            window.GetCurrentPattern(UIA_WindowPatternId) is not IUIAutomationWindowPattern { CurrentCanMinimize: 1 } state)
            return;
        RequireForeground(_settings);
        state.SetWindowVisualState(WindowVisualState.WindowVisualState_Minimized);
    }

    private void VisitRows(HashSet<string> pending, HashSet<string> unattempted,
        IProgress<string> progress, bool recover)
    {
        var list = SettingsList();
        RequireForeground(_settings);
        if (Scroll(list) is { CurrentVerticalScrollPercent: > 0 } start)
        {
            RequireForeground(_settings);
            start.SetScrollPercent(-1, 0);
            Wait(240);
        }

        var groups = _ui.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_GroupControlTypeId);
        var revealed = new HashSet<string>();
        int topRetries = recover ? 2 : 0;
        int scrolls = 0;
        while (pending.Count > 0 && scrolls <= _registration.Extensions.Count)
        {
            list = SettingsList();
            var rows = list.FindAll(TreeScope_Descendants, groups);
            bool processed = false;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows.GetElement(i);
                if (RowExtension(row, pending) is not string ext || row.CurrentProcessId != _settingsPid) continue;
                bool offscreen = row.CurrentIsOffscreen != 0;
                var button = offscreen ? null : Find(row, "EntityItemButton");
                if (offscreen || button is { CurrentIsOffscreen: not 0 })
                {
                    // Settings virtualizes the list. On the recovery pass bring
                    // an exact match into view once and reacquire it before use.
                    if (!recover || revealed.Contains(ext) || !HasExtension(row.CurrentName, ext) ||
                        row.GetCurrentPattern(UIA_ScrollItemPatternId) is not IUIAutomationScrollItemPattern item)
                        continue;
                    revealed.Add(ext);
                    RequireForeground(_settings);
                    item.ScrollIntoView();
                    Wait(240);
                    processed = true;
                    break;
                }
                if (button == null || button.CurrentProcessId != _settingsPid ||
                    !HasExtension(button.CurrentName, ext)) throw new InvalidOperationException("Unexpected association row");
                pending.Remove(ext);
                if (_registration.IsDefault(ext)) continue;
                unattempted.Remove(ext);
                progress.Report(ext);
                RequireForeground(_settings);
                Invoke(button, _settings);
                Choose(ext);
                // The shell can report the new handler before the chooser's
                // closing animation and the Settings row refresh have ended.
                Wait(120);
                processed = true;
                break; // Rows may have been recycled by the Settings list.
            }
            if (processed || pending.Count == 0) continue;
            if (scrolls == 0 && topRetries > 0)
            {
                // The first rows can still be unrealized after returning to the top.
                topRetries--;
                Wait(125);
                continue;
            }

            if (Scroll(list) is not { CurrentVerticallyScrollable: 1, CurrentVerticalScrollPercent: < 99.95 } scroll)
                break;
            double next = scroll.CurrentVerticalScrollPercent + Math.Max(.5, scroll.CurrentVerticalViewSize * .75);
            RequireForeground(_settings);
            scroll.SetScrollPercent(-1, Math.Min(100, next));
            scrolls++;
            Wait(300);
        }
    }

    private static bool HasExtension(string text, string extension)
    {
        int start = text.IndexOf(extension, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || start > 0 && char.IsAsciiLetterOrDigit(text[start - 1])) return false;
        int end = start + extension.Length;
        return end == text.Length || !(char.IsAsciiLetterOrDigit(text[end]) || text[end] is '_' or '.');
    }

    private void Choose(string ext)
    {
        // Windows hosts this dialog in a separate process. Its accessible
        // group is parented to the Set default button, not the Settings page.
        var timer = Stopwatch.StartNew();
        nint chooser = 0;
        while (timer.ElapsedMilliseconds < 8000)
        {
            Wait();
            var hwnd = GetForegroundWindow();
            if (hwnd == 0) continue;
            if (chooser != 0 && hwnd != chooser) throw new OperationCanceledException();
            if (hwnd == _settings) continue;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (!Host(pid, @"System32\OpenWith.exe")) throw new OperationCanceledException();
            chooser = hwnd;
            var focus = _ui.GetFocusedElement();
            if (focus == null || focus.CurrentProcessId != pid) continue;
            var group = focus;
            Element? save = null;
            for (int i = 0; i < 8 && group != null && group.CurrentProcessId == pid; i++)
            {
                if (group.CurrentControlType == UIA_GroupControlTypeId && HasExtension(group.CurrentName, ext))
                {
                    save = Find(group, "OpenWith_SingleButton");
                    if (save != null) break;
                }
                group = _ui.ControlViewWalker.GetParentElement(group);
            }
            if (save == null || group == null) continue;
            var header = Find(group, "HeaderTextBlock");
            var apps = Find(group, "OpenWith_GroupedAppList");
            if (apps == null || header == null) continue;
            if (header.CurrentProcessId != pid || apps.CurrentProcessId != pid ||
                save.CurrentProcessId != pid || !HasExtension(header.CurrentName, ext))
                throw new OperationCanceledException();

            var target = PlayerItem(apps, pid);
            if (target == null)
            {
                if (timer.ElapsedMilliseconds < 3000) continue;
                throw new InvalidOperationException("Luma Player is unavailable");
            }
            if (target.GetCurrentPattern(UIA_SelectionItemPatternId) is not IUIAutomationSelectionItemPattern choice)
                throw new InvalidOperationException("Unavailable app list");

            RequireForeground(hwnd);
            if (target.CurrentIsOffscreen != 0)
            {
                var scroll = (IUIAutomationScrollItemPattern)target.GetCurrentPattern(UIA_ScrollItemPatternId);
                RequireForeground(hwnd);
                scroll.ScrollIntoView();
                Wait(180);
            }
            if (target.CurrentIsOffscreen != 0 || !IsPlayer(target) || !HasExtension(header.CurrentName, ext))
                throw new OperationCanceledException();
            RequireForeground(hwnd);
            choice.Select();
            Wait(100);
            if (choice.CurrentIsSelected != 1 || !HasExtension(header.CurrentName, ext) ||
                target.CurrentIsOffscreen != 0 || !IsPlayer(target)) throw new OperationCanceledException();
            RequireForeground(hwnd);
            Invoke(save, hwnd);
            var close = Stopwatch.StartNew();
            while (close.ElapsedMilliseconds < 4500)
            {
                Wait(90);
                var active = GetForegroundWindow();
                if (active == _settings && _registration.IsDefault(ext)) return;
                if (active != 0 && active != hwnd && active != _settings) throw new OperationCanceledException();
            }
            throw new TimeoutException("Windows did not confirm the assignment");
        }
        throw new TimeoutException("No file type chooser");
    }

    private Element? PlayerItem(Element apps, int pid)
    {
        var items = apps.FindAll(TreeScope_Descendants,
            _ui.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_ListItemControlTypeId));
        Element? candidate = null;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items.GetElement(i);
            if (item.CurrentProcessId != pid || !IsPlayer(item)) continue;
            if (candidate != null) throw new InvalidOperationException("Ambiguous Luma Player registration");
            candidate = item;
        }
        return candidate;
    }

    // A freshly installed application can have a localized "New" badge
    // appended to the accessible list item name. Match its exact label.
    private bool IsPlayer(Element item) => item.CurrentName == "Luma Player" ||
        item.FindFirst(TreeScope_Descendants, _ui.CreateAndCondition(
            _ui.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_TextControlTypeId),
            _ui.CreatePropertyCondition(UIA_NamePropertyId, "Luma Player"))) != null;
}
