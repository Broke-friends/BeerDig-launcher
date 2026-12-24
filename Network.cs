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
        Id=(string)XElement.Load(config).Element("device").Attribute("id");
        if(File.Exists(PathIn("settings.xml"))){
            var x=XElement.Load(PathIn("settings.xml"));
            if(!Host){Pin=(string)x.Attribute("pin");Publisher=(string)x.Attribute("host");}
            Limit=(int)x.Attribute("limit");
            foreach(var p in x.Elements("peer"))Peers.Add((string)p.Attribute("id"),p.Value);
        }
    }
    public void Save(){
        new XElement("settings",new XAttribute("pin",Pin??""),new XAttribute("host",Publisher??""),new XAttribute("limit",Limit),
            Peers.Select(p=>new XElement("peer",new XAttribute("id",p.Key),p.Value))).Save(PathIn("settings.xml"));
    }
    public void Pair(string code,string name){
        var parts=code.Trim().ToUpperInvariant().Split('.');
        string id=parts[0];
        if(!Regex.IsMatch(id,@"^[A-Z2-7]{7}(-[A-Z2-7]{7}){7}$")||id==Id)throw new IOException("Нужен ID другого устройства");
        if(!Host&&parts.Length==2){
            if(!Regex.IsMatch(parts[1],"^[0-9A-F]{64}$"))throw new IOException("Неверное приглашение");
            if(!string.IsNullOrEmpty(Pin)&&(Pin!=parts[1]||Publisher!=id))throw new IOException("Издатель уже назначен");
            Pin=parts[1];Publisher=id;name="BigDig";
        }else if(parts.Length!=1||(!Host&&string.IsNullOrEmpty(Publisher)))throw new IOException("Вставь код издателя целиком");
        Peers[id]=string.IsNullOrWhiteSpace(name)?id.Substring(0,7):name.Trim();Save();
    }
    public void Start(){
        if(Running||Peers.Count==0)return;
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
            x.Add(device);
        }
        x.AddFirst(folder);
        opt.SetElementValue("urAccepted","-1");opt.SetElementValue("autoUpgradeIntervalH","0");
        opt.SetElementValue("maxSendKbps",Limit);
        opt.SetElementValue("natEnabled","false");
        foreach(string field in new[]{"localAnnounceEnabled","globalAnnounceEnabled","relaysEnabled"})opt.SetElementValue(field,Local?"false":"true");
        opt.Elements("listenAddress").Remove();
        opt.Add(new XElement("listenAddress",Local?"tcp://127.0.0.1:"+Port:"default"));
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
        if(!Host)message=string.Format("{0:0.#}%   ·   осталось {1:0.0} МБ    {2}    ",percent,left/1048576d,stat["state"])+message;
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