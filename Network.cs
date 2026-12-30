using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace BigDig {
// The engine starts once and keeps its connections until the window closes. Installing, publishing and
// team changes are applied to the running engine: every restart would cost the players several minutes.
sealed partial class Station {
    const string Folder="bigdig-test";
    string home, config, api, token, session="";
    Process proc;
    Leash leash;
    int listen, lastEvent;
    public bool Running {get {return proc!=null&&!proc.HasExited;}}
    public bool Local=false, RelayOnly=false; // for the network tests
    public int Port=0, Limit;
    public int Drops, Heals;
    public bool Watchdog=true;
    public Dictionary<string,int> Loopback = new Dictionary<string,int>();
    readonly Dictionary<string,string> sessions=new Dictionary<string,string>();
    readonly HashSet<string> held=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};

    sealed class Share {
        public string Id,Label,Path;
        public bool Send,Paused;
        public int Rescan,Delay;
        public string[] Peers;
        public string Type=>Send?"sendonly":"receiveonly";
    }
    static int AvailablePort(){
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();return port;
    }
    static bool Free(int port){
        if(port<1024||port>65535)return false;
        try{var probe=new TcpListener(IPAddress.Any,port);probe.Start();probe.Stop();return true;}catch(SocketException){return false;}
    }
    Process Execute(string verb){
        var info=new ProcessStartInfo(Engine,verb+" --home=\""+home+"\""){
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true};
        info.EnvironmentVariables["STNOUPGRADE"]="1";
        if(detour!=null)info.EnvironmentVariables["ALL_PROXY"]=detour.Address;
        return Process.Start(info);
    }
    const string EngineHash="E844A794EB7698DD2B9E315117CB3BDF90F79BDD8126BADB77D6DD0E1A047CE8";
    void InitNetwork(){
        if(Digest(Engine)!=EngineHash)throw new IOException(L("Повреждён Syncthing 2.2.0","Syncthing 2.2.0 is damaged"));
        home=PathIn("Transport");config=Path.Combine(home,"config.xml");
        if(!File.Exists(config)){
            using(var p=Execute("generate")){if(!p.WaitForExit(20000)||p.ExitCode!=0)throw new IOException(L("Не удалось создать ID","Could not create an ID"));}
        }
        // The XML device list may be sorted by Syncthing on shutdown.
        var query=new ProcessStartInfo(Engine,"device-id --home=\""+home+"\""){
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using(var p=Process.Start(query)){
            var id=p.StandardOutput.ReadToEnd().Trim();
            if(!p.WaitForExit(15000)||p.ExitCode!=0)throw new IOException(L("Не удалось прочитать ID устройства.","Could not read the device ID."));
            Id=RequireId(id);
        }
        XElement[] saved={};
        if(File.Exists(PathIn("settings.xml"))){
            var x=XElement.Load(PathIn("settings.xml"));saved=x.Elements("branch").ToArray();
            if(!Host){Pin=(string)x.Attribute("pin");Publisher=(string)x.Attribute("host");}
            LoadAccess(x);
            Limit=(int)x.Attribute("limit");listen=(int?)x.Attribute("port")??0;Bypass=(bool?)x.Attribute("bypass")??true;
            foreach(var p in x.Elements("peer")){
                string id=(string)p.Attribute("id");
                if(!Host&&id!=Publisher)continue;
                Peers[id]=p.Value;
                string grant=(string)p.Attribute("grant");
                if(Host&&Guid.TryParseExact(grant,"N",out _)){
                    cancelled[id]=(string)p.Attribute("cancelled")??"";
                    grants[id]=grant;receipts[id]=(string)p.Attribute("receipt")??"";
                }
            }
        }
        LoadBranches(saved);LoadBadge();Sweep();Inspect();Survey(null);OwnPass();
    }
    // The wanted state. The startup file and the live settings are both written from this list.
    List<Share> Shares(){
        var list=new List<Share>();
        void Add(string id,string label,string path,bool send,int rescan,int delay,bool paused,params string[] peers){
            Directory.CreateDirectory(Path.Combine(path,".stfolder"));
            list.Add(new Share{Id=id,Label=label,Path=path,Send=send,Rescan=rescan,Delay=delay,Paused=paused||held.Contains(path),Peers=peers});
        }
        foreach(var b in Branches.Where(IsShared))Add(b.Folder,b.Main?"BigDig":"BigDig "+b.Name,b.Cache,Host,300,2,!Host&&(!b.Active||b.UsePatch),Peers.Keys.Where(id=>!Host||Served(id,b)).ToArray());
        foreach(string peer in Peers.Keys){
            string id=Host?peer:Id;
            Add(BadgeId(id),BadgeId(id),Badge(id),Host,60,1,false,peer);
            string state=Host?StateOf(id):PathIn("State");
            Directory.CreateDirectory(state);
            // A player may only send one small file with the installed version.
            if(Host&&!File.Exists(Path.Combine(state,".stignore")))File.WriteAllText(Path.Combine(state,".stignore"),"!/"+StateFile+"\n*\n");
            Add(StateId(id),StateId(id),state,!Host,60,1,false,peer);
            string grant=Host?(IsEditor(id)?grants[id]:null):Grant;
            if(Guid.TryParseExact(grant,"N",out _))Add("bd-push-"+grant,"bd-push-"+grant,Upload(grant),!Host,60,1,!Host&&Withdrawing,peer);
        }
        AddDeltaShares(list);
        return list;
    }
    string[] Addresses(string id){
        if(Local)return new[]{"tcp://127.0.0.1:"+Loopback[id]};
        return Host||RelayOnly?new[]{"dynamic"}:new[]{"dynamic","tcp://127.0.0.1:22000"};
    }
    // The first player with a key can only knock while the network of the administrator is running.
    public bool Needed=>Peers.Count>0||Tickets.Any(t=>t.Free);
    public void Start(){
        if(Running)return;
        if(Host){WriteProfiles();rules=Rules();}
        Inspect();
        if(!Needed)return;
        ChooseWay();OpenDetour();
        XElement x=XElement.Load(config),def=x.Element("defaults"),opt=x.Element("options"),gui=x.Element("gui");
        string addr="127.0.0.1:"+AvailablePort();
        api="http://"+addr+"/rest/";token=(string)gui.Element("apikey");
        gui.SetElementValue("address",addr);
        x.Elements("folder").Remove();
        x.Elements("device").Where(e=>(string)e.Attribute("id")!=Id).Remove();
        // A new name on every start lets the other side notice that this process is new.
        NewSession();
        x.Element("device").SetAttributeValue("name",Label);
        foreach(string id in Peers.Keys){
            var device=new XElement(def.Element("device"));
            device.SetAttributeValue("id",id);device.SetAttributeValue("name",Peers[id]);
            device.Elements("address").Remove();
            device.AddFirst(Addresses(id).Select(a=>new XElement("address",a)));
            x.Add(device);
        }
        foreach(var share in Shares()){
            var f=new XElement(def.Element("folder"));
            f.SetAttributeValue("id",share.Id);f.SetAttributeValue("label",share.Label);f.SetAttributeValue("path",share.Path);
            f.SetAttributeValue("type",share.Type);f.SetAttributeValue("rescanIntervalS",share.Rescan);f.SetAttributeValue("fsWatcherDelayS",share.Delay);
            f.SetElementValue("paused",share.Paused?"true":"false");f.SetElementValue("order","smallestFirst");
            f.Elements("device").Remove();
            f.Add(share.Peers.Concat(new[]{Id}).Select(p=>new XElement("device",new XAttribute("id",p))));
            x.AddFirst(f);
        }
        opt.SetElementValue("urAccepted","-1");opt.SetElementValue("autoUpgradeIntervalH","0");
        opt.SetElementValue("maxSendKbps",Limit);opt.SetElementValue("limitBandwidthInLan",Local?"true":"false");
        // This also lets the engine ask STUN servers for its outside address. Without that two home routers never
        // connect directly. The negative timeout ends the search for UPnP and NAT-PMP at once: no router is changed.
        opt.SetElementValue("natEnabled",Local?"false":"true");opt.SetElementValue("natTimeoutSeconds","-1");
        // Keep verified partial files for long pauses as well as network outages.
        if(!Host)opt.SetElementValue("keepTemporariesH",24*30);
        foreach(string field in new[]{"localAnnounceEnabled","globalAnnounceEnabled","relaysEnabled"})opt.SetElementValue(field,Local?"false":"true");
        opt.Elements("listenAddress").Remove();
        if(RelayOnly){
            opt.SetElementValue("localAnnounceEnabled","false");opt.SetElementValue("announceLANAddresses","false");
            opt.Add(new XElement("listenAddress","dynamic+https://relays.syncthing.net/endpoint"));
        }else if(Host&&!Local&&way!=null){
            // Fast direct connections go from one UDP port, so it belongs to the home adapter. Everything else uses the detour.
            int port=Port==0?22000:Port;
            opt.Add(new XElement("listenAddress","tcp://0.0.0.0:"+port),new XElement("listenAddress","quic://"+way+":"+port),
                new XElement("listenAddress","dynamic+https://relays.syncthing.net/endpoint"));
        }else if(Local||Host)opt.Add(new XElement("listenAddress",Local?"tcp://127.0.0.1:"+Port:"default"));
        else{
            // A constant port keeps the addresses known to the administrator valid after a restart.
            if(!Free(listen)){listen=AvailablePort();Save();}
            opt.Add(new XElement("listenAddress","tcp://0.0.0.0:"+listen),new XElement("listenAddress","quic://0.0.0.0:"+listen),
                new XElement("listenAddress","dynamic+https://relays.syncthing.net/endpoint"));
        }
        x.Save(config);
        sessions.Clear();lastEvent=0;Seek(30);
        proc=Execute("serve --no-browser --no-restart --no-upgrade --log-file=transport.log");
        if(leash==null)leash=new Leash();
        leash.Hold(proc);
        for(int i=0;i<100&&Running;i++){
            try{Request("system/ping",timeout:1500);Events();return;}catch(WebException){Thread.Sleep(120);}
        }
        Stop();throw new IOException(L("Не запустилась сеть. Проверь transport.log и ID участников.","The network did not start. Check transport.log and the IDs of the team."));
    }
    string Request(string endpoint,string body=null,string method="POST",int timeout=10000){
        var req=(HttpWebRequest)WebRequest.Create(api+endpoint);req.Proxy=null;
        req.Timeout=timeout;req.ReadWriteTimeout=timeout+500;req.Headers["X-API-Key"]=token;req.ServicePoint.Expect100Continue=false;
        if(body!=null){
            var bytes=Encoding.UTF8.GetBytes(body);
            req.Method=method;req.ContentLength=bytes.Length;
            if(bytes.Length>0){req.ContentType="application/json";using(var output=req.GetRequestStream())output.Write(bytes,0,bytes.Length);}
        }
        using(var response=req.GetResponse())using(var stream=new StreamReader(response.GetResponseStream()))return stream.ReadToEnd();
    }
    Dictionary<string,object> Get(string path){return Json.Deserialize<Dictionary<string,object>>(Request(path));}
    static IEnumerable<Dictionary<string,object>> Items(object list){return ((IEnumerable)list??new object[0]).Cast<Dictionary<string,object>>();}

    // Hands the current list of folders and participants to the running engine without breaking connections.
    void Sync(){
        if(!Running)return;
        var cfg=Get("config");var defaults=(Dictionary<string,object>)cfg["defaults"];
        var folders=Items(cfg["folders"]).ToDictionary(f=>(string)f["id"]);
        var devices=Items(cfg["devices"]).ToDictionary(d=>(string)d["deviceID"]);
        cfg["folders"]=Shares().Select(share=>{
            if(!folders.TryGetValue(share.Id,out var f))f=new Dictionary<string,object>((Dictionary<string,object>)defaults["folder"]);
            f["id"]=share.Id;f["label"]=share.Label;f["path"]=share.Path;f["type"]=share.Type;
            f["paused"]=share.Paused;f["order"]="smallestFirst";f["rescanIntervalS"]=share.Rescan;f["fsWatcherDelayS"]=share.Delay;
            f["devices"]=share.Peers.Concat(new[]{Id}).Select(p=>new Dictionary<string,object>{{"deviceID",p},{"introducedBy",""},{"encryptionPassword",""}}).ToArray();
            return f;
        }).ToArray();
        devices[Id]["name"]=Label;
        cfg["devices"]=new[]{devices[Id]}.Concat(Peers.Select(p=>{
            if(!devices.TryGetValue(p.Key,out var d))d=new Dictionary<string,object>((Dictionary<string,object>)defaults["device"]);
            d["deviceID"]=p.Key;d["name"]=p.Value;d["addresses"]=Addresses(p.Key);d["paused"]=false;
            return d;
        })).ToArray();
        Request("config",Json.Serialize(cfg),"PUT",60000);
    }
    // A player who restarts behind a relay or a VPN may leave a dead connection here. Syncthing keeps it for
    // up to 7.5 minutes and refuses to talk over the new one. The name of the new process gives it away.
    void Events(){
        foreach(var e in Json.Deserialize<Dictionary<string,object>[]>(Request("events?events=DeviceConnected,DeviceDisconnected&timeout=0&since="+lastEvent))){
            lastEvent=Math.Max(lastEvent,Convert.ToInt32(e["id"]));
            var data=(Dictionary<string,object>)e["data"];string peer=(string)data["id"];
            if((string)e["type"]=="DeviceDisconnected"){sessions.Remove(peer);Drops++;knocks++;continue;}
            // The name may also contain a key, only the mark of the process is compared.
            string name=Regex.Match(data.TryGetValue("deviceName",out var value)?(string)value:"","^[^~]*").Value.Trim();
            if(sessions.TryGetValue(peer,out var known)&&known!=name&&Watchdog&&Peers.ContainsKey(peer)){sessions.Remove(peer);Heals++;Redial(peer);}
            else sessions[peer]=name;
        }
    }
    // A player's engine reports the finished part of large files only for the folders that were running when it
    // received our folder list. The download starts later, so send the list again. Reopening one small folder does it.
    void Announce(string peer){
        string small=Badge(Host?peer:Id);
        held.Add(small);
        try{Sync();}finally{held.Remove(small);Sync();}
    }
    void Redial(string peer){
        try{Request("system/pause?device="+peer,"");Thread.Sleep(400);}
        finally{Request("system/resume?device="+peer,"");}
    }
    void NewSession(){session="BigDig "+AppVersion+" #"+Guid.NewGuid().ToString("N").Substring(0,8);}
    // Address change callbacks arrive on a system thread, often several per switch.
    // Only Poll talks to the engine. A fresh session lets the host retire a stale socket.
    long addressChanged;
    internal void NetworkChanged(object sender,EventArgs args){
        if(Host||Branches.Any(b=>b.Download))Interlocked.Exchange(ref addressChanged,DateTime.UtcNow.Ticks);
    }
    bool ReconnectDownload(){
        long changed=Interlocked.Read(ref addressChanged);
        if(changed==0||DateTime.UtcNow.Ticks-changed<TimeSpan.TicksPerSecond*2)return false;
        if(!Branches.Any(b=>b.Active)&&Branches.Any(b=>b.Paused))return false;
        if(Interlocked.CompareExchange(ref addressChanged,0,changed)!=changed||!Branches.Any(b=>b.Active))return false;
        foreach(var b in Branches.Where(b=>b.Active)){b.Tick=0;b.Rate=0;}
        NewSession();Sync();Rediscover();Redial(Publisher);
        Linked=false;Seek(5);
        return true;
    }
    DateTime nextSearch=DateTime.MaxValue, lost=DateTime.UtcNow;
    int searchDelay;
    void Seek(int seconds){searchDelay=seconds;lost=DateTime.UtcNow;nextSearch=lost.AddSeconds(seconds);}
    public TimeSpan Waiting=>Linked?TimeSpan.Zero:DateTime.UtcNow-lost;
    // Syncthing remembers found addresses for five minutes even when nobody answers there. Ask again.
    void Search(){
        searchDelay=Math.Min(Branches.Any(b=>b.Active)?30:300,searchDelay*2);nextSearch=DateTime.UtcNow.AddSeconds(searchDelay);
        if(Local)return;
        Rediscover();
        foreach(string peer in Peers.Keys)Redial(peer);
    }
    void Rediscover(){
        if(Local)return;
        try{Request("config/options","{\"globalAnnounceEnabled\":false}","PATCH",15000);}
        finally{Request("config/options","{\"globalAnnounceEnabled\":true}","PATCH",15000);}
    }
    // Finds the files that were changed on this computer and receives them again.
    public void Repair(Branch b){
        if(!Host&&Running)Repair(b.Folder);
    }
    void Repair(string folder){Request("db/scan?folder="+folder,"",timeout:300000);Request("db/revert?folder="+folder,"");}
    public long Received(){return Convert.ToInt64(Get("system/connections")["total"] is Dictionary<string,object> d?d["inBytesTotal"]:0);}
    bool Status(Branch b){
        var stat=Get("db/status?folder="+b.Folder);
        long total=Convert.ToInt64(stat["globalBytes"]),left=Convert.ToInt64(stat["needBytes"]);
        bool ready=(string)stat["state"]=="idle"&&Convert.ToInt64(stat["needTotalItems"])==0&&Convert.ToInt64(stat["errors"])==0&&total>0;
        // An idle copy of the previous release can appear before the new index.
        // Do not count it as 100% of the requested build.
        if(total>0&&left>0)b.Hint=ProgressText(b,total,left);
        else if(b.Total==0)b.Hint=L("Получаем список файлов…","Getting the list of files…");
        if(Convert.ToInt64(stat["errors"])>0)b.Hint=L("Ошибка синхронизации, см. transport.log","Transfer error, see transport.log");
        return ready;
    }
    public void Stop(){
        if(proc==null)return;
        if(Running){
            try{Request("system/shutdown","");}catch(WebException){}
            if(!proc.WaitForExit(12000))throw new IOException(L("Сеть ещё завершает запись. Повтори через несколько секунд.","The network is still writing files. Try again in a few seconds."));
        }
        proc.Dispose();proc=null;Linked=false;
        detour?.Dispose();detour=null;
    }
    internal int EngineId=>proc.Id; // for the network test
    // For the network test: the process disappears without a goodbye.
    internal void Crash(){leash.Dispose();leash=null;proc.WaitForExit(5000);proc.Dispose();proc=null;}
    public void Dispose(){StopWorkers();Stop();detour?.Dispose();if(leash!=null){leash.Dispose();leash=null;}}
}
// The engine must not outlive a launcher that was closed through the Task Manager. An orphan keeps the
// profile locked, and the next start would fail.
sealed class Leash:IDisposable {
    [StructLayout(LayoutKind.Sequential)]struct Basic {public long A,B;public uint Flags;public UIntPtr C,D;public uint E;public UIntPtr F;public uint G,H;}
    [StructLayout(LayoutKind.Sequential)]struct Limits {public Basic Info;public ulong I1,I2,I3,I4,I5,I6;public UIntPtr M1,M2,M3,M4;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateJobObject(IntPtr security,string name);
    [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(IntPtr job,int kind,ref Limits info,int size);
    [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    IntPtr job=CreateJobObject(IntPtr.Zero,null);
    public Leash(){
        var limits=new Limits();limits.Info.Flags=0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(typeof(Limits)));
    }
    public void Hold(Process process){AssignProcessToJobObject(job,process.Handle);}
    public void Dispose(){if(job!=IntPtr.Zero)CloseHandle(job);job=IntPtr.Zero;}
}
}
