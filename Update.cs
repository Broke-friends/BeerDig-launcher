using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BigDig {
// New versions are published on GitHub. Every launcher asks for the latest release and offers to replace itself.
sealed partial class Station {
    // The tests replace these fields.
    public string App=AppVersion, Program=Application.ExecutablePath;
    public string Latest="https://api.github.com/repos/Broke-friends/BeerDig-launcher/releases/latest";
    public string Downloads="https://github.com/Broke-friends/BeerDig-launcher/releases/download/";
    public string Update { get; private set; }=""; // a newer version, or an empty string
    const string Archive="BigDigLauncher.zip";
    string source="",checksum="";
    static System.Version Number(string text)=>System.Version.TryParse(text,out var v)?new System.Version(v.Major,v.Minor,Math.Max(0,v.Build)):new System.Version(0,0,0);
    public static bool Older(string version,string than)=>!string.IsNullOrEmpty(version)&&Number(version)<Number(than);
    static HttpWebRequest Web(string address){
        // Without this line .NET may choose an old protocol that GitHub does not accept.
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(address);
        request.UserAgent="BigDigLauncher";request.Timeout=request.ReadWriteTimeout=15000;
        return request;
    }
    // False means that GitHub did not answer. The launcher works without it, so the caller only tries again later.
    public bool CheckUpdate(){
        try{
            Dictionary<string,object> release;
            var request=Web(Latest);request.Accept="application/vnd.github+json";
            using(var response=request.GetResponse())using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8))
                release=Json.Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
            string version=((string)release["tag_name"]).TrimStart('v'),address="",digest="";
            foreach(var file in Items(release["assets"]))if((string)file["name"]==Archive){
                address=(string)file["browser_download_url"];digest=file.TryGetValue("digest",out var value)?value as string??"":"";
            }
            bool offer=Number(version)>Number(App)&&address.StartsWith(Downloads,StringComparison.Ordinal)&&digest.StartsWith("sha256:");
            source=address;checksum=offer?digest.Substring(7).ToUpperInvariant():"";
            Update=offer?Number(version).ToString():"";
            return true;
        }catch(Exception e) when(e is WebException||e is IOException||e is ArgumentException||e is InvalidOperationException||e is KeyNotFoundException||e is InvalidCastException||e is NullReferenceException){return false;}
    }
    public void InstallUpdate(){
        if(Update=="")throw new IOException(L("Новой версии лаунчера нет","There is no new launcher version"));
        string zip=PathIn(Archive),next=Program+".new",readme=null;
        try{
            using(var response=Web(source).GetResponse())using(var input=response.GetResponseStream())using(var output=File.Create(zip)){
                var buffer=new byte[81920];long done=0,shown=-1;int count;
                while((count=input.Read(buffer,0,buffer.Length))>0){
                    output.Write(buffer,0,count);done+=count;
                    long percent=response.ContentLength>0?100*done/response.ContentLength:0;
                    if(percent!=shown)Report(L("Скачиваем лаунчер ","Downloading launcher ")+Update+"   "+(shown=percent)+"%");
                }
            }
            if(Digest(zip)!=checksum)throw new IOException(L("Лаунчер скачался с ошибкой. Попробуй ещё раз.","The launcher was not downloaded correctly. Try again."));
            using(var files=ZipFile.OpenRead(zip)){
                const string folder="BigDigLauncher/";
                var exe=files.GetEntry(folder+"BigDigLauncher.exe");var engine=files.GetEntry(folder+"Engine/syncthing.exe");var guide=files.GetEntry(folder+"README.txt");
                if(exe==null||engine==null)throw new IOException(L("В архиве нет лаунчера BigDig","The archive has no BigDig launcher"));
                using(var sha=SHA256.Create())using(var stream=engine.Open())
                    if(Hex(sha.ComputeHash(stream))!=EngineHash)throw new IOException(L("Эту версию нужно поставить вручную: закрой лаунчер и распакуй архив с GitHub поверх его папки.","Install this version by hand: close the launcher and unpack the archive from GitHub over its folder."));
                exe.ExtractToFile(next,true);
                if(guide!=null)using(var reader=new StreamReader(guide.Open()))readme=reader.ReadToEnd();
            }
            var name=AssemblyName.GetAssemblyName(next);
            if(name.Name!="BigDigLauncher"||name.Version.ToString(3)!=Update)throw new IOException(L("В архиве другая версия лаунчера","The archive has another launcher version"));
            Exchange();
        }catch(BadImageFormatException){throw new IOException(L("В архиве нет лаунчера BigDig","The archive has no BigDig launcher"));}
        finally{File.Delete(zip);File.Delete(next);}
        if(readme!=null)try{File.WriteAllText(Path.Combine(Path.GetDirectoryName(Program),"README.txt"),readme,new UTF8Encoding(true));}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    // Windows does not let a running program be deleted, but it can be renamed.
    void Exchange(){
        File.Delete(Program+".old");
        File.Move(Program,Program+".old");
        for(int attempt=0;;attempt++){
            // An antivirus may be reading the new file.
            try{File.Move(Program+".new",Program);return;}
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){
                if(attempt<20){Thread.Sleep(250);continue;}
                File.Move(Program+".old",Program);throw;
            }
        }
    }
    public void UndoUpdate(){
        File.Delete(Program);File.Move(Program+".old",Program);
    }
}
}
