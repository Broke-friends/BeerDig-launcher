using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Xml.Linq;

[assembly:AssemblyTitle("BigDig")]
[assembly:AssemblyVersion(BigDig.Station.AppVersion)]
[assembly:AssemblyFileVersion(BigDig.Station.AppVersion)]

namespace BigDig {
sealed partial class Station : IDisposable {
    public const string AppVersion="0.3.2";
    public readonly bool Host;
    public readonly string Root, Engine, Cache, Game;
    public string Id, Pin, Publisher;
    public Action<string> Report = delegate {};
    public readonly Dictionary<string,string> Peers = new Dictionary<string,string>();
    public string Invite { get {return Id+"."+Pin;} }
    const string Manifest = "release.xml";
    string PathIn(string file){return Path.Combine(Root,file);}
    static string Hash(byte[] bytes) {using(var sha=SHA256.Create())return Hex(sha.ComputeHash(bytes));}
    static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","");}
    static string Digest(string f){using(var sha=SHA256.Create())using(var stream=File.OpenRead(f))return Hex(sha.ComputeHash(stream));}
    static RSACryptoServiceProvider Rsa() {
        var csp=new CspParameters{Flags=CspProviderFlags.CreateEphemeralKey};
        return new RSACryptoServiceProvider(2048,csp);
    }
    static string Fingerprint(string key){return Hash(Encoding.UTF8.GetBytes(key));}
    static void Write(string file, string value){
        File.WriteAllText(file+".tmp",value);
        if(File.Exists(file)) File.Replace(file+".tmp",file,null); else File.Move(file+".tmp",file);
    }
    public Station(string root,bool host,string engine) {
        Root=Path.GetFullPath(root);Host=host;Engine=engine;
        Cache=PathIn("Transfer"); Game=PathIn("Game");
        Directory.CreateDirectory(Root);
        Recover(Cache);Recover(Game);
        Directory.CreateDirectory(Path.Combine(Cache,".stfolder"));
        if(host){
            string key=PathIn("private.xml");
            using(var rsa=Rsa()){
                if(!File.Exists(key)) Write(key,rsa.ToXmlString(true));
                rsa.FromXmlString(File.ReadAllText(key)); Pin=Fingerprint(rsa.ToXmlString(false));
            }
        }
        InitNetwork();
    }
    static void Recover(string target){
        if(!Directory.Exists(target)&&Directory.Exists(target+".old"))Directory.Move(target+".old",target);
    }
    static void Clean(string dir){
        if(!Directory.Exists(dir))return;
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("Недопустимая ссылка в "+dir);
        foreach(string sub in Directory.GetDirectories(dir))Clean(sub);
        foreach(string file in Directory.GetFiles(dir))File.Delete(file);
        Directory.Delete(dir);
    }
    static void Swap(string target){
        string old=target+".old";
        Clean(old);
        if(Directory.Exists(target))Directory.Move(target,old);
        try{Directory.Move(target+".next",target);}
        catch{Recover(target);throw;}
        try{Clean(old);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    // Swaps a shared folder while the participants stay connected. Only this folder is paused for a moment.
    void Replace(string target){
        held.Add(target);
        try{
            Sync();
            for(int attempt=0;;attempt++){
                // The engine may still be closing the last file it was sending.
                try{Swap(target);break;}
                catch(Exception e) when(attempt<40&&(e is IOException||e is UnauthorizedAccessException)){Thread.Sleep(250);}
            }
        }finally{held.Remove(target);Sync();}
    }
    static IEnumerable<string> Walk(string dir){
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("Ссылка в сборке "+dir);
        foreach(string f in Directory.GetFiles(dir)){
            if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0)throw new IOException("Ссылка в сборке "+f);
            yield return f;
        }
        foreach(string sub in Directory.GetDirectories(dir)){
            string name=Path.GetFileName(sub);
            if(name.IndexOf("BackUpThisFolder",StringComparison.OrdinalIgnoreCase)>=0||name.Contains("DoNotShip")||name.StartsWith(".")||name=="__MACOSX")continue;
            foreach(string f in Walk(sub))yield return f;
        }
    }
    static string Safe(string root,string relative){
        if(string.IsNullOrEmpty(relative)||relative.Split('\\').Any(s=>s==""||s=="."||s==".."||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0||s.EndsWith(".")||s.EndsWith(" ")))throw new IOException("Недопустимый путь");
        return Path.Combine(root,relative);
    }
    static void RequireGame(string dir){
        foreach(var f in new[]{"BigDig.exe","UnityPlayer.dll",@"BigDig_Data\globalgamemanagers"})
            if(!File.Exists(Path.Combine(dir,f)))throw new IOException("Нужна папка готовой игры. Отсутствует "+f);
    }
    public void Publish(string source,string version,string notes){
        if(!CanPublish)throw new InvalidOperationException("Нет права публикации");
        source=Path.GetFullPath(source).TrimEnd('\\')+"\\";
        if((Root+"\\").StartsWith(source,StringComparison.OrdinalIgnoreCase)||source.StartsWith(Root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Выбери отдельную папку билда");
        RequireGame(source);
        if(string.IsNullOrWhiteSpace(version)||version.Length>48)throw new IOException("Укажи версию до 48 знаков");
        var files=Walk(source).ToArray();
        string target=Host?Cache:Upload(Grant);
        string next=target+".next";
        Clean(next);Directory.CreateDirectory(Path.Combine(next,".stfolder"));
        var doc=new XElement("release",new XAttribute("version",version),new XAttribute("revision",Host?NextRevision():DateTime.UtcNow.Ticks),new XElement("notes",notes));
        int i=0;
        foreach(string file in files){
            string rel=file.Substring(source.Length);
            if(rel==Manifest||rel==UploadManifest||rel.StartsWith("."))throw new IOException("Лишний файл "+rel);
            string dest=Safe(next,rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            Report("Подготовка   "+(++i)+" / "+files.Length+"   "+Path.GetFileName(file));
            File.Copy(file,dest);
            File.SetAttributes(dest,FileAttributes.Normal);
            doc.Add(new XElement("file",new XAttribute("name",rel),new XAttribute("bytes",new FileInfo(dest).Length),new XAttribute("hash",Digest(dest))));
        }
        if(Host)Sign(doc).Save(Path.Combine(next,Manifest));
        else{
            doc.Add(new XAttribute("grant",Grant),new XAttribute("submission",Guid.NewGuid().ToString("N")));
            doc.Save(Path.Combine(next,UploadManifest));
        }
        Replace(target);
        if(Host)WriteProfiles();
    }
    XElement Sign(XElement doc){
        using(var rsa=Rsa()){
            rsa.FromXmlString(File.ReadAllText(PathIn("private.xml")));
            byte[] data=Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
            var signed=new XElement("package",new XElement("public",rsa.ToXmlString(false)),new XElement("data",Convert.ToBase64String(data)),new XElement("signature",Convert.ToBase64String(rsa.SignData(data,"SHA256"))));
            return signed;
        }

    }
    public XElement Read(string dir){
        string path=Path.Combine(dir,Manifest);
        if(!File.Exists(path))return null;
        if(new FileInfo(path).Length>16777216)throw new IOException("Слишком большой манифест");
        var signed=XElement.Load(path);
        string key=(string)signed.Element("public");
        if(Fingerprint(key)!=Pin)throw new IOException("Другой издатель. Проверь код приглашения.");
        var data=Convert.FromBase64String((string)signed.Element("data"));
        using(var rsa=Rsa()){
            rsa.FromXmlString(key);
            if(!rsa.VerifyData(data,"SHA256",Convert.FromBase64String((string)signed.Element("signature"))))throw new IOException("Подпись сборки неверна");
        }
        var doc=XElement.Parse(Encoding.UTF8.GetString(data));
        if((dir==Cache||dir==Game)&&doc.Name!="release")throw new IOException("Неверный тип пакета");
        return doc;
    }
    public void Apply(){
        // The received files must not change while they are being copied.
        if(!Host)SetDownload(false);
        if(Process.GetProcessesByName("BigDig").Any(IsInstalledGame))throw new IOException("Закрой BigDig перед установкой");
        XElement doc=Read(Cache),previous=Read(Game);
        if(doc==null)throw new IOException("Сборка ещё не получена");
        if(previous!=null&&(long)previous.Attribute("revision")>(long)doc.Attribute("revision"))throw new IOException("Получена устаревшая версия");
        string next=Game+".next";Clean(next);Directory.CreateDirectory(next);
        int i=0;var files=doc.Elements("file").ToArray();
        foreach(var f in files){
            var rel=(string)f.Attribute("name");
            var dest=Safe(next,rel);
            var input=Safe(Cache,rel);
            Report("Проверка   "+(++i)+" / "+files.Length+"   "+Path.GetFileName(dest));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(input,dest);
            if(Digest(dest)!=(string)f.Attribute("hash"))throw new IOException("Ошибка проверки "+rel+". Дождись синхронизации.");
        }
        RequireGame(next);
        File.Copy(Path.Combine(Cache,Manifest),Path.Combine(next,Manifest));
        Swap(Game);
        Inspect();Survey(null);
    }
    bool IsInstalledGame(Process process){
        try{return process.MainModule.FileName.StartsWith(Game+"\\",StringComparison.OrdinalIgnoreCase);}
        catch(Exception e) when(e is System.ComponentModel.Win32Exception||e is InvalidOperationException){return true;}
    }
}
}
