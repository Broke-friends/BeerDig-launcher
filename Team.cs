using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.IO.Compression;

namespace BigDig {
sealed class Player {
    public string Id="",Name="",Version="",Link="",App="",Key="",Loads="";
    public long Revision;
    public bool Owner,Editor,Online,Known,Loading;
    public double Percent=-1;
    public DateTime Seen;
}
sealed partial class Station {
    // All membership decisions are made at the owner. Each publisher has an
    // isolated upload directory. A new grant starts a new channel.
    readonly Dictionary<string,string> grants=new Dictionary<string,string>();
    readonly Dictionary<string,string> receipts=new Dictionary<string,string>();
    readonly HashSet<string> refused=new HashSet<string>();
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
        const string alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        string raw=id.Replace("-","");
        for(int group=0;group<56;group+=14){
            int sum=0;
            for(int i=0;i<13;i++){
                int n=alphabet.IndexOf(raw[group+i])*(1+i%2);
                sum+=n/32+n%32;
            }
            if(raw[group+13]!=alphabet[(32-sum%32)%32])throw new IOException(L("В ID ошибка. Скопируй его заново.","The ID has a mistake. Copy it again."));
        }
        return id;
    }
    public void Member(string raw,string nickname,bool editor,bool remove=false){
        if(!Host)throw new InvalidOperationException(L("Список доступен администратору.","Only the administrator can change the list."));
        string id=RequireId(raw);
        if(id==Id)throw new IOException(L("Это твой ID.","This is your own ID."));
        nickname=nickname.Trim();
        if(!remove&&(nickname.Length<1||nickname.Length>32||nickname.Any(char.IsControl)))throw new IOException(L("Введи имя длиной от 1 до 32 символов.","Enter a name of 1 to 32 characters."));
        if(remove)Peers.Remove(id);else Peers[id]=nickname;
        if(!editor||remove){grants.Remove(id);receipts.Remove(id);}
        else if(!IsEditor(id))grants[id]=Guid.NewGuid().ToString("N");
        Save();Survey(null);WriteProfiles();Sync();
    }
    public void Connect(string invite){
        if(Host||Running)throw new InvalidOperationException();
        var parts=invite.Trim().ToUpperInvariant().Split('.');
        string id=RequireId(parts[0]);
        if(parts.Length!=2||!Regex.IsMatch(parts[1],"^[0-9A-F]{64}$")||id==Id)throw new IOException(L("Проверь файл подключения к BigDig.","Check the team.txt file."));
        if(!string.IsNullOrEmpty(Pin)&&(Pin!=parts[1]||Publisher!=id))throw new IOException(L("Эта папка привязана к другой команде.","This folder belongs to another team."));
        Publisher=id;Pin=parts[1];Peers.Clear();Peers[id]="BigDig";Save();LoadBadge();
    }
    public void Save(){
        var x=new XElement("settings",new XAttribute("pin",Pin??""),new XAttribute("host",Publisher??""),new XAttribute("limit",Limit),new XAttribute("port",listen),
            Peers.Select(p=>new XElement("peer",new XAttribute("id",p.Key),
                new XAttribute("grant",grants.TryGetValue(p.Key,out var g)?g:""),
                new XAttribute("receipt",receipts.TryGetValue(p.Key,out var r)?r:""),p.Value)),
            Host?Branches.Where(b=>!b.Main).Select(b=>new XElement("branch",new XAttribute("key",b.Key),new XAttribute("name",b.Name))):null);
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
            new XAttribute("loading",p.Loading),new XAttribute("branch",p.Key),new XAttribute("app",p.App),new XAttribute("version",p.Version),new XAttribute("revision",p.Revision),
            new XAttribute("seen",p.Online||p.Seen==default(DateTime)?0:p.Seen.Ticks))));
        foreach(var p in Peers){
            string id=p.Key;
            var badge=new XElement("profile",new XAttribute("id",id),new XAttribute("name",p.Value),
                new XAttribute("grant",IsEditor(id)?grants[id]:""),
                new XAttribute("receipt",receipts.TryGetValue(id,out var r)?r:""),new XAttribute("branches",1));
            // Older launchers read only the first element, the main branch.
            foreach(var b in Branches.Where(b=>b.Offer!=null)){
                var offer=new XElement(b.Main?"offer":"branch",new XAttribute("version",Version(b.Offer)),
                    new XAttribute("revision",Revision(b.Offer)),new XAttribute("size",Size(b.Offer)),new XElement("notes",Notes(b.Offer)));
                if(!b.Main)offer.Add(new XAttribute("key",b.Key),new XAttribute("name",b.Name));
                badge.Add(offer);
            }
            if(IsEditor(id))badge.Add(team);
            Directory.CreateDirectory(Badge(id));
            string path=Path.Combine(Badge(id),Manifest);
            string xml=Sign(badge).ToString();
            if(!File.Exists(path)||File.ReadAllText(path)!=xml)Write(path,xml);
        }
        teamKey=TeamKey();writtenAt=DateTime.UtcNow;
    }
    string teamKey;DateTime writtenAt;
    string TeamKey()=>string.Join("|",Roster.Select(p=>p.Name+p.Editor+p.Online+p.Known+p.Loading+p.Key+p.App+p.Version+p.Revision));
    // In-memory state for the isolated --ui-test process only.
    internal void Preview(string role){
        Linked=true;
        XElement offer(int revision,string version,long size)=>new XElement("offer",new XAttribute("revision",revision),new XAttribute("version",version),new XAttribute("size",size));
        Branch town=new Branch(Root,"00000001","new-map"){Offer=offer(5,"2026.12.24-1530",13180000000)},rope=new Branch(Root,"00000002","rope-test"){Offer=offer(4,"2026.12.23-1200",12900000000),Installed=offer(3,"2026.12.20-1815",12900000000)};
        Master.Offer=offer(2,"2026.12.24-1304",13180000000);
        Branches=role=="owner"?new[]{Master,rope,town}:new[]{Master,rope,town,new Branch(Root,"00000003","old-idea"){Installed=offer(1,"2026.12.01-1000",9900000000),Closed=true}};
        Update="0.5.0";Branching=true;
        if(role!="owner"){Name=L("Игрок","Player");Grant=role=="editor"?Guid.NewGuid().ToString("N"):"";}
        Roster=new[]{
            new Player{Name="Администратор",App=App,Owner=true,Editor=true,Online=true,Known=true,Version="2026.12.24-1304",Revision=2},
            new Player{Name=L("Игрок 1","Player 1"),App=App,Editor=true,Online=true,Known=true,Version="2026.12.24-1304",Revision=2,Link=L("домашняя сеть","home network")},
            new Player{Name=L("Игрок 2","Player 2"),App=App,Online=true,Known=true,Loading=true,Percent=43,Key="00000001",Link=L("напрямую","direct")},
            new Player{Name=L("Игрок 3","Player 3"),App="0.3.2",Known=true,Key="00000002",Version="2026.12.20-1815",Revision=3,Seen=new DateTime(2026,12,23,21,40,0,DateTimeKind.Local)},
            new Player{Name=L("Игрок 4","Player 4"),App=App,Online=true,Known=true,Link=L("через посредника","through a relay")},
            new Player{Name=L("Игрок 5","Player 5")},
        };
        if(role=="owner")for(int i=1;i<Roster.Length;i++){string id=string.Join("-",Enumerable.Repeat(new string((char)('A'+i),7),8));Roster[i].Id=id;Peers[id]=Roster[i].Name;if(i==1)grants[id]="";}
    }
    // True means that the shared folders have to be updated.
    public bool LoadBadge(){
        if(Host){Name="Администратор";Branching=true;foreach(var b in Branches)b.Offer=Build(b,b.Cache);return false;}
        var p=Read(Badge(Id));
        if(p==null)return false;
        if(p.Name!="profile"||(string)p.Attribute("id")!=Id)throw new IOException(L("Получен чужой профиль","Received a profile of another player"));
        Name=(string)p.Attribute("name");Grant=(string)p.Attribute("grant")??"";
        Receipt=(string)p.Attribute("receipt");bool changed=TakeOffers(p);
        Roster=(p.Element("team")?.Elements("player")??Enumerable.Empty<XElement>()).Select(e=>new Player{
            Name=(string)e.Attribute("name"),Owner=(bool)e.Attribute("owner"),Editor=(bool)e.Attribute("editor"),Online=(bool)e.Attribute("online"),
            Known=(bool)e.Attribute("known"),Loading=(bool)e.Attribute("loading"),Key=(string)e.Attribute("branch")??"",App=(string)e.Attribute("app")??"",Version=(string)e.Attribute("version"),Revision=(long)e.Attribute("revision"),
            Seen=new DateTime((long)e.Attribute("seen"),DateTimeKind.Utc)}).ToArray();
        return changed;
    }
    // Which builds are installed on this computer. A player's launcher sends it to the owner.
    void Inspect(){
        if(Host)return;
        XAttribute[] about(Branch b)=>new[]{new XAttribute("version",b.Playable?Version(b.Installed):""),new XAttribute("revision",b.Playable?Revision(b.Installed):0),new XAttribute("loading",b.Download)};
        string path=Path.Combine(PathIn("State"),StateFile);
        string text=new XElement("state",new XAttribute("app",App),about(Master),new XAttribute("current",Current.Key),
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
            var info=new FileInfo(path);
            if(!info.Exists||info.Length>4096)return;
            using(var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit})){
                var x=XElement.Load(reader);
                p.App=Clip((string)x.Attribute("app"),16);p.Key=Clip((string)x.Attribute("current"),8);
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
        var list=new List<Player>{new Player{Id=Id,Name="Администратор",Owner=true,Editor=true,Online=true,Known=true,App=App,Key=Current.Key,Version=Current.Playable?Version(Current.Installed):"",Revision=Current.Playable?Revision(Current.Installed):0}};
        foreach(var peer in Peers){
            var p=new Player{Id=peer.Key,Name=peer.Value,Editor=IsEditor(peer.Key)};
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
                    if(p.Loading&&branch!=null)p.Percent=Convert.ToDouble(Get("db/completion?folder="+branch.Folder+"&device="+p.Id)["completion"]);
                }
                if(seen.TryGetValue(p.Id,out var row)&&DateTime.TryParse((string)((Dictionary<string,object>)row)["lastSeen"],CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal,out var when)&&when.Year>2000)p.Seen=when;
            }
            list.Add(p);
        }
        Roster=list.ToArray();
    }
    public string Pending{
        get{
            if(!CanPublish||Host)return null;
            string path=Path.Combine(Upload(Grant),UploadManifest);
            if(!File.Exists(path))return null;
            var id=(string)XElement.Load(path).Attribute("submission");
            return id==Receipt?null:id;
        }
    }
    public void AcceptUpload(string id){
        if(!Host||!IsEditor(id))throw new InvalidOperationException(L("Нет права публикации","You have no right to publish"));
        var dir=Upload(grants[id]);var input=Path.Combine(dir,UploadManifest);
        if(new FileInfo(input).Length>16777216)throw new IOException(L("Слишком большой список файлов","The file list is too large"));
        var draft=XElement.Load(input);
        string request=(string)draft.Attribute("submission");
        if(!Guid.TryParseExact(request,"N",out _)||(string)draft.Attribute("grant")!=grants[id])throw new IOException(L("Загрузка не соответствует роли","The upload does not match the role"));
        if(receipts.TryGetValue(id,out var prior)&&prior==request)return;
        refused.Add(request);
        // The upload must not change while it is being checked.
        held.Add(dir);Sync();
        try{
            var files=draft.Elements("file").ToArray();
            var branch=FindOrCreate((string)draft.Attribute("branch"));
            string next=branch.Cache+".next";Clean(next);
            Directory.CreateDirectory(Path.Combine(next,".stfolder"));
            int i=0;
            foreach(var f in files){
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
                if(check.Length!=(long)f.Attribute("bytes")||Digest(dest)!=(string)f.Attribute("hash"))throw new IOException(L("Получен неполный файл ","Received an incomplete file ")+name);
            }
            RequireGame(next);
            var doc=new XElement("release",new XAttribute("revision",NextRevision(branch)),new XAttribute("version",Version(draft)),
                new XAttribute("source",id),new XAttribute("submission",request),new XElement("notes",Notes(draft)),files);
            Release(branch,doc);
            receipts[id]=request;Save();WriteProfiles();
        }finally{held.Remove(dir);Sync();}
    }
    long NextRevision(Branch b)=>Math.Max(DateTime.UtcNow.Ticks,Revision(Build(b,b.Cache))+1);
    // Inspect only channels in the local access list. Uploaded files cannot change the list.
    public string Poll(){
        Events();
        var connections=(Dictionary<string,object>)Get("system/connections")["connections"];
        bool connected=Peers.Keys.Any(peer=>connections.TryGetValue(peer,out var obj)&&(bool)((Dictionary<string,object>)obj)["connected"]);
        if(connected)Seek(30);
        else if(Linked)Seek(15);
        Linked=connected;
        if(Host){
            Survey(connections);
            foreach(var p in grants){
                var path=Path.Combine(Upload(p.Value),UploadManifest);
                if(!File.Exists(path)||new FileInfo(path).Length>16777216)continue;
                var stat=Get("db/status?folder=bd-push-"+p.Value);
                if((string)stat["state"]!="idle"||Convert.ToInt64(stat["needTotalItems"])!=0||Convert.ToInt64(stat["errors"])!=0)continue;
                string req=(string)XElement.Load(path).Attribute("submission");
                if(!refused.Contains(req)&&(!receipts.TryGetValue(p.Key,out var last)||last!=req))return p.Key;
            }
            if(grants.Count>0&&DateTime.UtcNow>writtenAt.AddSeconds(8)&&teamKey!=TeamKey())WriteProfiles();
        }else{
            if(!connected&&Watchdog&&DateTime.UtcNow>nextSearch)Search();
            string old=Grant;bool changed=LoadBadge();
            if(old!=Grant||changed)Sync();
            if(changed)Sweep();
            if(old!=Grant)return "access";
            foreach(var b in Branches.Where(b=>b.Download)){
                if(Status(b,out string message,out double pct)){
                    var local=Build(b,b.Cache);
                    if(local!=null&&Revision(local)>=Revision(b.Offer)&&Revision(local)>=Revision(b.Installed)){Ready=b;return "apply";}
                }
                b.Progress=pct;b.Hint=message;
            }
        }
        return null;
    }
}
}
