using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace BigDig {
// A line of builds: the main one or a feature branch. Each has its own shared folder and its own installed game,
// so a player keeps several of them and switches without downloading again.
sealed class Branch {
    public readonly string Key,Name,Home,Cache,Game,Folder;
    public XElement Offer,Installed;
    public bool Download,Paused,Closed,Leaving;
    public bool Active=>Download&&!Paused;
    public double Progress,Rate;
    public long Tick,Last,Total,ProgressRevision;
    public void ResetProgress(){
        Tick=Last=Total=0;ProgressRevision=Station.Revision(Offer);Rate=Progress=0;Hint="";
    }
    public DeltaState Delta;
    public bool UsePatch;
    public string Hint="",Pass="";
    public bool Main=>Key=="";
    public string PacketFile=>Path.Combine(Home,"delta-packet.txt");
    public string Mark=>Path.Combine(Home,"downloading");
    public bool Cached=>File.Exists(Path.Combine(Cache,Station.Manifest));
    public bool Playable=>Installed!=null&&File.Exists(Path.Combine(Game,"BigDig.exe"));
    public bool Outdated=>Station.Revision(Offer)>Station.Revision(Installed);
    public bool Stored=>Cached||Installed!=null||Download;
    public Branch(string root,string key,string name){
        // The main branch keeps the folders of the earlier versions of the launcher.
        Key=key;Name=name;Home=key==""?root:Path.Combine(root,"Branches",key);Folder=key==""?"bigdig-test":"bd-branch-"+key;
        Cache=Path.Combine(Home,"Transfer");Game=Path.Combine(Home,"Game");
    }
}
sealed partial class Station {
    public const string MainName="master";
    public readonly Branch Master;
    public volatile Branch[] Branches;
    public Branch Current {get;private set;}
    public Branch Ready; // the branch that Poll reported as "apply"
    public bool Branching {get;private set;} // an administrator with an older launcher knows only the main branch
    string wanted; // chosen before, but not known until the list of the administrator is read
    public string Cache=>Current.Cache;
    public string Game=>Current.Game;
    public XElement Offer=>Current.Offer;
    public bool Download=>Current.Download;
    public static long Size(XElement doc)=>doc==null?0:(long?)doc.Attribute("size")??doc.Elements("file").Sum(f=>(long)f.Attribute("bytes"));
    static bool ValidKey(string key)=>key!=null&&Regex.IsMatch(key,"^[0-9a-f]{8}$");
    public static string BranchName(string text){
        text=(text??"").Trim();
        if(text==""||text.Equals("master",StringComparison.OrdinalIgnoreCase)||text.Equals("main",StringComparison.OrdinalIgnoreCase))return MainName;
        if(!Regex.IsMatch(text,@"^[\p{L}\p{N}][\p{L}\p{N} ._/#-]{0,39}$"))throw new IOException(L("Название ветки: до 40 знаков, буквы, цифры, пробел и . _ / # -","Branch name: up to 40 characters, letters, digits, space and . _ / # -"));
        return text;
    }
    // A tester may have access to a feature branch only. Then the main one stays out of sight.
    public Branch[] Visible=>Branches.Where(b=>Host||!b.Main||b.Offer!=null||b.Stored||Branches.Length==1).ToArray();
    public Branch Find(string name)=>Branches.FirstOrDefault(b=>b.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
    static Branch[] Sorted(IEnumerable<Branch> list)=>list.OrderBy(b=>!b.Main).ThenBy(b=>b.Closed).ThenBy(b=>b.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    // A build is signed for one branch and is not accepted in another one.
    XElement Build(Branch b,string dir){
        var doc=Read(dir);
        if(doc!=null&&(doc.Name!="release"||((string)doc.Attribute("branch")??"")!=b.Key))throw new IOException(L("Неверный тип пакета","Wrong package type"));
        return doc;
    }
    void Load(Branch b){
        Recover(b.Cache);Recover(b.Game);
        try{b.Installed=Build(b,b.Game);}catch(Exception e) when(!b.Main&&(e is IOException||e is XmlException||e is FormatException)){b.Installed=null;}
        b.Download=!Host&&File.Exists(b.Mark);
        if(!b.Download)return;
        // Older launchers wrote just "1" or "delta1". A pause also saves the last
        // displayed position. Only the engine decides which blocks are reusable.
        var fields=File.ReadAllText(b.Mark).Split('|');
        b.UsePatch=fields[0]=="delta1";
        b.Paused=fields.Length>1&&fields[1]=="paused";
        if(b.Paused&&fields.Length==5&&long.TryParse(fields[2],out long rev)&&
            long.TryParse(fields[3],out long last)&&long.TryParse(fields[4],out long total)&&last>=0&&last<=total&&total>0){
            b.ProgressRevision=rev;b.Last=last;b.Total=total;b.Progress=100d*last/total;
        }
    }
    // The owner's list is in the settings. A player finds the branches that were downloaded before on the disk.
    void LoadBranches(IEnumerable<XElement> saved){
        var list=new List<Branch>{Master};
        if(Host)list.AddRange(saved.Where(e=>ValidKey((string)e.Attribute("key"))).Select(e=>new Branch(Root,(string)e.Attribute("key"),(string)e.Attribute("name"))));
        else if(Directory.Exists(PathIn("Branches")))foreach(string dir in Directory.GetDirectories(PathIn("Branches"))){
            string key=Path.GetFileName(dir),title=Path.Combine(dir,"name.txt");
            if(ValidKey(key)&&File.Exists(title))list.Add(new Branch(Root,key,File.ReadAllText(title)){Closed=true});
        }
        foreach(var b in list)Load(b);
        Branches=Sorted(list);
        wanted=File.Exists(PathIn("branch.txt"))?File.ReadAllText(PathIn("branch.txt")):"";
        Current=Branches.FirstOrDefault(b=>b.Key==wanted)??Master;
    }
    // Takes the branches from the signed profile. True means that the shared folders have to be updated.
    bool TakeOffers(XElement profile){
        string Shared()=>string.Join(" ",Branches.Where(IsShared).Select(b=>b.Folder).Concat(Branches.Where(WantsMap).Select(MapId)));
        string before=Shared();
        var known=Branches.Where(b=>!b.Main).ToDictionary(b=>b.Key);var list=new List<Branch>{Master};
        Master.Offer=profile.Element("offer");Master.Closed=Master.Offer==null&&Master.Installed!=null&&profile.Element("branch")!=null;
        if(Master.Closed&&Master.Download){Master.Download=Master.Paused=Master.UsePatch=false;Master.ResetProgress();File.Delete(Master.Mark);}
        Branching=(string)profile.Attribute("branches")=="1";
        foreach(var e in profile.Elements("branch")){
            string key=(string)e.Attribute("key");
            if(!ValidKey(key))continue;
            if(!known.TryGetValue(key,out var b))b=new Branch(Root,key,(string)e.Attribute("name"));
            known.Remove(key);b.Offer=e;b.Closed=false;list.Add(b);
        }
        // The administrator closed these branches. A downloaded game stays until the player removes it.
        foreach(var b in known.Values){
            b.Offer=null;b.Closed=true;
            if(b.Download){b.Download=b.Paused=b.UsePatch=false;b.ResetProgress();File.Delete(b.Mark);}
            ForgetPlan(b);
            if(b.Installed!=null)list.Add(b);
        }
        foreach(var b in list)
            if(b.Download&&b.Offer!=null&&b.ProgressRevision!=Revision(b.Offer))b.ResetProgress();
        Branches=Sorted(list);
        if(wanted!=null){Current=Branches.FirstOrDefault(b=>b.Key==wanted)??Current;wanted=null;}
        if(!Branches.Contains(Current))Select(Master);
        if(!Visible.Contains(Current)&&Visible.FirstOrDefault(b=>b.Offer!=null) is Branch only)Select(only);
        return before!=Shared();
    }
    // Deletes what is left of the closed branches. An installed game stays.
    void Sweep(){
        if(Host||!Branching||!Directory.Exists(PathIn("Branches")))return;
        foreach(string dir in Directory.GetDirectories(PathIn("Branches")).Where(d=>ValidKey(Path.GetFileName(d))))
            try{
                var b=Branches.FirstOrDefault(x=>x.Key==Path.GetFileName(dir));
                if(b==null)CleanSoon(dir);
                else if(b.Closed){CleanSoon(b.Cache+".next");CleanSoon(b.Cache);}
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){} // again after the next start
    }
    bool IsShared(Branch b)=>Host||!b.Closed&&!b.Leaving&&(b.Download||b.Cached);
    public void Select(Branch b){
        Current=b;wanted=null;Write(PathIn("branch.txt"),b.Key);
        Inspect();if(Host)Survey(null);
    }
    public long FreeSpace{get{try{return new DriveInfo(Path.GetPathRoot(Root)).AvailableFreeSpace;}catch(ArgumentException){return -1;}}} // a network folder
    void RequireSpace(long bytes){
        long free=FreeSpace;
        if(free>=0&&free<bytes+1073741824)throw new IOException(string.Format(L("Нужно {0:0.0} ГиБ свободного места, есть {1:0.0}. Удали ненужную ветку.","{0:0.0} GiB of free space needed, {1:0.0} available. Remove a branch you don't need."),bytes/1073741824d+1,free/1073741824d));
    }
    public void SetDownload(bool enable)=>SetDownload(Current,enable);
    public void SetDownload(Branch b,bool enable,bool repair=false){
        if(Host)throw new InvalidOperationException();
        if(enable){
            if(Over)throw new IOException(L("Срок доступа закончился","Your access has ended"));
            var patch=!repair&&b.Outdated&&b.Delta?.Revision==Revision(b.Offer)?b.Delta.Plan:null;
            if(patch!=null)RequireSpace(Size(b.Offer)+(File.Exists(Path.Combine(PacketPath(patch.Id),"data.bin"))?0:patch.Bytes));
            else if(!b.Cached&&!b.Download)RequireSpace(Size(b.Offer));
            Directory.CreateDirectory(b.Home);
            if(!b.Main)Write(Path.Combine(b.Home,"name.txt"),b.Name);
            if(patch!=null)RememberPacket(b,patch);
            Write(b.Mark,patch==null?"1":"delta1");
            b.UsePatch=patch!=null;
            if(b.UsePatch)b.Delta.Reannounce=DateTime.UtcNow.AddSeconds(12);
        }else{File.Delete(b.Mark);b.UsePatch=false;}
        if(Ready==b)Ready=null;
        b.Download=enable;b.Paused=false;b.ResetProgress();b.Hint=L("Получаем список файлов…","Getting the list of files…");
        Inspect();Sync();
    }
    // Pause just this folder. Leave the download, partial files and packet request intact.
    public void SetPaused(Branch b,bool pause){
        if(Host||!Branches.Contains(b)||!b.Download||b.Paused==pause)return;
        if(!pause&&Over)throw new IOException(L("Срок доступа закончился","Your access has ended"));
        string previous=File.ReadAllText(b.Mark),mode=b.UsePatch?"delta1":"1";
        Write(b.Mark,pause?mode+"|paused|"+b.ProgressRevision+"|"+b.Last+"|"+b.Total:mode);
        if(Ready==b)Ready=null;
        b.Paused=pause;b.Tick=0;b.Rate=0;
        if(!pause){
            b.Hint=L("Возобновляем загрузку…","Resuming download…");
            if(b.Delta!=null){b.Delta.Since=DateTime.UtcNow;b.Delta.Reannounce=DateTime.UtcNow.AddSeconds(12);}
        }
        try{Sync();Inspect();}
        catch{
            b.Paused=!pause;Write(b.Mark,previous);Sync();Inspect();throw;
        }
    }
    // Unshare only the selected download. On update, keep the paused cache so
    // Syncthing can reuse existing blocks when the player next chooses Update.
    public void CancelDownload(Branch b){
        if(Host||!Branches.Contains(b)||!b.Download)return;
        SetDownload(b,false);
        if(Running&&Linked&&!Branches.Any(x=>x.Download)&&Pending==null)Redial(Publisher);
        DiscardInstall(b);
    }
    void DiscardInstall(Branch b){
        CleanSoon(b.Game+".next");
        if(!Host&&b.Installed==null)ClearCache(b);
    }
    void ClearCache(Branch b){
        b.Leaving=true;
        try{
            Sync();
            CleanSoon(b.Cache+".next");CleanSoon(b.Cache+".old");CleanSoon(b.Cache);
        }finally{b.Leaving=false;}
    }
    void CleanSoon(string dir){
        // The engine may still be closing the last file.
        for(int attempt=0;;attempt++)
            try{Clean(dir);return;}
            catch(Exception e) when(attempt<40&&(e is IOException||e is UnauthorizedAccessException)){Thread.Sleep(250);}
    }
    void RequireClosedGame(Branch b){
        if(System.Diagnostics.Process.GetProcessesByName("BigDig").Any(p=>IsInstalledGame(p,b)))throw new IOException(L("Сначала закрой BigDig","Close BigDig first")+(b.Main?"":L(", запущенный из ветки ",", it is running from branch ")+b.Name));
    }
    // The administrator's Transfer folder is also the source for every player.
    // Local uninstall must never remove it or close the shared branch.
    public void Remove(Branch b){
        if(!Branches.Contains(b))throw new InvalidOperationException(L("Ветка больше недоступна","The branch is no longer available"));
        RequireClosedGame(b);
        if(!Host){
            ForgetPlan(b);
            if(b.Download)SetDownload(b,false);
            ClearCache(b);
        }
        CleanSoon(b.Game+".next");CleanSoon(b.Game+".old");CleanSoon(b.Game);
        b.Installed=null;b.Pass="";b.Progress=0;b.Hint="";
        if(Ready==b)Ready=null;
        if(Host){Survey(null);return;}
        if(!b.Main)CleanSoon(b.Home);
        if(b.Closed){
            if(!b.Main)Branches=Branches.Where(x=>x!=b).ToArray();
            else b.Closed=false;
        }
        if(!Visible.Contains(Current))Select(Visible.FirstOrDefault(x=>x.Offer!=null)??Master);
        Inspect();Sync();SweepPackets();CleanSoon(Maps(b));
    }
    // The branch disappears for everybody. The players keep the game that they have already installed.
    public void CloseBranch(Branch b){
        if(!Host||b.Main)throw new InvalidOperationException();
        RequireClosedGame(b);StopDelta(b);
        Branches=Branches.Where(x=>x!=b).ToArray();
        foreach(var g in Groups)g.Branches=g.Branches.Where(key=>key!=b.Key).ToArray();
        if(Current==b)Select(Master);
        Save();Survey(null);WriteProfiles();Sync();
        CleanSoon(b.Home);
    }
    // The files are already checked in the ".next" folder. Now the signed list is added and everybody can receive them.
    void Release(Branch b,XElement doc){
        if(!b.Main)doc.Add(new XAttribute("branch",b.Key));
        Sign(doc).Save(Path.Combine(b.Cache+".next",Manifest));
        bool fresh=!Branches.Contains(b);
        if(fresh)Branches=Sorted(Branches.Concat(new[]{b}));
        try{Replace(b.Cache);}
        catch{if(fresh)Branches=Branches.Where(x=>x!=b).ToArray();throw;}
        Save();WriteProfiles();
    }
    Branch FindOrCreate(string text){
        string name=BranchName(text);
        return Find(name)??new Branch(Root,Guid.NewGuid().ToString("N").Substring(0,8),name);
    }
    // The installed game and the received files are the same data on the disk. The engine never changes a file in place:
    // it writes a new one and swaps them, so an update does not touch the installed game.
    static void Link(string source,string destination){
        if(!CreateHardLink(destination,source,IntPtr.Zero))File.Copy(source,destination);
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,EntryPoint="CreateHardLinkW")]static extern bool CreateHardLink(string link,string file,IntPtr security);
}
}
