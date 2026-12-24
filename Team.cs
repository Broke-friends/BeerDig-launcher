using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.IO.Compression;

namespace BigDig {
sealed partial class Station {
    // All membership decisions are made at the owner. Each publisher has an
    // isolated upload directory. A new grant starts a new channel.
    readonly Dictionary<string,string> grants=new Dictionary<string,string>();
    readonly Dictionary<string,string> receipts=new Dictionary<string,string>();
    public string Name { get; private set; }
    public string Grant { get; private set; }
    public string Receipt { get; private set; }
    public bool CanPublish=>Host||!string.IsNullOrEmpty(Grant);
    public bool IsEditor(string id)=>grants.ContainsKey(id);
    public bool Download {get; private set;}
    public XElement Offer {get;private set;}
    public volatile Dictionary<string,string> Presence=new Dictionary<string,string>();
    public double Progress;
    public string Hint="";
    public bool Linked;
    public string Destination=>PathIn("Uploads");
    string BadgeId(string id)=>"bd-user-"+id.Replace("-","").ToLowerInvariant();
    string Badge(string id)=>Path.Combine(Root,"Profiles",id);
    string Upload(string grant)=>Path.Combine(Destination,grant);
    const string UploadManifest="submission.xml";
    public static string Version(XElement doc)=>(string)doc?.Attribute("version")??"";
    public static long Revision(XElement doc)=>(long?)doc?.Attribute("revision")??0L;
    public static string Notes(XElement doc)=>(string)doc?.Element("notes")??"";
    public static string Role(bool editor)=>editor?"Паблишер":"Тестер";
    static string RequireId(string input){
        string id=input.Trim().ToUpperInvariant();
        if(!Regex.IsMatch(id,@"^[A-Z2-7]{7}(-[A-Z2-7]{7}){7}$"))throw new IOException("Скопируй полный ID из профиля игрока.");
        const string alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        string raw=id.Replace("-","");
        for(int group=0;group<56;group+=14){
            int sum=0;
            for(int i=0;i<13;i++){
                int n=alphabet.IndexOf(raw[group+i])*(1+i%2);
                sum+=n/32+n%32;
            }
            if(raw[group+13]!=alphabet[(32-sum%32)%32])throw new IOException("В ID ошибка. Скопируй его заново.");
        }
        return id;
    }
    public void Member(string raw,string nickname,bool editor,bool remove=false){
        if(!Host||Running)throw new InvalidOperationException("Список доступен администратору.");
        string id=RequireId(raw);
        if(id==Id)throw new IOException("Это твой ID.");
        nickname=nickname.Trim();
        if(!remove&&(nickname.Length<1||nickname.Length>32||nickname.Any(char.IsControl)))throw new IOException("Введи имя длиной от 1 до 32 символов.");
        if(remove)Peers.Remove(id);else Peers[id]=nickname;
        if(!editor||remove){grants.Remove(id);receipts.Remove(id);}
        else if(!IsEditor(id))grants[id]=Guid.NewGuid().ToString("N");
        Save();WriteProfiles();
    }
    public void Connect(string invite){
        if(Host||Running)throw new InvalidOperationException();
        var parts=invite.Trim().ToUpperInvariant().Split('.');
        string id=RequireId(parts[0]);
        if(parts.Length!=2||!Regex.IsMatch(parts[1],"^[0-9A-F]{64}$")||id==Id)throw new IOException("Проверь файл подключения к BigDig.");
        if(!string.IsNullOrEmpty(Pin)&&(Pin!=parts[1]||Publisher!=id))throw new IOException("Эта папка привязана к другой команде.");
        Publisher=id;Pin=parts[1];Peers.Clear();Peers[id]="BigDig";Save();LoadBadge();
    }
    public void Save(){
        var x=new XElement("settings",new XAttribute("pin",Pin??""),new XAttribute("host",Publisher??""),new XAttribute("limit",Limit),
            Peers.Select(p=>new XElement("peer",new XAttribute("id",p.Key),
                new XAttribute("grant",grants.TryGetValue(p.Key,out var g)?g:""),
                new XAttribute("receipt",receipts.TryGetValue(p.Key,out var r)?r:""),p.Value)));
        Write(PathIn("settings.xml"),x.ToString());
    }
    // Only the public device ID and signing fingerprint leave the owner's machine.
    public void PackClient(string template,string destination){
        if(!Host)throw new InvalidOperationException();
        string tmp=destination+".tmp";
        using(var input=ZipFile.OpenRead(template))
        using(var file=new FileStream(tmp,FileMode.Create,FileAccess.Write))
        using(var output=new ZipArchive(file,ZipArchiveMode.Create)){
            foreach(string name in new[]{"BigDigLauncher.exe","README.txt","Engine/syncthing.exe","Engine/AUTHORS.txt","Engine/LICENSE.txt","Engine/README.txt"}){
                string path="BigDigTester/"+name;
                using(var src=input.GetEntry(path).Open())
                using(var dst=output.CreateEntry(path).Open())src.CopyTo(dst);
            }
            using(var writer=new StreamWriter(output.CreateEntry("BigDigTester/team.txt").Open()))writer.Write(Invite);
        }
        if(File.Exists(destination))File.Replace(tmp,destination,null);else File.Move(tmp,destination);
    }
    void WriteProfiles(){
        if(!Host)return;
        var release=Read(Cache);
        Offer=release;
        foreach(var p in Peers){
            string id=p.Key;
            var badge=new XElement("profile",new XAttribute("id",id),new XAttribute("name",p.Value),
                new XAttribute("grant",IsEditor(id)?grants[id]:""),
                new XAttribute("receipt",receipts.TryGetValue(id,out var r)?r:""));
            if(release!=null)badge.Add(new XElement("offer",new XAttribute("version",Version(release)),
                new XAttribute("revision",Revision(release)),new XAttribute("size",release.Elements("file").Sum(f=>(long)f.Attribute("bytes"))),
                new XElement("notes",Notes(release))));
            Directory.CreateDirectory(Badge(id));
            string path=Path.Combine(Badge(id),Manifest);
            string xml=Sign(badge).ToString();
            if(!File.Exists(path)||File.ReadAllText(path)!=xml)Write(path,xml);
        }
    }
    // In-memory state for the isolated --ui-test process only.
    internal void PreviewOffer(){
        Name="Игрок";Linked=true;
        Offer=new XElement("offer",new XAttribute("revision",2),new XAttribute("version","2026.12.24"),new XAttribute("size",13181281181L));
    }
    public void LoadBadge(){
        if(Host){Name="Администратор";Offer=Read(Cache);return;}
        var p=Read(Badge(Id));
        if(p==null)return;
        if(p.Name!="profile"||(string)p.Attribute("id")!=Id)throw new IOException("Получен чужой профиль");
        Name=(string)p.Attribute("name");Grant=(string)p.Attribute("grant")??"";
        Receipt=(string)p.Attribute("receipt");Offer=p.Element("offer");
    }
    public void SetDownload(bool enable){
        if(Host||Running)throw new InvalidOperationException();
        Download=enable;
        if(enable)Write(PathIn("downloading"),"1");else File.Delete(PathIn("downloading"));
    }
    void AddShares(XElement configDoc,XElement template,XElement data){
        if(!Host&&!Download)data.SetElementValue("paused","true");
        void Add(string id,string path,bool send,string peer){
            Directory.CreateDirectory(Path.Combine(path,".stfolder"));
            var f=new XElement(template.Element("folder"));
            f.SetAttributeValue("id",id);f.SetAttributeValue("path",path);
            f.SetAttributeValue("label",id);f.SetAttributeValue("type",send?"sendonly":"receiveonly");
            f.SetAttributeValue("fsWatcherDelayS",1);f.SetAttributeValue("rescanIntervalS",60);
            f.Elements("device").Remove();
            f.Add(new XElement("device",new XAttribute("id",Id)),new XElement("device",new XAttribute("id",peer)));
            configDoc.AddFirst(f);
        }
        foreach(string peer in Peers.Keys){
            string id=Host?peer:Id;
            Add(BadgeId(id),Badge(id),Host,peer);
            string grant=Host?(IsEditor(id)?grants[id]:null):Grant;
            if(Guid.TryParseExact(grant,"N",out _))Add("bd-push-"+grant,Upload(grant),!Host,peer);
        }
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
        if(!Host||Running||!IsEditor(id))throw new InvalidOperationException("Нет права публикации");
        var dir=Upload(grants[id]);var input=Path.Combine(dir,UploadManifest);
        if(new FileInfo(input).Length>16777216)throw new IOException("Слишком большой список файлов");
        var draft=XElement.Load(input);
        string request=(string)draft.Attribute("submission");
        if(!Guid.TryParseExact(request,"N",out _)||(string)draft.Attribute("grant")!=grants[id])throw new IOException("Загрузка не соответствует роли");
        if(receipts.TryGetValue(id,out var prior)&&prior==request)return;
        var files=draft.Elements("file").ToArray();
        string next=Cache+".next";Clean(next);
        Directory.CreateDirectory(Path.Combine(next,".stfolder"));
        int i=0;
        foreach(var f in files){
            var name=(string)f.Attribute("name");
            string dest=Safe(next,name),source=Safe(dir,name);
            if(name.StartsWith(".")||name.Equals(Manifest,StringComparison.OrdinalIgnoreCase)||name.Equals(UploadManifest,StringComparison.OrdinalIgnoreCase))throw new IOException("Недопустимый файл");
            var check=new FileInfo(source);
            if((check.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Недопустимая ссылка");
            for(DirectoryInfo parent=check.Directory;parent!=null&&!parent.FullName.Equals(Path.GetFullPath(dir),StringComparison.OrdinalIgnoreCase);parent=parent.Parent)
                if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Недопустимая папка");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            Report($"Приём от {Peers[id]}   {++i} / {files.Length}");
            File.Copy(source,dest);
            if(check.Length!=(long)f.Attribute("bytes")||Digest(dest)!=(string)f.Attribute("hash"))throw new IOException("Получен неполный файл "+name);
        }
        RequireGame(next);
        var doc=new XElement("release",new XAttribute("revision",NextRevision()),new XAttribute("version",Version(draft)),
            new XAttribute("source",id),new XAttribute("submission",request),new XElement("notes",Notes(draft)),files);
        Sign(doc).Save(Path.Combine(next,Manifest));Swap(Cache);
        receipts[id]=request;Save();WriteProfiles();
    }
    long NextRevision()=>Math.Max(DateTime.UtcNow.Ticks,Revision(Read(Cache))+1);
    // Inspect only channels in the local access list. Uploaded files cannot change the list.
    public string Poll(){
        var connections=(Dictionary<string,object>)Get("system/connections")["connections"];
        var onlineNow=new Dictionary<string,string>();bool connected=false;
        foreach(var peer in Peers.Keys){
            bool online=connections.TryGetValue(peer,out var obj)&&(bool)((Dictionary<string,object>)obj)["connected"];
            connected|=online;onlineNow[peer]=online?"В сети":"Не в сети";
        }
        Presence=onlineNow;Linked=connected;
        if(Host){
            foreach(var p in grants){
                var path=Path.Combine(Upload(p.Value),UploadManifest);
                if(!File.Exists(path)||new FileInfo(path).Length>16777216)continue;
                var stat=Get("db/status?folder=bd-push-"+p.Value);
                if((string)stat["state"]!="idle"||Convert.ToInt64(stat["needTotalItems"])!=0||Convert.ToInt64(stat["errors"])!=0)continue;
                string req=(string)XElement.Load(path).Attribute("submission");
                if(!receipts.TryGetValue(p.Key,out var last)||last!=req)return p.Key;
            }
        }else{
            string old=Grant;LoadBadge();
            if(old!=Grant)return "reload";
            if(Download){
                if(Status(out string message,out double pct)){
                    var local=Read(Cache);
                    if(local!=null&&Revision(local)>=Revision(Offer)&&Revision(local)>=Revision(Read(Game)))return "apply";
                }
                Progress=pct;Hint=message;
            }
        }
        return null;
    }
}
}