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

    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpaceOperation
    {
        void Advise();void Unadvise();void SetOperationFlags(uint flags);void SetProgressMessage();void SetProgressDialog();
        void SetProperties();void SetOwnerWindow(IntPtr owner);void ApplyPropertiesToItem();void ApplyPropertiesToItems();
        void RenameItem();void RenameItems();void MoveItem();void MoveItems();void CopyItem();void CopyItems();
        void DeleteItem([MarshalAs(UnmanagedType.IUnknown)]object item,IntPtr sink);
        void DeleteItems();void NewItem();void PerformOperations();void GetAnyOperationsAborted(out int aborted);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object result);
    static void SpaceRecycle(string path,Window owner)
    {
        var iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out var item);
        var operation=(ISpaceOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
        try
        {
            operation.SetOwnerWindow(new System.Windows.Interop.WindowInteropHelper(owner).Handle);
            // Request the Recycle Bin, keep native warnings if Windows cannot recycle the file.
            operation.SetOperationFlags(0x80000 | 0x4000 | 0x40);
            operation.DeleteItem(item,IntPtr.Zero);operation.PerformOperations();
            operation.GetAnyOperationsAborted(out int aborted);
            if(aborted!=0 || File.Exists(path))throw new IOException("Recycle operation cancelled.");
        }
        finally{Marshal.ReleaseComObject(operation);Marshal.ReleaseComObject(item);}
    }
    static bool SpaceCanRecycle(SpaceItem f)
    {
        if(f.Folder || !SpaceCurrent(f) || new DriveInfo(Path.GetPathRoot(f.Path)).DriveType!=DriveType.Fixed)return false;
        string[] systemPaths={Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),AppContext.BaseDirectory};
        return !systemPaths.Any(dir=>!string.IsNullOrWhiteSpace(dir) && SpaceUnder(f.Path,dir));
    }
    static FrameworkElement SpaceVisual(SpaceItem f)
    {
        string ext=Path.GetExtension(f.Path).ToLowerInvariant();
        if(ext is ".txt" or ".json" or ".md" or ".log" or ".csv" or ".xml" or ".ini" or ".cs" or ".py")
        {
            using var reader=File.OpenText(f.Path);
            var chars=new char[5000];int read=reader.ReadBlock(chars,0,chars.Length);
            var text=Label(new string(chars,0,read),14);
            text.TextWrapping=TextWrapping.Wrap;
            return new ScrollViewer{Content=text,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=280};
        }
        if(f.Bytes<32*1024*1024 && ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp")
        {
            using var stream=File.OpenRead(f.Path);
            var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.DecodePixelWidth=560;
            bitmap.StreamSource=stream;bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.EndInit();
            return new Image{Source=bitmap,MaxHeight=280};
        }
        return Label("Metadata only for this file type or size.",15,soft);
    }
    void SpacePreview(SpaceItem f)
    {
        SpaceValidate(f.Path);
        if(!SpaceCurrent(f)){SpaceNotice("File changed. Rescan before previewing.",red);return;}
        var dialog=new Window{Owner=this,Title="Space   ·   File preview",Width=620,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
            Background=bg,Foreground=white,FontFamily=FontFamily,FontSize=15};
        FrameworkElement view;
        try{view=SpaceVisual(f);}catch{view=Label("This preview is unavailable.",15,soft);}
        var path=Label(f.Path,14,soft);path.ToolTip=f.Path;
        var meta=Label($"{SpaceSize(f.Bytes)}   ·   Modified {f.Modified.ToLocalTime():g}",15,lime);
        meta.Margin=new Thickness(0,8,0,14);
        bool changed=false;
        var recycle=Btn("Recycle",()=>{
            if(testing || MessageBox.Show(dialog,"Move this file to the Recycle Bin?\n\n"+f.Path+"\n\nCancel if Windows offers permanent deletion.","Space",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            SpaceValidate(f.Path);
            if(!SpaceCanRecycle(f) || spaceConfig.Excluded.Any(dir=>SpaceUnder(f.Path,dir)))throw new IOException("File changed or is protected. Rescan first.");
            SpaceRecycle(f.Path,dialog);
            changed=true;dialog.Close();
        });
        recycle.Foreground=red;
        recycle.IsEnabled=!testing && SpaceCanRecycle(f);
        recycle.ToolTip="Only individual files on fixed local drives can be recycled.";
        var content=Column(Label(Path.GetFileName(f.Path),20,white,true),path,meta,Box(view),Pair(Row(Btn("Show folder",()=>Open(Path.GetDirectoryName(f.Path))),recycle),Btn("Close",dialog.Close,true)));
        content.Margin=new Thickness(20);dialog.Content=content;
        dialog.ShowDialog();
        if(changed)_=SpaceScan(spaceRoot);
    }
    async Task TestSpace(Action<bool,string> check)
    {
        var shell=(ISpaceOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
        try{shell.SetOperationFlags(0x80000 | 0x4000 | 0x40);check(true,"Windows recycle interface available without deleting files");}
        finally{Marshal.ReleaseComObject(shell);}
        string sample=Path.Combine(Path.GetDirectoryName(spacePath),"Sample library");
        string dir=Path.Combine(sample,"Music"), excluded=Path.Combine(sample,"Protected");
        Directory.CreateDirectory(dir);Directory.CreateDirectory(excluded);
        File.WriteAllText(Path.Combine(excluded,"private.txt"),"excluded");
        foreach(var (name,length) in new[]{("Movies",160000),("Series",100000),("Downloads",35000)})
        {
            var category=Directory.CreateDirectory(Path.Combine(sample,name));
            File.WriteAllBytes(Path.Combine(category.FullName,"sample.bin"),new byte[length]);
        }
        var path=Path.Combine(dir,"song.txt");File.WriteAllText(path,new string('a',30000));
        File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-120));
        File.WriteAllText(Path.Combine(dir,"different.txt"),new string('b',30000));
        File.WriteAllText(Path.Combine(sample,"same.txt"),new string('a',30000));
        spaceConfig.Excluded.Add(excluded);
        await SpaceScan(sample);
        check(spaceResult?.Files.Count==6 && spaceResult.Total==385000 && spaceResult.Skips==1,"Folder scan, sizes and exclusions");
        check(spaceResult.Files.Count(SpaceOld)==1 && SpaceVisual(spaceResult.Files.Single(SpaceOld)) is ScrollViewer,"Old-file filter and bounded text preview");
        var entries=SpaceChildren(spaceResult,sample);
        check(entries.Count==5 && entries.Single(e=>e.Path==dir).Bytes==60000,"Folder aggregation");
        double area=0;SpaceLayout(entries,new Rect(0,0,200,100),(_,b)=>area+=b.Width*b.Height);
        check(Math.Abs(area-20000)<0.01,"Treemap covers available area");
        SpaceSelect(entries.Single(e=>e.Path==dir));
        check(spaceHere==dir,"Treemap drill-down");
        await SpaceDuplicates();
        check(spaceResult.Duplicates?.Count==2 && spaceResult.Duplicates.Any(i=>i.Path==path),"SHA-256 excludes size-only matches");
        File.AppendAllText(path,"abc");
        check(!SpaceCurrent(spaceResult.Files.Single(SpaceOld)),"Changed file guard");
        await SpaceScan(sample);
        var saved=JsonSerializer.Deserialize<SpaceConfig>(File.ReadAllText(spacePath));
        check(saved.History.Count==2 && saved.History[1].Bytes-saved.History[0].Bytes==3,"Growth history persisted");
        try{SpaceWalk(sample,Array.Empty<string>(),new CancellationToken(true));throw new Exception("Cancellation ignored");}
        catch(OperationCanceledException){check(true,"Cancellation");}
    }
}
