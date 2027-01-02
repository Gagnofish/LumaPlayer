using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace LumaPlayer;
internal sealed partial class PlayerWindow
{
    private async Task ListsAsync()
    {
        static void Check(bool result,string text) {
            if(!result)throw new InvalidOperationException("LISTCHECK "+text);
            StartupLog.Mark("LISTCHECK PASS "+text);
        }
        static IEnumerable<FrameworkElement> Elements(DependencyObject n) {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(n);++i) {
                var e=VisualTreeHelper.GetChild(n,i);
                if(e is FrameworkElement el)yield return el;
                foreach(var child in Elements(e)) yield return child;
            }
        }
        static void Click(Button element) {
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(element)!;
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }
        SetFullScreen(false);await Task.Delay(510);
        var win=AppWindow.Size;var c=AppWindow.ClientSize;
        AppWindow.Resize(new(950+win.Width-c.Width,645+win.Height-c.Height));
        await Task.Delay(300);
        var current=CurrentFile;
        var id=_player!.FileGeneration;
        var temp=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"Series"));
        var sub=temp.CreateSubdirectory("Episodes");
        var a=Path.Combine(temp.FullName,"Zebra.mp4");
        var b=Path.Combine(sub.FullName,"Alpha.mp3");
        File.WriteAllText(a,"");File.WriteAllText(b,"");
        File.WriteAllText(Path.Combine(temp.FullName,"Notes.txt"),"");
        const string u="https://example.invalid/Beta.mp4?q=abc";
        const string title="New playlist";
        _lastMediaFolder=temp.FullName;
        foreach (var list in new[]{false,true}) {
            if(list) { _library.CreatePlaylist(title); Navigate(Location.Playlist,title); }
            else Navigate(Location.Queue);
            await Task.Delay(850);
            var buttons=Elements(_content).OfType<Button>().ToList();
            var add=buttons.Single(el=>AutomationProperties.GetAutomationId(el)=="AddMedia");
            Check(add.Flyout==null && add.IsEnabled && buttons.Count(el=>AutomationProperties.GetAutomationId(el)=="MediaSort")==1 && SortOrder==0,"single Add button and A-Z "+_page);
            Click(add);
            await Task.Delay(740);
            var dlg=Elements(_root).OfType<ContentDialog>().Single();
            var entries=Elements(dlg).OfType<ListView>().Single();
            var data=entries.Items.Cast<MediaPicker.Entry>().ToArray();
            Check(data.Length==2 && data[0].Folder && data[1].Path==a && !dlg.IsPrimaryButtonEnabled,"mixed browser and filter");
            foreach(var entry in data)entries.SelectedItems.Add(entry);
            var url=Elements(dlg).OfType<TextBox>().Single(e=>AutomationProperties.GetAutomationId(e)=="MediaAddresses");
            var apply=Elements(dlg).OfType<Button>().Single(el=>el.Name=="PrimaryButton");
            if(!list) {
                url.Text="not a media address";
                await Task.Delay(100);
                Click(apply);await Task.Delay(250);
                Check(_picking && entries.SelectedItems.Count==2 && _files.Length==1,"invalid paste preserves selection");
                win=AppWindow.Size;c=AppWindow.ClientSize;
                AppWindow.Resize(new(556+win.Width-c.Width,390+win.Height-c.Height));
                await Task.Delay(370);
                await CaptureMenu("small",0,0,553,386,()=>{});
                var warning=Elements(dlg).OfType<TextBlock>().First(t=>t.Text.Contains("HTTPS"));
                var y=warning.TransformToVisual(_root).TransformPoint(new(0,warning.ActualHeight)).Y;
                var y2=apply.TransformToVisual(_root).TransformPoint(new()).Y;
                Check(y2-y>44 && !warning.IsTextTrimmed,$"validation is visible above buttons {y:F0} {y2:F0}");
                AppWindow.Resize(new(950+win.Width-c.Width,645+win.Height-c.Height));await Task.Delay(450);
            }
            url.Text=u;
            await Task.Delay(170);
            if(!list) {
                await CaptureMenu("picker",135,0,680,640,()=>{});
                Check(Elements(dlg).OfType<TextBlock>().Any(t=>t.Text==Pick("3 selected","已选择 3 项")),"selection count includes URL");
            }
            var primary=Elements(dlg).OfType<Button>().Single(el=>el.Name=="PrimaryButton");
            Check(dlg.IsPrimaryButtonEnabled && primary.IsEnabled,"enabled with checks and URL");
            Click(primary);await Task.Delay(810);
            string[] Read()=>list?SortedPlaylist(title):_files;
            var az=list?new[]{b,u,a}:new[]{b,u,current!,a};
            StartupLog.Mark("LISTCHECK sorted "+string.Join(",",Read().Select(FileLabel)));
            Check(!_picking && Read().SequenceEqual(az),"submit one file + folder + URL to "+_page);
            await CaptureMenu(list?"playlist":"queue",0,40,948,405,()=>{});
            ChangeSort(1);
            Check(Read().SequenceEqual(az.Reverse()),"descending");
            ChangeSort(2);
            Check(DateAdded(u)!=default && (list || Read().Last()==current),"added date");
            ChangeSort(3);
            Check(Read().Length==az.Length && MediaFolder(u)=="example.invalid","folders");
            ChangeSort(0);
            Check(CurrentFile==current && _player.FileGeneration==id && _player.Paused,"current playback preserved");
            if (!list) {
                Shuffle();
                var rem=_shuffled.Select(i=>_files[i]).ToArray();
                ChangeSort(1);
                Check(rem.SequenceEqual(_shuffled.Select(i=>_files[i])),"shuffle order preserved");
                Shuffle();
            }
        }
        Check(_queueOrder==1 && _videoOrder==0 && _musicOrder==0,"separate orders");
        _library.DeletePlaylist(title);
    }
}
