using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace BigDig {
sealed partial class Station {
    const string Folder="bigdig-test";
    string home, config, api, token;
    Process proc;
    public bool Running {get {return proc!=null&&!proc.HasExited;}}
    public bool Local=false;
    public int Port=0, Limit;
    public Dictionary<string,int> Loopback = new Dictionary<string,int>();
    static int AvailablePort(){
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();return port;
    }
    Process Execute(string verb){
        var info=new ProcessStartInfo(Engine,verb+" --home=\""+home+"\""){
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true};
        info.EnvironmentVariables["STNOUPGRADE"]="1";
        return Process.Start(info);
    }
    void InitNetwork(){
        if(Digest(Engine)!="E844A794EB7698DD2B9E315117CB3BDF90F79BDD8126BADB77D6DD0E1A047CE8")throw new IOException("Повреждён Syncthing 2.2.0");
        home=PathIn("Transport");config=Path.Combine(home,"config.xml");
        if(!File.Exists(config)){
            using(var p=Execute("generate")){if(!p.WaitForExit(20000)||p.ExitCode!=0)throw new IOException("Не удалось создать ID");}
        }
        // The XML device list may be sorted by Syncthing on shutdown.
        var query=new ProcessStartInfo(Engine,"device-id --home=\""+home+"\""){
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using(var p=Process.Start(query)){
            var id=p.StandardOutput.ReadToEnd().Trim();
            if(!p.WaitForExit(15000)||p.ExitCode!=0)throw new IOException("Не удалось прочитать ID устройства.");
            Id=RequireId(id);
        }
        if(File.Exists(PathIn("settings.xml"))){
            var x=XElement.Load(PathIn("settings.xml"));
            if(!Host){Pin=(string)x.Attribute("pin");Publisher=(string)x.Attribute("host");}
            Limit=(int)x.Attribute("limit");
            foreach(var p in x.Elements("peer")){
                string id=(string)p.Attribute("id");
                if(!Host&&id!=Publisher)continue;
                Peers.Add(id,p.Value);
                string grant=(string)p.Attribute("grant");
                if(Host&&Guid.TryParseExact(grant,"N",out _)){
                    grants[id]=grant;receipts[id]=(string)p.Attribute("receipt")??"";
                }
            }
        }
        Download=!Host&&File.Exists(PathIn("downloading"));
        LoadBadge();
    }
    public void Start(){
        if(Running)return;
        if(Host)WriteProfiles();
        if(Peers.Count==0)return;
        XElement x=XElement.Load(config),def=x.Element("defaults"),opt=x.Element("options"),gui=x.Element("gui");
        string addr="127.0.0.1:"+AvailablePort();
        api="http://"+addr+"/rest/";token=(string)gui.Element("apikey");
        gui.SetElementValue("address",addr);
        x.Elements("folder").Remove();
        x.Elements("device").Where(e=>(string)e.Attribute("id")!=Id).Remove();
        var folder=new XElement(def.Element("folder"));
        folder.SetAttributeValue("id",Folder);folder.SetAttributeValue("path",Cache);
        folder.SetAttributeValue("type",Host?"sendonly":"receiveonly");
        folder.SetAttributeValue("label","BigDig");folder.SetAttributeValue("rescanIntervalS","300");
        folder.SetAttributeValue("fsWatcherDelayS","2");
        folder.Elements("device").Remove();
        foreach(string id in Peers.Keys.Concat(new[]{Id})){
            folder.Add(new XElement("device",new XAttribute("id",id)));
            if(id==Id)continue;
            var device=new XElement(def.Element("device"));
            device.SetAttributeValue("id",id);device.SetAttributeValue("name",Peers[id]);
            device.SetElementValue("address",Local?"tcp://127.0.0.1:"+Loopback[id]:"dynamic");
            if(!Local&&!Host)device.Add(new XElement("address","tcp://127.0.0.1:22000"));
            x.Add(device);
        }
        x.AddFirst(folder);
        AddShares(x,def,folder);
        opt.SetElementValue("urAccepted","-1");opt.SetElementValue("autoUpgradeIntervalH","0");
        opt.SetElementValue("maxSendKbps",Limit);
        opt.SetElementValue("natEnabled","false");
        foreach(string field in new[]{"localAnnounceEnabled","globalAnnounceEnabled","relaysEnabled"})opt.SetElementValue(field,Local?"false":"true");
        opt.Elements("listenAddress").Remove();
        if(Local||Host)opt.Add(new XElement("listenAddress",Local?"tcp://127.0.0.1:"+Port:"default"));
        else{
            opt.Add(new XElement("listenAddress","tcp://0.0.0.0:0"),new XElement("listenAddress","quic://0.0.0.0:0"),
                new XElement("listenAddress","dynamic+https://relays.syncthing.net/endpoint"));
        }
        x.Save(config);
        proc=Execute("serve --no-browser --no-restart --no-upgrade --log-file=transport.log");
        for(int i=0;i<100&&Running;i++){
            try{Request("system/ping");return;}catch(WebException){Thread.Sleep(120);}
        }
        Stop();throw new IOException("Не запустилась сеть. Проверь transport.log и ID участников.");
    }
    string Request(string endpoint,bool post=false){
        var req=(HttpWebRequest)WebRequest.Create(api+endpoint);req.Proxy=null;
        req.Timeout=1500;req.ReadWriteTimeout=2000;req.Headers["X-API-Key"]=token;
        if(post){req.Method="POST";req.ContentLength=0;}
        using(var response=req.GetResponse())using(var stream=new StreamReader(response.GetResponseStream()))return stream.ReadToEnd();
    }
    Dictionary<string,object> Get(string path){return new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Request(path));}
    public void Repair(){if(!Host&&Running)Request("db/revert?folder="+Folder,true);}
    public long Received(){return Convert.ToInt64(Get("system/connections")["total"] is Dictionary<string,object> d?d["inBytesTotal"]:0);}
    public bool Status(out string message,out double percent){
        var stat=Get("db/status?folder="+Folder);
        long total=Convert.ToInt64(stat["globalBytes"]),left=Convert.ToInt64(stat["needBytes"]);
        bool ready=(string)stat["state"]=="idle"&&Convert.ToInt64(stat["needTotalItems"])==0&&Convert.ToInt64(stat["errors"])==0&&total>0;
        percent=total==0?0:100*(1-(double)left/total);
        var connections=(Dictionary<string,object>)Get("system/connections")["connections"];
        var lines=new List<string>();
        foreach(var p in Peers){
            object obj;
            bool online=connections.TryGetValue(p.Key,out obj)&&(bool)((Dictionary<string,object>)obj)["connected"];
            string s=online?"в сети":"нет связи";
            if(online&&Host)s=Convert.ToDouble(Get("db/completion?folder="+Folder+"&device="+p.Key)["completion"]).ToString("0.#")+"%";
            lines.Add(p.Value+"   "+s);
        }
        message=string.Join(Environment.NewLine,lines);
        if(!Host)message=string.Format("{0:0.#}%   ·   осталось {1:0.0} МБ",percent,left/1048576d);
        if(Convert.ToInt64(stat["errors"])>0)message="Ошибка синхронизации, см. transport.log";
        return ready;
    }
    public void Stop(){
        if(proc==null)return;
        if(Running){
            try{Request("system/shutdown",true);}catch(WebException){}
            if(!proc.WaitForExit(12000))throw new IOException("Сеть ещё завершает запись. Повтори через несколько секунд.");
        }
        proc.Dispose();proc=null;
    }
    public void Dispose(){Stop();}
}
}