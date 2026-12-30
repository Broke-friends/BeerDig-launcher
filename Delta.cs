using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Diagnostics;

namespace BigDig {
// The index is bound to the signed profile. Its embedded release is checked again
// against the team key before any file names or hashes are used.
sealed class Piece {
    public string Hash,File;
    public long Offset;
    public int Length;
}
sealed class Layout {
    public byte[] Manifest;
    public XElement Release;
    public Piece[] Pieces;
    public string Hash;
}
sealed class Patch {
    public Layout Target;
    public Piece[] Local;
    public byte[] Mask;
    public long Bytes;
    public string Id;
}
sealed class DeltaState {
    public long Revision,Base;
    public CancellationTokenSource Stop=new CancellationTokenSource();
    public Task<Layout> Index;
    public Layout Map;
    public Task<Patch> Scan;
    public Patch Plan;
    public string Failure="";
    public DateTime Since=DateTime.UtcNow,Reannounce,RetryScan;
    public long MapStamp;
}
sealed class Packet {
    public Branch Branch;
    public Task Work;
    public CancellationTokenSource Stop=new CancellationTokenSource();
    public List<string> Peers=new List<string>();
    public string Directory;
}
sealed partial class Station {
    internal long DeltaMinimum=64L*1024*1024;
    const int MaxPiece=1024*1024,MaxPieces=2000000;
    // Serialize the big local scans/packet writes on the admin machine.
    // Poll, connection maintenance and the form stay responsive.
    readonly SemaphoreSlim diskWorker=new SemaphoreSlim(1);
    T OnDisk<T>(Func<T> work,CancellationToken stop){
        diskWorker.Wait(stop);
        try{return work();}finally{diskWorker.Release();}
    }
    // A rolling Gear fingerprint forgets an insertion after at most 32 bytes.
    // Keep tiny pieces out of the index and bound reads on uniform data.
    static readonly uint[] Gear=GearTable();
    static uint[] GearTable(){
        var values=new uint[256];uint x=0x9E3779B9;
        for(int i=0;i<256;i++){x^=x<<13;x^=x>>17;x^=x<<5;values[i]=x;}
        return values;
    }
    static void CheckSource(string root,string path){
        for(string p=path;!string.Equals(p,root,StringComparison.OrdinalIgnoreCase);p=Path.GetDirectoryName(p))
            if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException(L("Недопустимая ссылка","Links are not allowed"));
    }
    static FileStream OpenParts(string root,string name){
        var path=Safe(root,name);CheckSource(root,path);
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536,FileOptions.SequentialScan);
    }
    static void ReadExactly(Stream stream,byte[] buf,int length){
        int n=0;
        while(n<length){int got=stream.Read(buf,n,length-n);if(got==0)throw new EndOfStreamException();n+=got;}
    }
    static IEnumerable<Piece> Split(string root,XElement doc,CancellationToken stop,bool optional){
        var buf=new byte[MaxPiece*2];
        using(var sha=new SHA256CryptoServiceProvider())
        foreach(var f in doc.Elements("file")){
            stop.ThrowIfCancellationRequested();
            string name=(string)f.Attribute("name");
            if(optional&&!File.Exists(Safe(root,name)))continue;
            using(var src=OpenParts(root,name)){
                if(!optional&&src.Length!=(long)f.Attribute("bytes"))throw new InvalidDataException(name);
                long offset=0;int n=0,start=0;
                while(offset<src.Length){
                    stop.ThrowIfCancellationRequested();
                    if(n-start<MaxPiece&&src.Position<src.Length){
                        if(n>start)Buffer.BlockCopy(buf,start,buf,0,n-start);
                        n-=start;start=0;
                        int take=(int)Math.Min(buf.Length-n,src.Length-src.Position);
                        int end=n+take;
                        while(n<end){int r=src.Read(buf,n,end-n);if(r==0)throw new EndOfStreamException();n+=r;}
                    }
                    int limit=Math.Min(n,start+MaxPiece),i=Math.Min(start+16384,limit);
                    uint g=0;
                    while(i<limit){
                        g=unchecked((g<<1)+Gear[buf[i++]]);
                        if((g&65535)==0x36ab)break;
                    }
                    int len=i-start;
                    yield return new Piece{File=name,Offset=offset,Length=len,Hash=Convert.ToBase64String(sha.ComputeHash(buf,start,len))};
                    offset+=len;start=i;
                }
            }
        }
    }
    string Maps(Branch b)=>PathIn(Path.Combine("Delta","Maps",b.Folder));
    string Packets=>PathIn(Path.Combine("Delta","Packets"));
    static string MapId(Branch b)=>"bd-map1-"+b.Folder;
    static string MapTag(Branch b)=>(string)b.Offer?.Attribute("map")??"";
    static string PacketId(Layout map,byte[] mask)=>"bd-d1-"+Hash(Encoding.ASCII.GetBytes(map.Hash+Hash(mask))).ToLowerInvariant();
    string PacketPath(string id)=>Path.Combine(Packets,id);
    static bool Need(byte[] mask,int i)=>(mask[i/8]&(1<<(i%8)))!=0;
    static byte[] MapBytes(Layout map){
        using(var mem=new MemoryStream())using(var w=new BinaryWriter(mem)){
            w.Write(map.Manifest.Length);w.Write(map.Manifest);
            foreach(var p in map.Pieces){w.Write(p.Length);w.Write(Convert.FromBase64String(p.Hash));}
            return mem.ToArray();
        }
    }
    Layout ReadLayout(Branch b,string path,string expected,long rev,CancellationToken stop){
        var info=new FileInfo(path);
        if(!info.Exists||info.Length>96*1024*1024)return null;
        var data=File.ReadAllBytes(path);
        if(Hash(data)!=expected)return null;
        using(var r=new BinaryReader(new MemoryStream(data))){
            int n=r.ReadInt32();
            if(n<=0||n>16777216)throw new InvalidDataException();
            byte[] manifest=r.ReadBytes(n);
            var doc=Open(XElement.Load(new MemoryStream(manifest)));
            if(doc.Name!="release"||Revision(doc)!=rev||((string)doc.Attribute("branch")??"")!=b.Key)throw new InvalidDataException();
            var parts=new List<Piece>();
            foreach(var f in doc.Elements("file")){
                stop.ThrowIfCancellationRequested();
                string name=(string)f.Attribute("name");Safe(b.Cache,name);
                long length=(long)f.Attribute("bytes");
                for(long i=0;i<length;){
                    int len=r.ReadInt32();byte[] hash=r.ReadBytes(32);
                    if(len<=0||len>MaxPiece||len>length-i||hash.Length!=32||parts.Count>=MaxPieces)throw new InvalidDataException();
                    parts.Add(new Piece{File=name,Offset=i,Length=len,Hash=Convert.ToBase64String(hash)});i+=len;
                }
            }
            if(r.BaseStream.Position!=data.Length)throw new InvalidDataException();
            return new Layout{Manifest=manifest,Release=doc,Pieces=parts.ToArray(),Hash=expected};
        }
    }
    Layout MakeLayout(Branch b,long rev,CancellationToken stop){
        var dir=Maps(b);Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"index.bin"),stamp=dir+".stamp";
        if(File.Exists(stamp)){
            string[] old=File.ReadAllText(stamp).Split(' ');
            if(old.Length==2&&old[0]==rev.ToString()){
                var cached=ReadLayout(b,file,old[1],rev,stop);
                if(cached!=null)return cached;
            }
        }
        byte[] manifest=File.ReadAllBytes(Path.Combine(b.Cache,Manifest));
        var doc=Open(XElement.Load(new MemoryStream(manifest)));
        if(Revision(doc)!=rev)throw new IOException("Revision changed");
        var map=new Layout{Manifest=manifest,Release=doc,Pieces=Split(b.Cache,doc,stop,false).Take(MaxPieces+1).ToArray()};
        if(map.Pieces.Length>MaxPieces)throw new InvalidDataException();
        var data=MapBytes(map);
        map.Hash=Hash(data);
        string tmp=dir+"."+rev+".tmp";
        try{
            File.WriteAllBytes(tmp,data);
            stop.ThrowIfCancellationRequested();
            if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
            Write(stamp,rev+" "+map.Hash);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
        return map;
    }
    Patch Compare(Branch b,XElement installed,string expected,long rev,CancellationToken stop){
        var map=ReadLayout(b,Path.Combine(Maps(b),"index.bin"),expected,rev,stop);
        if(map==null)return null;
        var existing=new Dictionary<string,Piece>(StringComparer.Ordinal);
        foreach(var p in Split(b.Game,installed,stop,true))existing[p.Hash]=p;
        var result=new Patch{Target=map,Local=new Piece[map.Pieces.Length],Mask=new byte[(map.Pieces.Length+7)/8]};
        for(int i=0;i<map.Pieces.Length;i++){
            var p=map.Pieces[i];
            if(existing.TryGetValue(p.Hash,out var found)&&found.Length==p.Length)result.Local[i]=found;
            else{result.Mask[i/8]|=(byte)(1<<(i%8));result.Bytes+=p.Length;}
        }
        result.Id=PacketId(map,result.Mask);
        return result;
    }
    // A request is only a bitmap of positions in an authorized release.
    // No path, offset or length is accepted from a player.
    void MakePacket(Branch b,Layout map,byte[] mask,string dir,CancellationToken stop){
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"data.bin"),fail=Path.Combine(dir,"failed"),tmp=dir+".tmp";
        long total=0;
        for(int i=0;i<map.Pieces.Length;i++)if(Need(mask,i))total+=map.Pieces[i].Length;
        if(File.Exists(file)&&new FileInfo(file).Length==total)return;
        try{
            RequireSpace(total);
            if(File.Exists(file))File.Delete(file);
            if(File.Exists(fail))File.Delete(fail);
            var buffer=new byte[MaxPiece];
            using(var output=File.Create(tmp)){
                string current=null;FileStream source=null;
                try{
                    for(int i=0;i<map.Pieces.Length;i++){
                        if(!Need(mask,i))continue;
                        stop.ThrowIfCancellationRequested();
                        var p=map.Pieces[i];
                        if(p.File!=current){source?.Dispose();source=OpenParts(b.Cache,p.File);current=p.File;}
                        if(source.Position!=p.Offset)source.Position=p.Offset;
                        ReadExactly(source,buffer,p.Length);
                        output.Write(buffer,0,p.Length);
                    }
                }finally{source?.Dispose();}
            }
            stop.ThrowIfCancellationRequested();
            File.Move(tmp,file);
        }catch(IOException){File.WriteAllText(fail,"io");}
        catch(UnauthorizedAccessException){File.WriteAllText(fail,"access");}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    // Only the signed manifest decides what ends up in Transfer. The regular
    // installer still verifies every complete file before switching Game.
    void Assemble(Branch b,Patch patch,CancellationToken stop){
        string next=b.Cache+".next";
        Clean(next);Directory.CreateDirectory(Path.Combine(next,".stfolder"));
        var buf=new byte[MaxPiece];var map=patch.Target;
        try{
            using(var payload=patch.Bytes==0?Stream.Null:OpenParts(PacketPath(patch.Id),"data.bin")){
                FileStream source=null;string current=null;
                int index=0;
                long done=0,all=Size(map.Release),last=-1;
                try{
                    foreach(var f in map.Release.Elements("file")){
                        stop.ThrowIfCancellationRequested();
                        string name=(string)f.Attribute("name"),dest=Safe(next,name);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536)){
                            while(index<map.Pieces.Length&&map.Pieces[index].File==name){
                                stop.ThrowIfCancellationRequested();
                                var p=map.Pieces[index];var part=patch.Local[index++];
                                if(part==null)ReadExactly(payload,buf,p.Length);
                                else{
                                    if(current!=part.File){source?.Dispose();source=OpenParts(b.Game,part.File);current=part.File;}
                                    if(source.Position!=part.Offset)source.Position=part.Offset;
                                    ReadExactly(source,buf,p.Length);
                                }
                                output.Write(buf,0,p.Length);done+=p.Length;
                                long percent=done*100/all;
                                if(percent!=last){last=percent;Report(L("Сборка обновления   ","Reconstructing update   ")+percent+"%");}
                            }
                        }
                    }
                }finally{source?.Dispose();}
                if(payload.Position!=patch.Bytes||index!=map.Pieces.Length)throw new InvalidDataException();
            }
            File.WriteAllBytes(Path.Combine(next,Manifest),map.Manifest);
            stop.ThrowIfCancellationRequested();
            Replace(b.Cache);
        }finally{Clean(next);}
    }

    readonly Dictionary<string,Packet> packets=new Dictionary<string,Packet>();
    readonly HashSet<string> discarded=new HashSet<string>();
    bool packetsChecked;
    // On startup an administrator may still have the payload of a player who
    // finished or cancelled while the launcher was closed. Preserve resumable
    // requests, and retire only directories belonging to this protocol.
    void CheckPacketCache(){
        if(packetsChecked||!Host||Branches.Any(b=>CanIndex(b)&&b.Delta?.Index!=null))return;
        packetsChecked=true;
        if(!Directory.Exists(Packets))return;
        foreach(var dir in Directory.GetDirectories(Packets)){
            string name=Path.GetFileName(dir);
            if(IsPacketName(name)&&!packets.ContainsKey(name))discarded.Add(dir);
        }
    }
    static bool IsPacketName(string id)=>System.Text.RegularExpressions.Regex.IsMatch(id,@"\Abd-d1-[a-f0-9]{64}\z");
    bool CanIndex(Branch b)=>b.Offer!=null&&Size(b.Offer)>=DeltaMinimum;
    string AdvertiseMap(Branch b){
        if(!CanIndex(b))return "";
        var d=b.Delta;
        if(d==null||d.Revision!=Revision(b.Offer))return "wait";
        return d.Map?.Hash??(d.Failure==""?"wait":"");
    }
    static void StopDelta(Branch b){
        var d=b.Delta;b.Delta=null;
        if(d==null)return;
        d.Stop.Cancel();
        // The worker may finish after a branch was removed.
        Task task=(Task)d.Index??d.Scan;
        task?.ContinueWith(t=>t.Exception.Handle(e=>true),TaskContinuationOptions.OnlyOnFaulted);
    }
    void StopWorkers(){
        foreach(var b in Branches)StopDelta(b);
        foreach(var pair in packets.Values)pair.Stop.Cancel();
        packets.Clear();
    }
    void AddDeltaShares(List<Share> list){
        void Add(string id,string dir,string[] peers,bool paused=false){
            Directory.CreateDirectory(Path.Combine(dir,".stfolder"));
            list.Add(new Share{Id=id,Label=id,Path=dir,Send=Host,Paused=paused||held.Contains(dir),Rescan=300,Delay=1,Peers=peers});
        }
        foreach(var b in Branches){
            if(Host&&CanIndex(b))Add(MapId(b),Maps(b),Peers.Keys.Where(p=>Served(p,b)).ToArray());
            if(!Host&&WantsMap(b))Add(MapId(b),Maps(b),new[]{Publisher},b.Paused);
            if(!Host&&b.UsePatch&&b.Download&&b.Delta?.Plan is Patch patch&&patch.Bytes>0)
                Add(patch.Id,PacketPath(patch.Id),new[]{Publisher},b.Paused);
        }
        if(!Host)return;
        foreach(var pair in packets){
            var p=pair.Value;
            if(!Branches.Contains(p.Branch)||p.Work.Status!=TaskStatus.RanToCompletion)continue;
            var ids=p.Peers.Where(id=>Peers.ContainsKey(id)&&Served(id,p.Branch)).ToArray();
            if(ids.Length!=0)Add(pair.Key,p.Directory,ids);
        }
    }
    // Serve one copy of a packet to everyone missing the same pieces.
    void ServeDeltas(){
        bool changed=false,profiles=false;
        var wanted=new Dictionary<string,List<string>>();
        foreach(var b in Branches.Where(CanIndex)){
            long rev=Revision(b.Offer);
            if(b.Delta?.Revision!=rev){
                StopDelta(b);var state=b.Delta=new DeltaState{Revision=rev};
                state.Index=Task.Run(()=>OnDisk(()=>MakeLayout(b,rev,state.Stop.Token),state.Stop.Token));
            }
            var d=b.Delta;
            if(d.Index!=null&&d.Index.IsCompleted){
                try{d.Map=d.Index.GetAwaiter().GetResult();}
                catch(Exception e){d.Failure=e.Message;Report(L("Не удалось подготовить индекс обновления","Could not prepare an update index"));}
                d.Index=null;profiles=true;
            }
        }
        if(profiles){WriteProfiles();changed=true;}
        foreach(var user in Roster.Where(x=>!x.Owner&&Peers.ContainsKey(x.Id)&&x.Requests!=null)){
            foreach(var req in user.Requests){
                var b=Branches.FirstOrDefault(x=>x.Key==(string)req.Attribute("branch"));
                Layout map=b?.Delta?.Map;
                if(map==null||!Served(user.Id,b)||map.Hash!=(string)req.Attribute("map")||Revision(b.Offer)!=Revision(map.Release))continue;
                byte[] mask;
                try{mask=Convert.FromBase64String(req.Value);}catch(FormatException){continue;}
                if(mask.Length!=(map.Pieces.Length+7)/8||!mask.Any(value=>value!=0))continue;
                string id=PacketId(map,mask);
                if(!wanted.TryGetValue(id,out var clients))wanted[id]=clients=new List<string>();
                if(clients.Contains(user.Id))continue;
                clients.Add(user.Id);
                if(packets.ContainsKey(id))continue;
                var packet=packets[id]=new Packet{Branch=b,Directory=PacketPath(id)};
                packet.Work=Task.Run(()=>OnDisk(()=>{
                    MakePacket(b,map,mask,packet.Directory,packet.Stop.Token);return true;
                },packet.Stop.Token));
            }
        }
        foreach(var item in packets.ToArray()){
            var p=item.Value;
            if(!wanted.TryGetValue(item.Key,out var clients)){
                p.Stop.Cancel();
                if(!p.Work.IsCompleted)continue;
                if(p.Work.IsFaulted)Report(p.Work.Exception.GetBaseException().Message);
                changed=true;packets.Remove(item.Key);discarded.Add(p.Directory);
            }else if(p.Work.IsCompleted&&!p.Peers.SequenceEqual(clients)){
                if(p.Work.IsCanceled){packets.Remove(item.Key);changed=true;continue;}
                if(p.Work.IsFaulted){
                    Report(p.Work.Exception.GetBaseException().Message);
                    packets.Remove(item.Key);changed=true;continue;
                }
                p.Peers=clients;changed=true;
            }
        }
        if(changed)Sync();
        CheckPacketCache();SweepPackets();
    }
    void SweepPackets(){
        foreach(string dir in discarded.ToArray()){
            if(packets.Values.Any(p=>p.Directory==dir)||Branches.Any(b=>b.Delta?.Plan is Patch p&&PacketPath(p.Id)==dir)){
                discarded.Remove(dir);continue;
            }
            try{Clean(dir);discarded.Remove(dir);}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    bool WantsMap(Branch b)=>!Host&&!Over&&!b.Closed&&b.Installed!=null&&b.Outdated&&MapTag(b).Length==64;
    public bool Planning(Branch b)=>!Host&&b.Installed!=null&&b.Outdated&&MapTag(b)!=""&&!Over&&
        (b.Delta==null||b.Delta.Revision!=Revision(b.Offer)||b.Delta.Failure==""&&b.Delta.Plan==null);
    public string UpdateSize(Branch b){
        var d=b.Delta;
        if(Planning(b))return d?.Scan!=null?L("Сравниваем файлы игры…","Comparing game files…"):L("Получаем список изменений…","Getting update details…");
        if(d?.Plan is Patch patch&&d.Revision==Revision(b.Offer))
            return L("Скачать  ","Download  ")+Volume(patch.Bytes)+L("   ·   уже есть  ","   ·   reusable  ")+Volume(Size(b.Offer)-patch.Bytes);
        return (d!=null&&d.Failure!=""?L("Обычная загрузка  ·  ","Standard download  ·  "):L("Размер сборки  ·  ","Build size  ·  "))+Volume(Size(b.Offer));
    }
    static string Volume(long n)=>n>=1073741824?(n/1073741824d).ToString("0.00")+L(" ГиБ"," GiB"):
        n>=1048576?(n/1048576d).ToString("0.0")+L(" МиБ"," MiB"):(n/1024d).ToString("0.0")+L(" КиБ"," KiB");
    IEnumerable<XElement> Requests(){
        foreach(var b in Branches){
            if(!b.Download||!b.UsePatch||!(b.Delta?.Plan is Patch p)||p.Bytes==0)continue;
            yield return new XElement("delta",new XAttribute("branch",b.Key),new XAttribute("map",p.Target.Hash),Convert.ToBase64String(p.Mask));
        }
    }
    // Persist the packet name separately from "downloading" so uninstall
    // also frees a cancelled update after the launcher was restarted.
    void ForgetPacket(Branch b,string keep=null){
        if(!File.Exists(b.PacketFile))return;
        string id=File.ReadAllText(b.PacketFile);
        if(id==keep)return;
        if(IsPacketName(id))discarded.Add(PacketPath(id));
        File.Delete(b.PacketFile);
    }
    void RememberPacket(Branch b,Patch patch){
        ForgetPacket(b,patch.Id);
        if(patch.Bytes>0&&!File.Exists(b.PacketFile))Write(b.PacketFile,patch.Id);
    }
    void ForgetPlan(Branch b){
        ForgetPacket(b);
        if(b.Delta?.Plan is Patch p)discarded.Add(PacketPath(p.Id));
        StopDelta(b);
    }
    void PlanDeltas(){
        bool changed=false;
        foreach(var b in Branches){
            long rev=Revision(b.Offer);
            if(b.Delta!=null&&(b.Delta.Revision!=rev||b.Delta.Base!=Revision(b.Installed)||b.Closed||Over)){
                ForgetPlan(b);changed=true;
            }
            if(b.UsePatch&&(!b.Outdated||MapTag(b)==""||Over||b.Closed)){
                SetDownload(b,false);changed=true;continue;
            }
            if(b.Paused||b.Closed||Over||!b.Outdated||b.Installed==null||MapTag(b)==""||b!=Current&&!b.UsePatch)continue;
            var d=b.Delta??(b.Delta=new DeltaState{Revision=rev,Base=Revision(b.Installed)});
            if(d.Failure!=""||d.Plan!=null)continue;
            if(d.Scan!=null&&d.Scan.IsCompleted){
                try{d.Plan=d.Scan.GetAwaiter().GetResult();}
                catch(Exception e){d.Failure=e.Message;}
                d.Scan=null;
                if(d.Plan!=null&&b.UsePatch){RememberPacket(b,d.Plan);d.Reannounce=DateTime.UtcNow.AddSeconds(12);changed=true;}
            }
            if(d.Plan!=null||d.Scan!=null)continue;
            if(!Linked)d.Since=DateTime.UtcNow;
            if(DateTime.UtcNow-d.Since>TimeSpan.FromMinutes(10))d.Failure="timeout";
            if(d.Failure!=""){
                if(b.UsePatch)SetDownload(b,false);
                continue;
            }
            string expected=MapTag(b);
            if(!WantsMap(b))continue;
            var indexFile=new FileInfo(Path.Combine(Maps(b),"index.bin"));
            if(!indexFile.Exists||indexFile.LastWriteTimeUtc.Ticks==d.MapStamp&&DateTime.UtcNow<d.RetryScan)continue;
            d.MapStamp=indexFile.LastWriteTimeUtc.Ticks;d.RetryScan=DateTime.UtcNow.AddSeconds(20);
            var installed=b.Installed;
            d.Scan=Task.Run(()=>OnDisk(()=>Compare(b,installed,expected,rev,d.Stop.Token),d.Stop.Token));
        }
        if(changed){Inspect();Sync();}
        SweepPackets();
    }
    bool PatchReady(Branch b){
        var plan=b.Delta?.Plan;
        if(plan==null){b.Hint=UpdateSize(b);return false;}
        if(plan.Bytes==0)return true;
        string folder=PacketPath(plan.Id);
        if(File.Exists(Path.Combine(folder,"failed"))){
            SetDownload(b,false);ForgetPlan(b);
            b.Delta=new DeltaState{Revision=Revision(b.Offer),Base=Revision(b.Installed),Failure="host"};
            throw new IOException(L("Администратору не хватило места для обновления. Доступна обычная загрузка.","The host could not prepare the update. Standard download is available."));
        }
        // A completed, immutable packet can be used after a cancelled install
        // or a restart without waiting for the host to build it again.
        var file=new FileInfo(Path.Combine(folder,"data.bin"));
        if(file.Exists&&file.Length==plan.Bytes)return true;
        var status=Get("db/status?folder="+plan.Id);
        long total=Number(status,"globalBytes"),left=Number(status,"needBytes");
        if(total==0){
            b.Hint=L("Администратор готовит обновление…","The host is preparing the update…");
            // If the player cancelled and immediately rejoined a live packet,
            // the other end may still have the previous folder announcement.
            var d=b.Delta;
            if(Linked&&DateTime.UtcNow>=d.Reannounce){
                d.Reannounce=DateTime.UtcNow.AddSeconds(25);
                held.Add(folder);
                try{Sync();}finally{held.Remove(folder);Sync();}
            }
            return false;
        }
        if(Number(status,"errors")!=0){b.Hint=L("Ошибка загрузки. Проверь место на диске","Download error. Check free disk space");return false;}
        b.Hint=ProgressText(b,plan.Bytes,Math.Max(0,plan.Bytes-(total-left)));
        return false;
    }
    internal static string ProgressText(Branch b,long total,long left){
        // A disconnected puller stops reporting partial blocks until Syncthing
        // rechecks the temporary file. Keep that position for this build only.
        if(b.ProgressRevision!=Revision(b.Offer)||b.Total!=total)b.ResetProgress();
        b.Total=total;
        long now=Stopwatch.GetTimestamp(),done=Math.Max(0,total-Math.Max(0,left));
        if(done<b.Last){done=b.Last;b.Tick=0;}
        b.Progress=100d*done/total;
        left=total-done;
        if(b.Tick!=0&&now>b.Tick){
            double rate=(done-b.Last)*(double)Stopwatch.Frequency/(now-b.Tick);
            b.Rate=b.Rate==0?rate:rate*.4+b.Rate*.6;
        }else b.Rate=0;
        b.Tick=now;b.Last=done;
        string line=(100d*done/total).ToString("0.#")+"%   ·   "+Volume(done)+L(" из "," of ")+Volume(total);
        if(b.Rate>1024&&left>0){
            var eta=TimeSpan.FromSeconds(Math.Min(359999,Math.Ceiling(left/b.Rate)));
            line+="   ·   "+Volume((long)b.Rate)+L("/с   ·   осталось ","/s   ·   ")+((int)eta.TotalHours>0?((int)eta.TotalHours)+":":"")+eta.ToString(@"mm\:ss")+L(""," left");
        }
        return line;
    }
}
}
