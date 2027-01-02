using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Interop.UIAutomationClient;
using static Interop.UIAutomationClient.UIA_PropertyIds;
using static Interop.UIAutomationClient.UIA_PatternIds;
using static Interop.UIAutomationClient.TreeScope;
using Element=Interop.UIAutomationClient.IUIAutomationElement;

namespace LumaPlayer;
internal sealed partial class PlayerWindow
{
    private static IEnumerable<FrameworkElement> SourceElements(DependencyObject n) {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(n);++i) {
            var e=VisualTreeHelper.GetChild(n,i);
            if(e is FrameworkElement el)yield return el;
            foreach(var child in SourceElements(e)) yield return child;
        }
    }
    private static void SourceInvoke(FrameworkElement e) {
        var peer=FrameworkElementAutomationPeer.CreatePeerForElement(e)!;
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }
    private static void SourceExpect(bool ok,string message) {
        if (!ok)throw new InvalidOperationException(message);
        StartupLog.Mark("SOURCES "+message);
    }
    private async Task SourceClick(FrameworkElement el,double offset)
    {
        var pt=el.XamlRoot.CoordinateConverter.ConvertLocalToScreen(el.TransformToVisual(_root).TransformPoint(new(offset,el.ActualHeight/2)));
        var hit=WindowFromPoint(new(pt.X,pt.Y));
        if (GetForegroundWindow()!=_hwnd || hit!=_hwnd && !IsChild(_hwnd,hit))throw new Exception("Not over the test window");
        SetCursorPos(pt.X,pt.Y);await Task.Delay(90);
        if (GetForegroundWindow()!=_hwnd)throw new Exception("Focus change");
        mouse_event(2,0,0,0,0);mouse_event(4,0,0,0,0);
        await Task.Delay(450);
    }
    private void FillNativeDialog(string? value) {
        nint dialog=0;
        for(int i=0;i<120;i++) {
            dialog=GetForegroundWindow();
            if(GetWindow(dialog,4)==_hwnd && GetClassLongW(dialog,-32)==32770 && HasFileView(dialog))break;
            Thread.Sleep(50);
        }
        GetWindowThreadProcessId(dialog,out int pid);
        SourceExpect(GetWindow(dialog,4)==_hwnd && GetClassLongW(dialog,-32)==32770 && pid==Environment.ProcessId && HasFileView(dialog),
            "native Windows picker opened");
        Thread.Sleep(440);
        IUIAutomation ui=new CUIAutomation8();
        var window=ui.ElementFromHandle(dialog);
        Element? ByID(string id)=>window.FindFirst(TreeScope_Descendants,ui.CreatePropertyCondition(UIA_AutomationIdPropertyId,id));
        if (value!=null) {
            var choices=window.FindAll(TreeScope_Descendants,ui.CreatePropertyCondition(UIA_ControlTypePropertyId,UIA_ControlTypeIds.UIA_EditControlTypeId));
            Element? edit=null;
            for(int j=0;j<choices.Length;j++) {
                var choice=choices.GetElement(j);
                StartupLog.Mark($"SOURCES edit {choice.CurrentClassName} {choice.CurrentAutomationId} {choice.CurrentName}");
                if (choice.CurrentName.StartsWith("File name") || choice.CurrentName.StartsWith("Folder"))edit=choice;
            }
            edit??=ByID("1148");
            if (edit==null)throw new Exception("No filename edit");
            edit.SetFocus(); Thread.Sleep(130);
            var writer=edit.GetCurrentPattern(UIA_ValuePatternId) as IUIAutomationValuePattern
                ?? (IUIAutomationValuePattern) ByID("1148")!.GetCurrentPattern(UIA_ValuePatternId);
            if(File.Exists(value)){
                writer.SetValue(Path.GetDirectoryName(value));
                ((IUIAutomationInvokePattern)ByID("1")!.GetCurrentPattern(UIA_InvokePatternId)).Invoke();
                Thread.Sleep(900);
                if(GetForegroundWindow()!=dialog)throw new Exception("Lost selection dialog");
                var rows=window.FindAll(TreeScope_Descendants,ui.CreatePropertyCondition(UIA_ControlTypePropertyId,UIA_ControlTypeIds.UIA_ListItemControlTypeId));
                int count=0;
                for(int i=0;i<rows.Length;i++){
                    var row=rows.GetElement(i);
                    if(row.CurrentName is "Alpha.mp4" or "Alpha" or "Beta.mp3" or "Beta"){
                        var select=(IUIAutomationSelectionItemPattern)row.GetCurrentPattern(UIA_SelectionItemPatternId);
                        if(count++==0)select.Select();else select.AddToSelection();
                    }
                }
                SourceExpect(count==2,"selected both file rows using Explorer");
            }
            else writer.SetValue(value);
            Thread.Sleep(130);
            StartupLog.Mark($"SOURCES target edit={edit.CurrentAutomationId} {edit.CurrentClassName} wrote={writer.CurrentValue==value}");
        }
        if(GetForegroundWindow()!=dialog)throw new Exception("Native window focus changed");
        var button=window.FindFirst(TreeScope_Descendants,ui.CreateAndCondition(
            ui.CreatePropertyCondition(UIA_AutomationIdPropertyId,value==null?"2":"1"),
            ui.CreatePropertyCondition(UIA_ControlTypePropertyId,UIA_ControlTypeIds.UIA_ButtonControlTypeId)))??throw new Exception("No commit or cancel");
        StartupLog.Mark($"SOURCES native action {button.CurrentClassName} {button.CurrentName}");
        ((IUIAutomationInvokePattern)button.GetCurrentPattern(UIA_InvokePatternId)).Invoke();
    }
    private async Task CheckSourcesAsync() {
        string name="测试列表";
        _library.CreatePlaylist(name);
        var root=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"TestFiles"));
        var sub=root.CreateSubdirectory("Episodes").CreateSubdirectory("Sub");
        string first=Path.Combine(root.FullName,"Alpha.mp4"),second=Path.Combine(root.FullName,"Beta.mp3"),third=Path.Combine(sub.FullName,"Third.mp4");
        foreach(var file in new[]{first,second,third})File.WriteAllText(file,"");
        File.WriteAllText(Path.Combine(sub.FullName,"Notes.txt"),"");
        var initial=CurrentFile;var gen=_player!.FileGeneration;
        foreach(var list in new[]{false,true}) {
            if(list) {await Task.Delay(3000);Navigate(Location.Playlist,name);}else Navigate(Location.Queue);
            await Task.Delay(720);
            if(!list) {
                var at=_back.XamlRoot.CoordinateConverter.ConvertLocalToScreen(_back.TransformToVisual(_root).TransformPoint(new(_back.ActualWidth/2,_back.ActualHeight/2)));
                if(GetForegroundWindow()!=_hwnd)throw new Exception("Focus change");
                int enters=0,exits=0;
                _back.PointerEntered+=(_,_)=>enters++;
                _back.PointerExited+=(_,_)=>exits++;
                foreach(int delta in new[]{90,48,29,19,13,9,6,4,1,0}){
                    SetCursorPos(at.X,at.Y+delta);await Task.Delay(34);
                }
                mouse_event(1,2,1,0,0);await Task.Delay(305);
                var nodes=VisualTreeHelper.FindElementsInHostCoordinates(_back.TransformToVisual(_root).TransformPoint(new(14,14)),_root);
                StartupLog.Mark($"SOURCES Back tree={string.Join(",",nodes.Take(14).Select(x=>x==_back?"back":x.GetType().Name))} enter={enters} exit={exits}");
                GetCursorPos(out var actual);var hit=WindowFromPoint(actual);
                var htc=SendMessageW(_hwnd,0x84,0,(nint)(actual.X+(actual.Y<<16)));
                StartupLog.Mark($"SOURCES Back actual={actual} hit={hit==_hwnd} ht={htc} input={_back.IsHitTestVisible} title={_titleBar.IsHitTestVisible} heading={_heading.IsHitTestVisible} over={_overCaption}");
                StartupLog.Mark($"SOURCES Back enabled={_back.IsEnabled} hover={_back.IsPointerOver} back={_back.CornerRadius.TopLeft} volume={_volumeButton.CornerRadius.TopLeft} _trail={_trail.Count} pt={at.X},{at.Y}");
                await CaptureMenu("back",0,0,320,94,()=>{});
                SourceExpect(Math.Abs(_back.ActualWidth-_back.ActualHeight)<=.01 &&
                    _back.CornerRadius.Equals(_volumeButton.CornerRadius), $"Back hover {_back.ActualWidth} x {_back.ActualHeight}");
            }
            if(!list) {
                await SourceClick(_back,14);
                StartupLog.Mark($"SOURCES Back clicked page={_page}");
                if(_page!=Location.Queue){Navigate(Location.Queue);await Task.Delay(660);}
            }
            string[] Read()=>list?SortedPlaylist(name):_files;
            var before=Read().Length;
            SourceExpect(SortOrder==0 && (list?before==0:before==1),"A-Z and correct destination "+_page);
            async Task<MenuFlyout> Open(int where) {
                var b=SourceElements(_content).OfType<DropDownButton>().Single(x=>AutomationProperties.GetAutomationId(x)=="AddMedia");
                var menu=(MenuFlyout)b.Flyout;
                if(where==0){
                    var pt=b.XamlRoot.CoordinateConverter.ConvertLocalToScreen(b.TransformToVisual(_root).TransformPoint(new(14,b.ActualHeight/2)));
                    SetCursorPos(pt.X,pt.Y);await Task.Delay(280);StartupLog.Mark($"SOURCES Back comparison Add over={b.IsPointerOver}");
                }
                await SourceClick(b,where==0?14:where==1?b.ActualWidth/2:b.ActualWidth-12);
                SourceExpect(!_modal && !_picking && menu.Items.Count==3 && menu.Items.All(i=>i.IsLoaded) && menu.Items.OfType<MenuFlyoutItem>().All(i=>string.IsNullOrEmpty(i.KeyboardAcceleratorTextOverride))
                    && menu.Items.OfType<MenuFlyoutItem>().Select(i=>i.Text).SequenceEqual(new[]{"文件","文件夹","URL"}),
                    _page+" menu only, hit "+where);
                return menu;
            }
            var open=await Open(0);
            var c=AppWindow.ClientSize;
            await CaptureMenu(list?"playlist":"queue",0,0,c.Width-2,Math.Min(c.Height-2,405),()=>{});
            open.Hide();await Task.Delay(280);
            var urlMenu=await Open(2);
            SourceInvoke(urlMenu.Items[2]);await Task.Delay(560);
            var dlg=SourceElements(_root).OfType<ContentDialog>().Single();
            var input=(TextBox)dlg.Content;
            var url="https://example.invalid/"+(list?"List":"Queue")+".mp4";
            input.Text=url;
            SourceInvoke(SourceElements(dlg).OfType<Button>().Single(x=>x.Name=="PrimaryButton"));
            await Task.Delay(690);
            SourceExpect(Read().Contains(url) && Read().Length==before+1 && (!list || !_files.Contains(url)),_page+" URL only went to target");
            foreach (int i in new[]{-1,0,1}) {
                var menu=await Open(i<0?1:i);
                var task=Task.Run(()=>FillNativeDialog(i switch {-1=>null,0=>first,_=>sub.Parent!.FullName}));
                SourceInvoke(menu.Items[Math.Max(i,0)]);
                await task;
                for(int j=0;j<100 && _picking;j++)await Task.Delay(60);
                await Task.Delay(510);
                StartupLog.Mark($"SOURCES actual picker={_picking} entries={Read().Length} notice={_notice.Message}");
                SourceExpect(!_picking && Read().Length==before+(i==-1?1:i==0?3:4) && (i==-1 || Read().Contains(first) && Read().Contains(second)) &&
                    (i!=1 || Read().Contains(third)), _page+" picker result "+i);
            }
            SourceExpect(_player.FileGeneration==gen && CurrentFile==initial && _player.Paused && _files.Length==5,"playback preserved "+_page);
        }
    }
}
