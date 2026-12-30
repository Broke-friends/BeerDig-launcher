using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.IO.Compression;

namespace BigDig {
sealed class Player {
    public string Id="",Name="",Version="",Link="",App="",Key="",Loads="",Place="",Wish="",Proof=""; // Place is the group
    public long Revision,Stamp;
    public XElement[] Requests;
    public bool Owner,Editor,Online,Known,Loading,Ended;
    public double Percent=-1;
    public DateTime Seen;
}
// A build on its way from a publisher to the owner. Each side measures it itself and notices a failure even when the other one is silent.
enum Step { Preparing, Moving, Checking, Lost, Stuck, Disk, Refused }
sealed class Delivery {
    public string Peer="",Name="",Build="",Reason="";
    public bool Incoming,Managed;
    public string Channel="",Request="",Phase="";
    public long Total,Done;
    public Step Step;
    public bool Broken=>Step>=Step.Lost;
    public int Percent=>Total<=0?0:(int)Math.Max(0,Math.Min(100,100*Done/Total)); // 99.9 is not 100 yet
}
sealed partial class Station {
    // All membership decisions are made at the owner. Each publisher has an
    // isolated upload directory. A new grant starts a new channel.
    readonly Dictionary<string,string> grants=new Dictionary<string,string>();
    readonly Dictionary<string,string> receipts=new Dictionary<string,string>();
    readonly Dictionary<string,string[]> refusals=new Dictionary<string,string[]>(); // publisher -> upload, code for the publisher, text for the owner
    readonly HashSet<string> retried=new HashSet<string>();
    public volatile Delivery[] Deliveries=new Delivery[0];
    internal int Patience=60,Grace=12; // seconds without new data and without a connection before a transfer counts as failed
    string refusal="",trouble="";
    public string Name { get; private set; }
    public string Grant { get; private set; }="";
    public string Receipt { get; private set; }
    public bool CanPublish=>Host||!string.IsNullOrEmpty(Grant);
    public bool IsEditor(string id)=>grants.ContainsKey(id);
    public volatile Player[] Roster=new Player[0];
    public bool Linked;
    public string Destination=>PathIn("Uploads");
    string BadgeId(string id)=>"bd-user-"+id.Replace("-","").ToLowerInvariant();
    string StateId(string id)=>"bd-state-"+id.Replace("-","").ToLowerInvariant();
    string Badge(string id)=>Path.Combine(Root,"Profiles",id);
    string StateOf(string id)=>Path.Combine(Root,"States",id);
    string Upload(string grant)=>Path.Combine(Destination,grant);
    const string UploadManifest="submission.xml",StateFile="state.xml";
    public static string Version(XElement doc)=>(string)doc?.Attribute("version")??"";
    public static long Revision(XElement doc)=>(long?)doc?.Attribute("revision")??0L;
    public static string Notes(XElement doc)=>(string)doc?.Element("notes")??"";
    public static string Role(bool editor)=>editor?L("Паблишер","Publisher"):L("Тестер","Tester");
    static string RequireId(string input){
        string id=input.Trim().ToUpperInvariant();
        if(!Regex.IsMatch(id,@"^[A-Z2-7]{7}(-[A-Z2-7]{7}){7}$"))throw new IOException(L("Скопируй полный ID из профиля игрока.","Copy the full ID from the player's profile."));
        string raw=id.Replace("-","");
        for(int group=0;group<56;group+=14){
            if(raw[group+13]!=Digit(raw.Substring(group,13)))throw new IOException(L("В ID ошибка. Скопируй его заново.","The ID has a mistake. Copy it again."));
        }
        return id;
    }
    // Without a group only the name and the role change.
    public void Member(string raw,string nickname,bool editor,bool remove=false,string place=null,DateTime? until=null){
        RequireOwner();
        string id=RequireId(raw);
        if(id==Id)throw new IOException(L("Это твой ID.","This is your own ID."));
        if(remove)Expel(id);
        else{
            nickname=RequireName(nickname);
            var seat=SeatOf(id).Copy();
            bool same=Peers.TryGetValue(id,out var old)&&old==nickname;
            if(!same&&Taken(nickname,id))throw new IOException(L("Это имя уже занято","This name is already taken"));
            if(!same){seat.Auto=seat.Refused=false;seat.Was="";}
            if(place!=null){
                if(Groups.All(g=>g.Key!=place))throw new IOException(L("Такой группы уже нет","This group no longer exists"));
                seat.Group=place;seat.Until=place==""?null:until;
            }
            if(editor&&seat.Group!="")throw new IOException(L("Паблишером может быть только участник команды","Only a member of the team can be a publisher"));
            Peers=With(Peers,id,nickname);seats=With(seats,id,seat);
            if(!editor){grants.Remove(id);receipts.Remove(id);cancelled.Remove(id);ClearTransfer(id);}
            else if(!IsEditor(id))grants[id]=Guid.NewGuid().ToString("N");
        }
        Changed();
    }
    public void Connect(string invite){
        if(Host||Running)throw new InvalidOperationException();
        var parts=invite.Trim().ToUpperInvariant().Split('.');
        string id=RequireId(parts[0]);
        if(parts.Length!=2||!Regex.IsMatch(parts[1],"^[0-9A-F]{64}$")||id==Id)throw new IOException(L("Проверь файл подключения к BigDig.","Check the team.txt file."));
        if(!string.IsNullOrEmpty(Pin)&&(Pin!=parts[1]||Publisher!=id))throw new IOException(L("Эта папка привязана к другой команде.","This folder belongs to another team."));
        Publisher=id;Pin=parts[1];Peers=new Dictionary<string,string>{{id,"BigDig"}};Save();LoadBadge();
    }
    public void Save(){
        var x=new XElement("settings",new XAttribute("pin",Pin??""),new XAttribute("host",Publisher??""),new XAttribute("limit",Limit),new XAttribute("port",listen),new XAttribute("bypass",Bypass),
            Peers.Select(p=>new XElement("peer",new XAttribute("id",p.Key),
                new XAttribute("grant",grants.TryGetValue(p.Key,out var g)?g:""),
                new XAttribute("receipt",Value(receipts,p.Key)),new XAttribute("cancelled",Value(cancelled,p.Key)),SeatData(p.Key),p.Value)),
            Host?Branches.Where(b=>!b.Main).Select(b=>new XElement("branch",new XAttribute("key",b.Key),new XAttribute("name",b.Name))):null,AccessData());
        Write(PathIn("settings.xml"),x.ToString());
    }
    // Everybody uses the same program. Only the public device ID and the signing fingerprint are added to it.
    public void PackClient(string program,string destination){
        if(!Host)throw new InvalidOperationException();
        string tmp=destination+".tmp";
        using(var file=new FileStream(tmp,FileMode.Create,FileAccess.Write))
        using(var output=new ZipArchive(file,ZipArchiveMode.Create)){
            foreach(string name in new[]{"BigDigLauncher.exe","README.txt","Engine/syncthing.exe","Engine/AUTHORS.txt","Engine/LICENSE.txt","Engine/README.txt"}){
                using(var src=File.OpenRead(Path.Combine(program,name.Replace('/','\\'))))
                using(var dst=output.CreateEntry("BigDigLauncher/"+name).Open())src.CopyTo(dst);
            }
            using(var writer=new StreamWriter(output.CreateEntry("BigDigLauncher/team.txt").Open()))writer.Write(Invite);
        }
        if(File.Exists(destination))File.Replace(tmp,destination,null);else File.Move(tmp,destination);
    }
    void WriteProfiles(){
        if(!Host)return;
        foreach(var b in Branches)b.Offer=Build(b,b.Cache);
        // Publishers see the same list of builds as the owner, but without device IDs.
        var team=new XElement("team",Roster.Select(p=>new XElement("player",new XAttribute("name",p.Name),
            new XAttribute("owner",p.Owner),new XAttribute("editor",p.Editor),new XAttribute("online",p.Online),new XAttribute("known",p.Known),
            new XAttribute("loading",p.Loading),new XAttribute("place",p.Place),new XAttribute("ended",p.Ended),new XAttribute("branch",p.Key),new XAttribute("app",p.App),new XAttribute("version",p.Version),new XAttribute("revision",p.Revision),
            new XAttribute("seen",p.Online||p.Seen==default(DateTime)?0:p.Seen.Ticks))));
        foreach(var p in Peers){
            string id=p.Key;var seat=SeatOf(id);
            var badge=new XElement("profile",new XAttribute("id",id),new XAttribute("name",p.Value),
                new XAttribute("grant",IsEditor(id)?grants[id]:""),
                new XAttribute("receipt",Value(receipts,id)),new XAttribute("handoff",1),
                new XAttribute("cancelled",Value(cancelled,id)),new XAttribute("ready",Value(ready,id)),new XAttribute("branches",1),new XAttribute("stamp",seat.Stamp),new XAttribute("key",seat.Proof));
            if(seat.Refused)badge.Add(new XAttribute("taken",1));
            if(seat.Wrong)badge.Add(new XAttribute("wrong",1));
            if(refusals.TryGetValue(id,out var no))badge.Add(new XAttribute("refused",no[0]),new XAttribute("trouble",no[1]));
            else if(NoRoom(id))badge.Add(new XAttribute("trouble","disk"));
            // Older launchers read only the first element, the main branch.
            foreach(var b in Branches.Where(b=>b.Offer!=null&&Allowed(id,b))){
                var offer=new XElement(b.Main?"offer":"branch",new XAttribute("version",Version(b.Offer)),
                    new XAttribute("revision",Revision(b.Offer)),new XAttribute("size",Size(b.Offer)),new XElement("notes",Notes(b.Offer)));
                string map=AdvertiseMap(b);
                if(map!="")offer.Add(new XAttribute("map",map));
                if(!b.Main)offer.Add(new XAttribute("key",b.Key),new XAttribute("name",b.Name));
                badge.Add(offer);
            }
            if(IsEditor(id))badge.Add(team);
            var pass=Pass(id);string path=Path.Combine(Badge(id),Manifest),draft=badge+"|"+pass;
            // A hundred signatures take a noticeable time, so only the changed profiles are signed.
            if(File.Exists(path)&&drafts.TryGetValue(id,out var before)&&before==draft)continue;
            badge.Add(new XElement("pass",Sign(pass)));
            Directory.CreateDirectory(Badge(id));
            string xml=Sign(badge).ToString();
            if(!File.Exists(path)||File.ReadAllText(path)!=xml)Write(path,xml);
            drafts[id]=draft;
        }
        teamKey=TeamKey();writtenAt=DateTime.UtcNow;
    }
    readonly Dictionary<string,string> drafts=new Dictionary<string,string>();
    string teamKey;DateTime writtenAt;
    bool NoRoom(string id)=>Deliveries.Any(d=>d.Peer==id&&d.Step==Step.Disk);
    string TeamKey()=>string.Join("|",Roster.Select(p=>p.Name+p.Place+p.Ended+p.Editor+p.Online+p.Known+p.Loading+p.Key+p.App+p.Version+p.Revision+NoRoom(p.Id)));
    // In-memory state for the isolated --ui-test process only.
    internal void Preview(string role){
        Linked=true;
        XElement offer(int revision,string version,long size)=>new XElement("offer",new XAttribute("revision",revision),new XAttribute("version",version),new XAttribute("size",size));
        Branch town=new Branch(Root,"00000001","new-map"){Offer=offer(5,"2026.12.24-1530",13180000000)},rope=new Branch(Root,"00000002","rope-test"){Offer=offer(4,"2026.12.23-1200",12900000000),Installed=offer(3,"2026.12.20-1815",12900000000)};
        Master.Offer=offer(2,"2026.12.24-1304",13180000000);
        Branches=role=="owner"?new[]{Master,rope,town}:new[]{Master,rope,town,new Branch(Root,"00000003","old-idea"){Installed=offer(1,"2026.12.01-1000",9900000000),Closed=true}};
        Update="0.6.0";Branching=true;Clock=()=>new DateTime(2026,12,24,12,0,0,DateTimeKind.Utc);
        Group january=new Group{Key="0000000a",Name=L("Тест, январь","January test"),Until=new DateTime(2027,2,1,0,0,0,DateTimeKind.Local).ToUniversalTime(),Branches=new[]{""}},press=new Group{Key="0000000b",Name=L("Друзья","Friends"),Branches=new[]{"","00000001"}};
        if(role!="owner"){Name=L("Игрок","Player");Grant=role=="editor"?Guid.NewGuid().ToString("N"):"";}
        Roster=new[]{
            new Player{Name="Администратор",App=App,Owner=true,Editor=true,Online=true,Known=true,Version="2026.12.24-1304",Revision=2},
            new Player{Name=L("Игрок 1","Player 1"),App=App,Editor=true,Online=true,Known=true,Version="2026.12.24-1304",Revision=2,Link=L("домашняя сеть","home network")},
            new Player{Name=L("Игрок 2","Player 2"),App=App,Online=true,Known=true,Loading=true,Percent=43,Key="00000001",Link=L("напрямую","direct")},
            new Player{Name=L("Игрок 3","Player 3"),App="0.3.2",Known=true,Key="00000002",Version="2026.12.20-1815",Revision=3,Seen=new DateTime(2026,12,23,21,40,0,DateTimeKind.Local)},
            new Player{Name=L("Игрок 4","Player 4"),App=App,Online=true,Known=true,Link=L("через посредника","through a relay")},
            new Player{Name=L("Игрок 5","Player 5")},
        };
        if(role=="player"){Place=january.Name;Until=january.Until;}
        if(role!="player")Roster=Roster.Concat(new[]{
            new Player{Name=L("Игрок 6","Player 6"),App=App,Place=january.Name,Online=true,Known=true,Version="2026.12.24-1304",Revision=2,Link=L("напрямую","direct")},
            new Player{Name=L("Игрок 7","Player 7"),App=App,Place=january.Name,Known=true,Ended=true,Version="2026.12.20-1815",Revision=1,Seen=new DateTime(2026,12,22,18,5,0,DateTimeKind.Local)}}).ToArray();
        if(role!="player")Deliveries=new[]{new Delivery{Peer="",Name=L("Игрок 1","Player 1"),Build="master 2026.12.24-1924",Incoming=role=="owner",Total=13180000000,Done=3340000000,Step=Step.Moving}};
        if(role=="owner")for(int i=1;i<Roster.Length;i++){string id=string.Join("-",Enumerable.Repeat(new string((char)('A'+i),7),8));Roster[i].Id=id;Peers[id]=Roster[i].Name;if(Roster[i].Place!="")seats[id]=new Seat{Group=january.Key,Was=i==6?"":L("Гость","Guest"),Until=Roster[i].Ended?new DateTime(2026,12,23,9,0,0,DateTimeKind.Utc):(DateTime?)null};if(i==1){grants[id]="";Deliveries[0].Peer=id;}}
        if(role!="owner")return;
        Pin=new string('0',64);Groups=new[]{Groups[0],january,press};
        Tickets=Enumerable.Range(1,7).Select(i=>new Ticket{Number=i,Group=january.Key,Secret=i.ToString("X20"),Note=i==3||i==6?"":"player"+i+"@example.com",Peer=i<3?Roster[i+5].Id:"",Used=new DateTime(2026,12,20+i,10,0,0,DateTimeKind.Utc),Old=i==7?Roster[6].Id:""}).ToArray();
    }
    // True means that the shared folders have to be updated.
    public bool LoadBadge(){
        if(Host){Name=Nick==""?Boss:Nick;Branching=true;foreach(var b in Branches)b.Offer=Build(b,b.Cache);return false;}
        var p=Read(Badge(Id));
        if(p==null)return false;
        if(p.Name!="profile"||(string)p.Attribute("id")!=Id)throw new IOException(L("Получен чужой профиль","Received a profile of another player"));
        string oldGrant=Grant;
        Name=(string)p.Attribute("name");Grant=(string)p.Attribute("grant")??"";
        Receipt=(string)p.Attribute("receipt");refusal=(string)p.Attribute("refused")??"";trouble=(string)p.Attribute("trouble")??"";bool changed=TakeOffers(p);
        handled=(long?)p.Attribute("stamp")??-1;NameRefused=handled==stamp&&p.Attribute("taken")!=null;
        bool expired=Over;TakePass(p);if(expired!=Over)changed=true;
        CanCancelUpload=(string)p.Attribute("handoff")=="1";
        Cancelled=(string)p.Attribute("cancelled");
        string confirm=(string)p.Attribute("ready");
        if(oldGrant!=Grant||outgoing!=null&&(outgoing.Request==Receipt||confirm==outgoing.Request&&outgoing.Phase=="")){
            if(oldGrant!=Grant)scan=null;
            AnnounceUpload(confirm);
        }
        if(ticket!=""&&(string)p.Attribute("key")==Proof(ticket,Id)){ticket="";KeyRefused=p.Attribute("wrong")!=null;Save();Inspect();}
        Roster=(p.Element("team")?.Elements("player")??Enumerable.Empty<XElement>()).Select(e=>new Player{
            Name=(string)e.Attribute("name"),Owner=(bool)e.Attribute("owner"),Editor=(bool)e.Attribute("editor"),Online=(bool)e.Attribute("online"),
            Known=(bool)e.Attribute("known"),Loading=(bool)e.Attribute("loading"),Place=(string)e.Attribute("place")??"",Ended=(bool?)e.Attribute("ended")==true,Key=(string)e.Attribute("branch")??"",App=(string)e.Attribute("app")??"",Version=(string)e.Attribute("version"),Revision=(long)e.Attribute("revision"),
            Seen=new DateTime((long)e.Attribute("seen"),DateTimeKind.Utc)}).ToArray();
        return changed;
    }
    // Which builds are installed on this computer. A player's launcher sends it to the owner.
    void Inspect(){
        if(Host)return;
        XAttribute[] about(Branch b)=>new[]{new XAttribute("version",b.Playable?Version(b.Installed):""),new XAttribute("revision",b.Playable?Revision(b.Installed):0),new XAttribute("loading",b.Active)};
        string path=Path.Combine(PathIn("State"),StateFile);
        string text=new XElement("state",new XAttribute("app",App),stamp==0?null:new[]{new XAttribute("name",wish),new XAttribute("stamp",stamp)},ticket==""?null:new XAttribute("proof",Proof(ticket,Id)),about(Master),new XAttribute("current",Current.Key),Signal(),Requests(),
            Branches.Where(b=>!b.Main&&(b.Playable||b.Download)).Select(b=>new XElement("build",new XAttribute("key",b.Key),about(b)))).ToString();
        Directory.CreateDirectory(PathIn("State"));
        if(!File.Exists(path)||File.ReadAllText(path)!=text)Write(path,text);
    }
    static string Clip(string text,int length){
        text=new string((text??"").Where(c=>!char.IsControl(c)).ToArray());
        return text.Length>length?text.Substring(0,length):text;
    }
    void ReadState(Player p){
        string path=Path.Combine(StateOf(p.Id),StateFile);
        try{
            // The report is a small file. Nobody may fill the disk of the administrator through this folder.
            if(Directory.Exists(StateOf(p.Id))&&new DirectoryInfo(StateOf(p.Id)).GetFiles().Any(f=>f.Length>1048576)&&held.Add(StateOf(p.Id)))rules="";
            var info=new FileInfo(path);
            if(!info.Exists||info.Length>1048576)return;
            using(var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit})){
                var x=XElement.Load(reader);
                p.Requests=x.Elements("delta").GroupBy(d=>(string)d.Attribute("branch")).Select(g=>g.First()).Take(Branches.Length).ToArray();
                x.Elements("delta").Remove();
                if(x.ToString(SaveOptions.DisableFormatting).Length>4096){p.Requests=null;return;}
                p.App=Clip((string)x.Attribute("app"),16);p.Wish=Clip((string)x.Attribute("name"),64);p.Stamp=(long?)x.Attribute("stamp")??0;p.Proof=Clip((string)x.Attribute("proof"),32);p.Key=Clip((string)x.Attribute("current"),8);
                var builds=new Dictionary<string,XElement>{{"",x}};
                foreach(var e in x.Elements("build"))builds[(string)e.Attribute("key")]=e;
                p.Loads=string.Join(" ",builds.Where(b=>(bool)b.Value.Attribute("loading")).Select(b=>b.Key==""?MainName:b.Key));
                if(builds.TryGetValue(p.Key,out var own)){p.Version=Clip((string)own.Attribute("version"),48);p.Revision=(long)own.Attribute("revision");p.Loading=(bool)own.Attribute("loading");}
                p.Known=true;
            }
        }catch(Exception e) when(e is IOException||e is XmlException||e is FormatException||e is OverflowException||e is ArgumentNullException||e is UnauthorizedAccessException){}
    }
    readonly Dictionary<string,string> announced=new Dictionary<string,string>();
    void Survey(Dictionary<string,object> connections){
        if(!Host)return;
        var seen=connections==null?null:Get("stats/device");
        var list=new List<Player>{new Player{Id=Id,Name=Name??Boss,Owner=true,Editor=true,Online=true,Known=true,App=App,Key=Current.Key,Version=Current.Playable?Version(Current.Installed):"",Revision=Current.Playable?Revision(Current.Installed):0}};
        foreach(var peer in Peers){
            var p=new Player{Id=peer.Key,Name=peer.Value,Editor=IsEditor(peer.Key),Place=GroupOf(peer.Key).Name,Ended=Ended(peer.Key)};
            ReadState(p);
            if(connections==null){
                var before=Roster.FirstOrDefault(old=>old.Id==p.Id);
                if(before!=null){p.Online=before.Online;p.Link=before.Link;p.Seen=before.Seen;p.Percent=before.Percent;}
            }else{
                if(connections.TryGetValue(p.Id,out var item)&&item is Dictionary<string,object> link&&(bool)link["connected"]){
                    p.Online=true;
                    p.Link=((string)link["type"]).StartsWith("relay")?L("через посредника","through a relay"):(bool)link["isLocal"]?L("домашняя сеть","home network"):L("напрямую","direct");
                    announced.TryGetValue(p.Id,out var before);
                    if((before??"")!=p.Loads){announced[p.Id]=p.Loads;if(p.Loads!="")Announce(p.Id);}
                    var branch=Branches.FirstOrDefault(b=>b.Key==p.Key);
                    if(p.Loading&&branch!=null&&Served(p.Id,branch)){
                        var packet=packets.FirstOrDefault(e=>e.Value.Branch==branch&&e.Value.Peers.Contains(p.Id));
                        if(packet.Key!=null||p.Requests?.Any(r=>(string)r.Attribute("branch")==branch.Key)!=true)
                            p.Percent=Convert.ToDouble(Get("db/completion?folder="+(packet.Key??branch.Folder)+"&device="+p.Id)["completion"]);
                    }
                }
                if(!p.Online)announced.Remove(p.Id);
                if(seen.TryGetValue(p.Id,out var row)&&DateTime.TryParse((string)((Dictionary<string,object>)row)["lastSeen"],CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal,out var when)&&when.Year>2000)p.Seen=when;
            }
            list.Add(p);
        }
        Roster=list.ToArray();
    }
    public string Pending{
        get{
            if(!CanPublish||Host)return null;
            var id=(string)Outgoing()?.Attribute("submission");
            return id==Receipt?null:id;
        }
    }
    static XElement Draft(string path){
        try{
            var file=new FileInfo(path);
            if(!file.Exists||file.Length>16777216)return null;
            var draft=XElement.Load(path);
            return Weight(draft)<0||draft.Attribute("submission")==null?null:draft;
        }catch(Exception e) when(e is IOException||e is XmlException||e is FormatException||e is OverflowException||e is ArgumentNullException||e is UnauthorizedAccessException){return null;} // incomplete, or it is being replaced right now
    }
    sealed class Trace {public string Mark,Request="";public long Best;public DateTime Moved=DateTime.UtcNow,Seen=DateTime.UtcNow;}
    readonly Dictionary<string,Trace> traces=new Dictionary<string,Trace>();
    // How long nothing has changed and how long the other side has been offline.
    void Watch(string key,string mark,bool online,out double silent,out double away){
        var now=DateTime.UtcNow;
        if(!traces.TryGetValue(key,out var t))traces[key]=t=new Trace();
        if(online)t.Seen=now;
        if(t.Mark!=mark||!online){t.Mark=mark;t.Moved=now;}
        silent=(now-t.Moved).TotalSeconds;away=(now-t.Seen).TotalSeconds;
    }
    // Without a connection the engine forgets the received part of a large file until it opens that file again.
    void Keep(string request,Delivery d){
        var t=traces[d.Peer];
        if(t.Request!=request){t.Request=request;t.Best=0;}
        d.Done=t.Best=Math.Max(t.Best,d.Done);
    }
    static long Number(Dictionary<string,object> d,string name)=>Convert.ToInt64(d[name]);
    static long Weight(XElement draft)=>draft.Elements("file").Sum(f=>(long)f.Attribute("bytes"));
    static string Title(XElement draft)=>Clip((string)draft.Attribute("branch")??MainName,40)+" "+Clip(Version(draft),48);
    // For a moment after a file has disappeared the engine still believes that it is there.
    static bool Here(XElement draft,string dir)=>draft.Elements("file").All(f=>{
        try{return File.Exists(Safe(dir,(string)f.Attribute("name")));}catch(IOException){return true;} // a bad name is refused later
    });
    DateTime mend;
    // The owner's side. True means that the whole build is here and has to be checked.
    bool Receive(string id,bool online,List<Delivery> list){
        var signal=SignalFrom(id,grants[id]);
        if(signal?.Phase=="cancel"){
            CancelUpload(signal);
            Report(L("Паблишер отменил отправку — ","Upload cancelled by ")+Peers[id]);
            return false;
        }
        string folder="bd-push-"+grants[id];
        var stat=Get("db/status?folder="+folder);var draft=Draft(Path.Combine(Upload(grants[id]),UploadManifest));
        string request=(string)draft?.Attribute("submission")??"";
        bool fresh=request!=""&&!(receipts.TryGetValue(id,out var last)&&last==request);
        bool whole=(string)stat["state"]=="idle"&&Number(stat,"needTotalItems")==0&&Number(stat,"errors")==0&&(!fresh||Number(stat,"globalBytes")>=Weight(draft));
        if(signal==null&&!fresh&&(Number(stat,"needTotalItems")==0||Number(stat,"globalBytes")==0)){traces.Remove(id);return false;}
        var d=signal??new Delivery{Peer=id,Channel=grants[id],Request=fresh?request:"",Name=Peers[id],Incoming=true,
            Build=fresh?Title(draft):"",Total=fresh?Weight(draft):Number(stat,"globalBytes")};
        d.Step=Step.Moving;
        d.Done=Math.Max(0,Math.Min(d.Total,Number(stat,"globalBytes")-Number(stat,"needBytes")));
        Watch(id,Number(stat,"globalBytes")+"/"+Number(stat,"needBytes"),online,out double silent,out double away);if(fresh)Keep(request,d);
        list.Add(d);
        bool here=!whole||!fresh||Here(draft,Upload(grants[id]));
        if(!here&&online&&DateTime.UtcNow>mend){mend=DateTime.UtcNow.AddSeconds(10);Repair(folder);}
        if(whole&&fresh&&here){
            if((string)draft.Attribute("handoff")=="1"){
                // Only the publisher can confirm that a complete upload wasn't withdrawn in transit.
                if(signal?.Request!=request)return false;
                if(Value(ready,id)!=request){ready[id]=request;WriteProfiles();return false;}
                if(signal.Phase!="commit")return false;
            }
            if(!refusals.TryGetValue(id,out var no)||no[0]!=request){d.Step=Step.Checking;return true;}
            d.Step=Step.Refused;d.Reason=no[2];
        }else if(!online){if(away>Grace)d.Step=Step.Lost;}
        else if(silent>Patience)d.Step=Number(stat,"errors")>0&&Items(Get("folder/errors?folder="+folder)["errors"]).Any(e=>((string)e["error"]).Contains("insufficient space"))?Step.Disk:Step.Stuck;
        return false;
    }
    // The list of files must arrive last, otherwise the owner would check a build that is not complete. It waits inside
    // .stfolder, which is never sent, until the engine has read all the other files.
    static string Parked(string dir)=>Path.Combine(dir,".stfolder",UploadManifest);
    Task<string> scan;
    bool Listed(string folder,string dir){
        if(!File.Exists(Parked(dir)))return true;
        if(scan==null){scan=Task.Run(()=>Request("db/scan?folder="+folder,"",timeout:3600000));return false;}
        if(!scan.IsCompleted)return false;
        bool done=scan.Status==TaskStatus.RanToCompletion;_=scan.Exception;scan=null;
        if(done){File.Move(Parked(dir),Path.Combine(dir,UploadManifest));Request("db/scan?folder="+folder+"&sub="+UploadManifest,"",timeout:60000);}
        return done;
    }
    XElement Outgoing()=>Draft(Parked(Upload(Grant)))??Draft(Path.Combine(Upload(Grant),UploadManifest));
    // The publisher's side.
    DateTime told=DateTime.MaxValue; // when to send the list of folders again after a new connection
    void Send(List<Delivery> list,Dictionary<string,object> connections){
        if(Withdrawing){list.Add(outgoing);return;}
        var draft=Outgoing();string request=(string)draft?.Attribute("submission")??"";
        if(request==""||request==Receipt){traces.Clear();return;}
        string folder="bd-push-"+Grant;
        bool listed=Listed(folder,Upload(Grant));
        var far=Get("db/completion?folder="+folder+"&device="+Publisher);
        var d=new Delivery{Peer=Publisher,Channel=Grant,Request=request,Managed=outgoing?.Managed==true,Phase=outgoing?.Phase??"",
            Build=Title(draft),Total=Weight(draft),Step=Step.Moving};
        d.Done=Math.Max(0,Math.Min(d.Total,Number(far,"globalBytes")-Number(far,"needBytes")));
        bool whole=listed&&Number(far,"needItems")==0&&Number(far,"needDeletes")==0;
        // The owner may copy a large part from an older build, or the engine may not know yet how much has arrived.
        // Either sign of life is enough: a higher percentage or another sent megabyte.
        long sent=connections.TryGetValue(Publisher,out var link)?Number((Dictionary<string,object>)link,"outBytesTotal")>>20:0;
        if(!Linked)told=DateTime.UtcNow.AddSeconds(3);
        else if(DateTime.UtcNow>told&&listed&&!whole){told=DateTime.MaxValue;Announce(Publisher);}
        Watch(Publisher,(listed?"":DateTime.UtcNow.Ticks.ToString())+d.Done+"/"+sent,Linked,out double silent,out double away);Keep(request,d);
        if(refusal==request){d.Step=Step.Refused;d.Reason=trouble;}
        else if(!Linked&&away>Grace)d.Step=Step.Lost;
        else if(!listed)d.Step=Step.Preparing;
        else if(silent>(whole?300:Patience))d.Step=trouble=="disk"?Step.Disk:Step.Stuck;
        else if(whole)d.Step=Step.Checking;
        list.Add(d);
    }
    // The launcher keeps trying without this button as well, only not at once.
    public void Retry(Delivery d){
        if(d.Channel!=""&&(Host?Value(grants,d.Peer)!=d.Channel:d.Channel!=Grant||d.Request!=Pending||Withdrawing))return;
        if(traces.TryGetValue(d.Peer,out var t))t.Moved=t.Seen=DateTime.UtcNow;
        if(!Running){Start();return;}
        if(d.Step==Step.Refused){
            if(!Host){Resubmit();return;}
            refusals.Remove(d.Peer);traces.Remove(d.Peer);WriteProfiles();Repair("bd-push-"+grants[d.Peer]);return;
        }
        if(d.Step==Step.Lost)Rediscover();
        if(!Host)Seek(15);
        Redial(d.Peer);
    }
    // The same files under a new number. The owner checks them once more.
    void Resubmit(){
        string dir=Upload(Grant);var draft=Draft(Path.Combine(dir,UploadManifest));
        if(draft==null)throw new IOException(L("Опубликуй сборку ещё раз.","Publish the build again."));
        var files=draft.Elements("file").ToArray();int i=0;
        foreach(var f in files){
            string file=Safe(dir,(string)f.Attribute("name"));
            Report(L("Проверка   ","Checking   ")+(++i)+" / "+files.Length+"   "+Path.GetFileName(file));
            if(!File.Exists(file)||Digest(file)!=(string)f.Attribute("hash"))throw new IOException(L("Файл ","File ")+f.Attribute("name").Value+L(" повреждён. Опубликуй сборку ещё раз."," is damaged. Publish the build again."));
        }
        draft.SetAttributeValue("submission",Guid.NewGuid().ToString("N"));
        held.Add(dir);
        try{Sync();Write(Path.Combine(dir,UploadManifest),draft.ToString());}finally{held.Remove(dir);Sync();}
        AnnounceUpload();
    }
    public void AcceptUpload(string id,System.Threading.CancellationToken stop=default(System.Threading.CancellationToken)){
        if(!Host||!IsEditor(id))throw new InvalidOperationException(L("Нет права публикации","You have no right to publish"));
        var dir=Upload(grants[id]);var input=Path.Combine(dir,UploadManifest);
        if(new FileInfo(input).Length>16777216)throw new IOException(L("Слишком большой список файлов","The file list is too large"));
        var draft=XElement.Load(input);
        string request=(string)draft.Attribute("submission");
        if(!Guid.TryParseExact(request,"N",out _)||(string)draft.Attribute("grant")!=grants[id])throw new IOException(L("Загрузка не соответствует роли","The upload does not match the role"));
        if(receipts.TryGetValue(id,out var prior)&&prior==request)return;
        var active=Deliveries.FirstOrDefault(d=>d.Peer==id&&d.Request==request);
        if((string)draft.Attribute("handoff")=="1"){
            var signal=SignalFrom(id,grants[id]);
            if(active==null||signal?.Phase!="commit"||signal.Request!=request||Value(ready,id)!=request)
                throw new IOException(L("Ждём подтверждения от паблишера","Waiting for the publisher to confirm"));
        }
        string bad=null,next=null;
        // The upload must not change while it is being checked.
        held.Add(dir);
        try{
            Sync();stop.ThrowIfCancellationRequested();
            var files=draft.Elements("file").ToArray();
            var branch=FindOrCreate((string)draft.Attribute("branch"));
            next=branch.Cache+".next";Clean(next);
            Directory.CreateDirectory(Path.Combine(next,".stfolder"));
            int i=0;
            foreach(var f in files){
                stop.ThrowIfCancellationRequested();
                var name=(string)f.Attribute("name");
                string dest=Safe(next,name),source=Safe(dir,name);
                if(name.StartsWith(".")||name.Equals(Manifest,StringComparison.OrdinalIgnoreCase)||name.Equals(UploadManifest,StringComparison.OrdinalIgnoreCase))throw new IOException(L("Недопустимый файл","Invalid file"));
                var check=new FileInfo(source);
                if((check.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException(L("Недопустимая ссылка","Links are not allowed"));
                for(DirectoryInfo parent=check.Directory;parent!=null&&!parent.FullName.Equals(Path.GetFullPath(dir),StringComparison.OrdinalIgnoreCase);parent=parent.Parent)
                    if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException(L("Недопустимая папка","Invalid folder"));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                Report(L("Приём от ","Receiving from ")+Peers[id]+"   "+(++i)+" / "+files.Length);
                Link(source,dest);
                if(check.Length!=(long)f.Attribute("bytes")||Digest(dest,stop)!=(string)f.Attribute("hash")){bad=source;throw new IOException(L("Файл ","File ")+name+L(" повреждён"," is damaged"));}
            }
            RequireGame(next);
            var doc=new XElement("release",new XAttribute("revision",NextRevision(branch)),new XAttribute("version",Version(draft)),
                new XAttribute("source",id),new XAttribute("submission",request),new XElement("notes",Notes(draft)),files);
            stop.ThrowIfCancellationRequested();
            Release(branch,doc);
            receipts[id]=request;ClearTransfer(id);Save();WriteProfiles();
        }catch(OperationCanceledException) when(active!=null){
            CancelUpload(active);
            if(next!=null)Clean(next);
            throw;
        }catch(Exception e){
            try{if(next!=null)Clean(next);}catch(IOException){}catch(UnauthorizedAccessException){}
            // A damaged file is received again once. After that the publisher has to know about it.
            traces.Remove(id);
            if(bad!=null&&retried.Add(request)){File.Delete(bad);throw new IOException(e.Message+L(", скачиваем его заново",", downloading it again"));}
            string code=bad!=null?"damaged":(e.HResult&0xFFFF)==112?"disk":"files";bad=null;
            refusals[id]=new[]{request,code,e.Message};WriteProfiles();
            throw;
        }finally{
            held.Remove(dir);Sync();
            if(bad!=null){Repair("bd-push-"+grants[id]);mend=DateTime.UtcNow.AddSeconds(5);}
        }
    }
    long NextRevision(Branch b)=>Math.Max(DateTime.UtcNow.Ticks,Revision(Build(b,b.Cache))+1);
    // Inspect only channels in the local access list. Uploaded files cannot change the list.
    public string Poll(){
        Events();
        var connections=(Dictionary<string,object>)Get("system/connections")["connections"];
        bool connected=Peers.Keys.Any(peer=>connections.TryGetValue(peer,out var obj)&&(bool)((Dictionary<string,object>)obj)["connected"]);
        if(connected)Seek(30);
        else if(Linked)Seek(Branches.Any(b=>b.Active)?5:15);
        Linked=connected;
        if(Host){
            if(Watchdog&&Reroute())return null;
            Survey(connections);Tend();ServeDeltas();
            var list=new List<Delivery>();string ready=null;
            foreach(string id in grants.Keys.ToArray())
                if(Receive(id,connections.TryGetValue(id,out var item)&&(bool)((Dictionary<string,object>)item)["connected"],list))ready=ready??id;
            Deliveries=list.ToArray();
            if(ready!=null)return ready;
            if(grants.Count>0&&DateTime.UtcNow>writtenAt.AddSeconds(8)&&teamKey!=TeamKey())WriteProfiles();
        }else{
            if(Watchdog&&ReconnectDownload())return null;
            if(!connected&&Watchdog&&DateTime.UtcNow>nextSearch)Search();
            string old=Grant,previous=outgoing?.Request;bool changed=LoadBadge();
            if(old!=Grant||changed){Inspect();Sync();}
            if(changed)Sweep();
            if(old!=Grant&&previous!=null&&Cancelled==previous)Retire(old);
            if(old!=Grant){Deliveries=new Delivery[0];traces.Clear();return "access";}
            var list=new List<Delivery>();
            PlanDeltas();
            if(CanPublish)Send(list,connections);
            Deliveries=list.ToArray();
            foreach(var b in Branches.Where(b=>b.Active)){
                if(b.UsePatch){
                    if(PatchReady(b)){Ready=b;return "apply";}
                    continue;
                }
                if(Status(b)){
                    var local=Build(b,b.Cache);
                    if(local!=null&&Revision(local)>=Revision(b.Offer)&&Revision(local)>=Revision(b.Installed)){Ready=b;return "apply";}
                }
            }
        }
        return null;
    }
}
}
