using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.Runtime.InteropServices;

partial class Desk
{

    readonly StackPanel spacePage=Column();
    readonly TextBlock spaceTitle=Label("Storage",27,white,true), spaceSub=Label("Choose a drive or folder to scan",14,soft);
    ScrollViewer spaceScroll;
    CancellationTokenSource spaceCancel;
    SpaceResult spaceResult;
    Button spaceAction,spaceBack;
    string spaceRoot,spaceHere;
    Dictionary<string,string> spaceHealth=new();
    int spaceTab;
    void Space()
    {
        Width=Math.Min(SystemParameters.WorkArea.Width,960);Height=Math.Min(SystemParameters.WorkArea.Height,750);MinWidth=760;MinHeight=540;
        spacePath=Path.Combine(testing ? Path.GetFullPath("Space-"+Guid.NewGuid().ToString("N")):
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Interrupted","Space"),"library.json");
        try { spaceConfig=File.Exists(spacePath)?JsonSerializer.Deserialize<SpaceConfig>(File.ReadAllText(spacePath)):new(); }
        catch {status.Text="Could not read the Space library. Check library.json.";Bottom(status);return;}
        spaceBack=Btn("Drives",SpaceHome);
        spaceAction=Btn("Scan folder",()=>{
            if(spaceCancel!=null){spaceCancel.Cancel();return;}
            string folder=SpacePick("Choose a folder to scan");
            if(folder!=null)_=SpaceScan(folder);
        },true);
        AddTop(Pair(Column(spaceTitle,spaceSub),Row(spaceBack,spaceAction)));
        Bottom(status);
        spaceScroll=new ScrollViewer{Content=spacePage,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(spaceScroll);
        Closed+=(_,_)=>spaceCancel?.Cancel();
        if(testing)return;
        SpaceHome();
        Loaded+=async(_,_)=>{
            spaceHealth=await SpaceHealth();
            if(spaceTab==-1 && spaceCancel==null)SpaceHome();
        };
    }
    void SpaceNotice(string message,Brush color=null)
    {
        status.Text=message;status.ToolTip=message;status.Foreground=color??soft;
    }
    void SpaceReset(int tab,string title,string subtitle)
    {
        spaceTab=tab;spacePage.Children.Clear();spaceScroll.ScrollToTop();
        spaceTitle.Text=title; spaceTitle.ToolTip=title;spaceSub.Text=subtitle;spaceSub.ToolTip=subtitle;
        spaceBack.Visibility=tab==-1?Visibility.Collapsed:Visibility.Visible;
    }
    string SpacePick(string title)
    {
        var d=new OpenFolderDialog{Title=title};return d.ShowDialog(this)==true?d.FolderName:null;
    }
    void SpaceAdd(UIElement element,int after=12)
    {
        spacePage.Children.Add(new Border{Child=element,Margin=new Thickness(0,0,10,after)});
    }
    void SpaceHome()
    {
        SpaceReset(-1,"Storage overview","Choose a drive, a folder or your media server");
        SpaceAdd(Pair(Label("Drives",19,white,true),Row(Btn("History",SpaceHistory),Btn($"Exclusions  ·  {spaceConfig.Excluded.Count}",SpaceExclusions))));
        foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network))
        {
            try{
                if(!drive.IsReady || drive.TotalSize<=0)continue;
                long total=drive.TotalSize,available=drive.AvailableFreeSpace;
                var used=1-available/(double)total;
                var meter=new Grid{Height=7,Margin=new Thickness(0,10,12,0)};
                meter.ColumnDefinitions.Add(new(){Width=new GridLength(used,GridUnitType.Star)});
                meter.ColumnDefinitions.Add(new(){Width=new GridLength(1-used,GridUnitType.Star)});
                var strip=new Border{Background=edge,CornerRadius=new CornerRadius(4)};
                Grid.SetColumnSpan(strip,2);meter.Children.Add(strip);
                meter.Children.Add(new Border{Background=used>.9?red:lime,CornerRadius=new CornerRadius(4)});
                string health=spaceHealth.GetValueOrDefault(drive.Name,"Health unavailable");
                var title=Label($"{drive.Name}   {drive.VolumeLabel}",17,white,true);
                var stats=Label($"{SpaceSize(available)} free of {SpaceSize(total)}    ·    {health}  ",14,soft);
                SpaceAdd(Box(Pair(Column(Pair(title,stats),meter),Btn("Scan",async()=>await SpaceScan(drive.Name)))),0);
            }catch(Exception e) when(SpaceSkipError(e)){}
        }
        SpaceAdd(Label("Quick scans",19,white,true),8);
        void Quick(string title,string path,bool media=false)
        {
            var text=Label(path,14,soft);text.ToolTip=path;
            var group=Row();
            if(media)group.Children.Add(Btn("Change",()=>{
                var p=SpacePick("Choose your media library");
                if(p==null)return;
                spaceConfig.Media=p;SpaceSave();SpaceHome();
            }));
            group.Children.Add(Btn("Scan",async()=>await SpaceScan(path)));
            SpaceAdd(Box(Pair(Column(Label(title,16,white,true),text),group),11),0);
        }
        Quick("Jellyfin library",spaceConfig.Media,true);
        Quick("Downloads",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"));
        Quick("Temporary files",Path.GetTempPath());
        SpaceNotice("Scans stay local. Linked, offline, system and excluded items are skipped.");
    }
    void SpaceHistory()
    {
        SpaceReset(-2,"Scan history","Logical file size per folder   ·   Last 200 scans");
        SpaceNotice("Size changes compare scans of the same path. Exclusions can affect the result.");
        if(spaceConfig.History.Count==0)SpaceAdd(Box(Label("Scan a location to start tracking growth.",16,soft)));
        var samples=spaceConfig.History;
        for(int i=samples.Count-1;i>=0;i--)
        {
            var item=samples[i];
            var previous=samples.Take(i).LastOrDefault(s=>StringComparer.OrdinalIgnoreCase.Equals(s.Path,item.Path));
            var delta=item.Bytes-(previous?.Bytes??item.Bytes);
            string diff=previous==null?"First scan":delta==0?"No change":(delta>0?"+":"−")+SpaceSize(Math.Abs(delta));
            var info=Label(item.Path,16,white,true);info.ToolTip=item.Path;
            SpaceAdd(Box(Pair(Column(info,Label($"{item.At.ToLocalTime():g}   ·   {item.Count:N0} files",14,soft)),Row(Label($"{SpaceSize(item.Bytes)}    ·    {diff}   ",15,lime),Btn("Rescan",async()=>await SpaceScan(item.Path))))),0);
        }
    }
    void SpaceExclusions()
    {
        SpaceReset(-3,"Exclusions","These folders and everything beneath them will be skipped");
        SpaceAdd(Btn("+  Exclude folder",()=>{
            var p=SpacePick("Choose a folder to exclude");
            if(p==null)return;
            if(!spaceConfig.Excluded.Contains(p,StringComparer.OrdinalIgnoreCase))spaceConfig.Excluded.Add(p);
            SpaceSave();SpaceExclusions();
        },true));
        foreach(var path in spaceConfig.Excluded){
            var text=Label(path);text.ToolTip=path;
            SpaceAdd(Box(Pair(text,Btn("Remove",()=>{spaceConfig.Excluded.Remove(path);SpaceSave();SpaceExclusions();}))),0);
        }
        SpaceNotice("Preferences are saved on this PC.");
    }
    void SpaceBusy(bool busy)
    {
        spaceBack.IsEnabled=spacePage.IsEnabled=!busy;
        spacePage.Opacity=busy ? .48 : 1;
        spaceAction.Content=busy?"Cancel":"Scan folder";
    }
    async Task SpaceWork(Func<CancellationToken,IProgress<string>,Task> work)
    {
        if(spaceCancel!=null)return;
        using var cancel=new CancellationTokenSource();
        spaceCancel=cancel;SpaceBusy(true);
        var progress=new Progress<string>(message=>{if(spaceCancel==cancel)SpaceNotice(message);});
        try{await work(cancel.Token,progress);}
        catch(OperationCanceledException){SpaceNotice("Cancelled. No files were changed.");}
        catch(Exception e){SpaceNotice(e.Message,red);}
        finally{spaceCancel=null;SpaceBusy(false);}
    }
    Task SpaceScan(string folder)=>SpaceWork(async (token,progress)=>{
        string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        SpaceNotice("Scanning "+root,lime);
        var excludes=spaceConfig.Excluded.ToArray();
        var result=await Task.Run(()=>SpaceWalk(root,excludes,token,progress),token);
        token.ThrowIfCancellationRequested();
        spaceRoot=spaceHere=root;spaceResult=result;
        spaceConfig.History.Add(new(root,DateTime.UtcNow,result.Total,result.Files.Count));
        if(spaceConfig.History.Count>200)spaceConfig.History.RemoveAt(0);
        SpaceResults(0);
        SpaceSave();
    });
    Task SpaceDuplicates()=>SpaceWork(async (token,progress)=>{
        SpaceNotice("Finding files with matching content…",lime);
        int errors=await Task.Run(()=>SpaceHashes(spaceResult,token,progress),token);
        token.ThrowIfCancellationRequested();
        SpaceResults(2);
        SpaceNotice($"Compared SHA-256 content hashes   ·   {errors:N0} unreadable or changed files   ·   Hard links may share storage.");
    });
    void SpaceResults(int tab)
    {
        var data=spaceResult;
        string location=tab==0?spaceHere:spaceRoot;
        string namePart=Path.GetFileName(location);
        SpaceReset(tab,string.IsNullOrEmpty(namePart)?location:namePart,
            $"{SpaceSize(data.Total)} scanned   ·   {data.Files.Count:N0} files   ·   {data.Skips:N0} skipped   ·   {location}");
        spaceTitle.ToolTip=location;
        var tabs=Row(Btn("Map",()=>SpaceResults(0),tab==0),Btn("Largest files",()=>SpaceResults(1),tab==1),
            Btn("Duplicates",async()=>{if(data.Duplicates==null)await SpaceDuplicates();else SpaceResults(2);},tab==2),
            Btn("90+ days",()=>SpaceResults(3),tab==3));
        var controls=Row();
        if(tab==0 && spaceHere!=spaceRoot)controls.Children.Add(Btn("Up",()=>{spaceHere=Path.GetDirectoryName(spaceHere);SpaceResults(0);}));
        controls.Children.Add(Btn("Rescan",async()=>await SpaceScan(spaceRoot)));
        SpaceAdd(Pair(tabs,controls));
        SpaceNotice(tab switch{0=>"Select a tile to explore. Sizes count file lengths, including hard links.",2=>"SHA-256 matches   ·   Hard links may share storage.",3=>"Last modified more than 90 days ago. Review each file before recycling.",_=>"Select Preview to inspect a file."});
        var list=tab switch{0=>SpaceChildren(data,spaceHere),1=>data.Files,2=>data.Duplicates,_=>data.Files.Where(SpaceOld).ToList()};
        if(list.Count==0){SpaceAdd(Box(Label("No matching files",16,soft)));return;}
        if(tab==0 && list[0].Bytes>0)SpaceMap(list);
        SpaceAdd(Label(tab switch{0=>"Folder contents",1=>"Largest files",2=>$"{list.Count:N0} files with matches",_=>$"{list.Count:N0} older files"},18,white,true));
        int position=0;
        void More()
        {
            var end=Math.Min(position+50,list.Count);
            for(;position<end;position++)
            {
                var item=list[position];
                if(tab==2 && (position==0 || data.Digests[list[position-1].Path]!=data.Digests[item.Path]))
                    SpaceAdd(Label("Matching set   ·   "+data.Digests[item.Path][..10],14,lime),6);
                var name=Label(Path.GetFileName(item.Path),16,white,true);name.ToolTip=item.Path;
                var sub=Label(item.Folder?"Folder":Path.GetDirectoryName(item.Path),14,soft);sub.ToolTip=item.Path;
                SpaceAdd(Box(Pair(Column(name,sub),Row(Label(SpaceSize(item.Bytes)+"    ",15,lime),Btn(item.Folder?"Explore":"Preview",()=>SpaceSelect(item)))),10),0);
            }
            if(position<list.Count)SpaceAdd(Btn("Show more",()=>{spacePage.Children.RemoveAt(spacePage.Children.Count-1);More();}));
        }
        More();
    }
    void SpaceSelect(SpaceItem item)
    {
        if(item.Folder){spaceHere=item.Path;SpaceResults(0);}
        else SpacePreview(item);
    }
    void SpaceMap(List<SpaceItem> items)
    {
        var canvas=new Canvas{Height=210,ClipToBounds=true};
        var visible=items.Take(30).ToList();
        SpaceItem other=null;
        if(items.Count>30){other=new("Other items",items.Skip(30).Sum(f=>f.Bytes),default);visible.Add(other);}
        var colors=new[]{lime,Paint("a4d874"),Paint("89bd70"),Paint("81bc9a"),Paint("a2c7b8"),Paint("c0da97")};
        canvas.SizeChanged+=(_,_)=>{
            canvas.Children.Clear();
            int index=0;
            SpaceLayout(visible,new Rect(0,0,canvas.ActualWidth,canvas.Height),(item,b)=>{
                if(b.Width<5 || b.Height<5)return;
                var title=Path.GetFileName(item.Path);
                var tile=new Border{Background=colors[index++%colors.Length],Width=b.Width-3,Height=b.Height-3,CornerRadius=new CornerRadius(9),
                    ToolTip=title+"   ·   "+SpaceSize(item.Bytes),ClipToBounds=true,Padding=new Thickness(9)};
                if(b.Width>50 && b.Height>38)tile.Child=b.Height>60?Column(Label(title,15,bg,true),Label(SpaceSize(item.Bytes),14,bg)):Label(title,14,bg,true);
                if(item!=other){
                    tile.Cursor=Cursors.Hand;
                    tile.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;SpaceSelect(item);};
                    tile.MouseEnter+=(_,_)=>tile.Opacity=.8;
                    tile.MouseLeave+=(_,_)=>tile.Opacity=1;
                }
                Canvas.SetLeft(tile,b.X);Canvas.SetTop(tile,b.Y);canvas.Children.Add(tile);
            });
        };
        SpaceAdd(canvas);
    }
}
