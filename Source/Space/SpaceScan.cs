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

    sealed record SpaceItem(string Path, long Bytes, DateTime Modified, bool Folder = false);
    sealed record SpacePoint(string Path, DateTime At, long Bytes, int Count);
    sealed class SpaceConfig
    {
        public List<string> Excluded {get;set;} = new();
        public List<SpacePoint> History {get;set;} = new();
        public string Media {get;set;} = @"Z:\JELLYFIN";
    }
    sealed class SpaceResult
    {
        public List<SpaceItem> Files = new();
        public int Skips;
        public long Total;
        public List<SpaceItem> Duplicates;
        public Dictionary<string,string> Digests = new(StringComparer.OrdinalIgnoreCase);
    }
    static string SpaceSize(long size)
    {
        int n=0; double v=size;
        while (v>=1024 && n<5) {n++;v/=1024;}
        return $"{v:0.#} " + new[]{"B","KB","MB","GB","TB","PB"}[n];
    }
    static string SpacePrefix(string dir) => Path.TrimEndingDirectorySeparator(dir).TrimEnd('\\') + "\\";
    static bool SpaceUnder(string path,string dir) => path.Equals(dir,StringComparison.OrdinalIgnoreCase) || path.StartsWith(SpacePrefix(dir),StringComparison.OrdinalIgnoreCase);
    static bool SpaceSkipError(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;
    static bool SpaceUnsafe(FileAttributes flags) => (flags & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System)) != 0;
    static void SpaceValidate(string path)
    {
        for (var p=path;p!=null;p=Path.GetDirectoryName(p))
        {
            var attr=File.GetAttributes(p);
            if (attr.HasFlag(FileAttributes.ReparsePoint) || attr.HasFlag(FileAttributes.Offline)) throw new IOException("Linked or offline paths are skipped.");
        }
    }
    static SpaceResult SpaceWalk(string root,string[] excluded,CancellationToken token,IProgress<string> report=null)
    {
        token.ThrowIfCancellationRequested();
        if (!Directory.Exists(root)) throw new IOException("Folder unavailable. Check the location and try again.");
        if (excluded.Any(x=>SpaceUnder(root,x))) throw new IOException("This folder is excluded.");
        SpaceValidate(root);
        var result = new SpaceResult();
        var todo = new Stack<DirectoryInfo>();
        todo.Push(new DirectoryInfo(root));
        while (todo.TryPop(out var dir))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                foreach(var child in dir.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (SpaceUnsafe(child.Attributes) || excluded.Any(x=>SpaceUnder(child.FullName,x))) { result.Skips++; continue; }
                        if (child is DirectoryInfo sub) {todo.Push(sub); continue;}
                        var f=(FileInfo)child;
                        result.Files.Add(new(f.FullName,f.Length,f.LastWriteTimeUtc));
                        result.Total+=f.Length;
                        if(result.Files.Count%2000==0) report?.Report($"{result.Files.Count:N0} files   ·   {SpaceSize(result.Total)}");
                    }
                    catch(Exception e) when(SpaceSkipError(e)){result.Skips++;}
                }
            }
            catch(Exception e) when(SpaceSkipError(e) && dir.FullName!=root){result.Skips++;}
        }
        result.Files.Sort((a,b)=>b.Bytes.CompareTo(a.Bytes));
        return result;
    }
    static bool SpaceCurrent(SpaceItem f)
    {
        var info=new FileInfo(f.Path);
        return info.Exists && !SpaceUnsafe(info.Attributes) && f.Bytes==info.Length && f.Modified==info.LastWriteTimeUtc;
    }
    static async Task<int> SpaceHashes(SpaceResult data,CancellationToken token,IProgress<string> report=null)
    {
        var groups=data.Files.Where(f=>f.Bytes>0).GroupBy(f=>f.Bytes).Where(g=>g.Count()>1);
        var pending=groups.SelectMany(g=>g).ToList();
        int processed=0, skipped=0;
        var hashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var matches=new List<SpaceItem>();
        foreach(var f in pending)
        {
            token.ThrowIfCancellationRequested();
            if(++processed%100==0 || processed<=5) report?.Report($"Checking content   ·   {processed:N0} of {pending.Count:N0}");
            try
            {
                SpaceValidate(f.Path);
                using var stream = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
                if(!SpaceCurrent(f)){skipped++;continue;}
                hashes[f.Path]=Convert.ToHexString(await SHA256.HashDataAsync(stream,token).ConfigureAwait(false));
            }
            catch(Exception e) when(SpaceSkipError(e)){skipped++;}
        }
        foreach(var g in pending.Where(f=>hashes.ContainsKey(f.Path)).GroupBy(f=>hashes[f.Path]))
            if(g.Count()>1)matches.AddRange(g);
        data.Digests=hashes;
        data.Duplicates=matches;
        return skipped;
    }
    static List<SpaceItem> SpaceChildren(SpaceResult data,string location)
    {
        var folders=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        var items=new List<SpaceItem>();
        var prefix=SpacePrefix(location);
        foreach(var f in data.Files)
        {
            if(!f.Path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
            var index=f.Path.IndexOf('\\',prefix.Length);
            if(index<0)items.Add(f);
            else {var dir=f.Path[..index];folders[dir]=folders.GetValueOrDefault(dir)+f.Bytes;}
        }
        items.AddRange(folders.Select(k=>new SpaceItem(k.Key,k.Value,default,true)));
        return items.OrderByDescending(i=>i.Bytes).ToList();
    }
    // Split near half of the bytes, along the longer axis.
    static void SpaceLayout(IReadOnlyList<SpaceItem> files,Rect area,Action<SpaceItem,Rect> draw)
    {
        void Split(int lo,int hi,long size,Rect b)
        {
            if(size==0 || hi<=lo)return;
            if(hi-lo==1){draw(files[lo],b);return;}
            long first=files[lo].Bytes;
            int mid=lo+1;
            while(mid<hi-1 && first+files[mid].Bytes/2<size/2) first+=files[mid++].Bytes;
            bool horizontal=b.Width>=b.Height;
            double ratio=first/(double)size;
            double x=horizontal?b.Width*ratio:0, y=horizontal?0:b.Height*ratio;
            Split(lo,mid,first,new Rect(b.X,b.Y,horizontal?x:b.Width,horizontal?b.Height:y));
            Split(mid,hi,size-first,new Rect(b.X+x,b.Y+y,b.Width-x,b.Height-y));
        }
        Split(0,files.Count,files.Sum(f=>f.Bytes),area);
    }
    string spacePath;
    SpaceConfig spaceConfig;
    void SpaceSave()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(spacePath));
        File.WriteAllText(spacePath+".tmp",JsonSerializer.Serialize(spaceConfig));
        File.Move(spacePath+".tmp",spacePath,true);
    }
    static bool SpaceOld(SpaceItem item)=>item.Modified<DateTime.UtcNow.AddDays(-90);
    static async Task<Dictionary<string,string>> SpaceHealth()
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var script="Get-Volume | Where-Object DriveLetter | ForEach-Object { [string]$_.DriveLetter + '|' + [string]$_.HealthStatus }";
            var exe=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var raw=await Run(exe,new[]{"-NoProfile","-NonInteractive","-Command",script},8);
            foreach(var line in raw.Split('\n',StringSplitOptions.TrimEntries))
            {
                var fields=line.Split('|');
                if(fields.Length==2)result[fields[0]+":\\"]=fields[1];
            }
        }
        catch { /* Network or unsupported volumes may have no health provider. */ }
        return result;
    }
}
