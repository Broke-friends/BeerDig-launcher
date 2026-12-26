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
    public const string AppVersion="0.5.0";
    public readonly bool Host;
    public readonly string Root, Engine;
    public string Id, Pin, Publisher;
    public Action<string> Report = delegate {};
    public volatile Dictionary<string,string> Peers = new Dictionary<string,string>(); // replaced as a whole when the list changes
    public string Invite { get {return Id+"."+Pin;} }
    public const string Manifest = "release.xml";
    string PathIn(string file){return Path.Combine(Root,file);}
    static string Hash(byte[] bytes) {using(var sha=SHA256.Create())return Hex(sha.ComputeHash(bytes));}
    static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","");}
    static string Digest(string f){using(var sha=SHA256.Create())using(var stream=File.OpenRead(f))return Hex(sha.ComputeHash(stream));}
    // Hash in chunks so a single large Unity archive cannot block cancellation.
    static string Digest(string f,CancellationToken stop,string copyTo=null){
        if(!stop.CanBeCanceled){
            if(copyTo==null)return Digest(f);
            File.Copy(f,copyTo);File.SetAttributes(copyTo,FileAttributes.Normal);
            return Digest(copyTo);
        }
        using(var sha=SHA256.Create())
        using(var stream=File.OpenRead(f))
        using(var output=copyTo==null?null:File.Create(copyTo)){
            var buffer=new byte[(int)Math.Min(64*1024,Math.Max(1L,stream.Length))];
            for(int n;(n=stream.Read(buffer,0,buffer.Length))>0;){
                stop.ThrowIfCancellationRequested();
                output?.Write(buffer,0,n);
                sha.TransformBlock(buffer,0,n,null,0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
            return Hex(sha.Hash);
        }
    }
    static RSACryptoServiceProvider Rsa() {
        var csp=new CspParameters{Flags=CspProviderFlags.CreateEphemeralKey};
        return new RSACryptoServiceProvider(2048,csp);
    }
    static string Fingerprint(string key){return Hash(Encoding.UTF8.GetBytes(key));}
    static void Write(string file, string value){
        for(int attempt=0;;attempt++)
            try{
                File.WriteAllText(file+".tmp",value);
                if(File.Exists(file)) File.Replace(file+".tmp",file,null); else File.Move(file+".tmp",file);
                return;
            }catch(Exception e) when(attempt<40&&(e is IOException||e is UnauthorizedAccessException)){Thread.Sleep(50);} // the engine or an antivirus is reading it
    }
    public Station(string root,bool host,string engine) {
        Root=Path.GetFullPath(root);Host=host;Engine=engine;
        Directory.CreateDirectory(Root);
        Master=Current=new Branch(Root,"",MainName);Branches=new[]{Master};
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
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException(L("Недопустимая ссылка в ","Links are not allowed: ")+dir);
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
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException(L("Ссылка в сборке ","The build contains a link: ")+dir);
        foreach(string f in Directory.GetFiles(dir)){
            if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0)throw new IOException(L("Ссылка в сборке ","The build contains a link: ")+f);
            yield return f;
        }
        foreach(string sub in Directory.GetDirectories(dir)){
            string name=Path.GetFileName(sub);
            if(name.IndexOf("BackUpThisFolder",StringComparison.OrdinalIgnoreCase)>=0||name.Contains("DoNotShip")||name.StartsWith(".")||name=="__MACOSX")continue;
            foreach(string f in Walk(sub))yield return f;
        }
    }
    static string Safe(string root,string relative){
        if(string.IsNullOrEmpty(relative)||relative.Split('\\').Any(s=>s==""||s=="."||s==".."||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0||s.EndsWith(".")||s.EndsWith(" ")))throw new IOException(L("Недопустимый путь","Invalid path"));
        return Path.Combine(root,relative);
    }
    static void RequireGame(string dir){
        foreach(var f in new[]{"BigDig.exe","UnityPlayer.dll",@"BigDig_Data\globalgamemanagers"})
            if(!File.Exists(Path.Combine(dir,f)))throw new IOException(L("Нужна папка готовой игры. Отсутствует ","Choose the folder of a finished game. Missing: ")+f);
    }
    public void Publish(string source,string version,string notes,string branch=MainName,CancellationToken stop=default(CancellationToken)){
        if(!Host&&Pending!=null)throw new IOException(L("Дождись завершения отправки или отмени её","Wait for the upload to finish or cancel it first"));
        if(!CanPublish)throw new InvalidOperationException(L("Нет права публикации","You have no right to publish"));
        source=Path.GetFullPath(source).TrimEnd('\\')+"\\";
        if((Root+"\\").StartsWith(source,StringComparison.OrdinalIgnoreCase)||source.StartsWith(Root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException(L("Выбери отдельную папку билда","Choose a separate folder with the build"));
        RequireGame(source);
        if(string.IsNullOrWhiteSpace(version)||version.Length>48)throw new IOException(L("Укажи версию до 48 знаков","Enter a version of up to 48 characters"));
        branch=BranchName(branch);
        if(branch!=MainName&&!Host&&!Branching)throw new IOException(L("У администратора старый лаунчер, он умеет раздавать только ","The administrator has an old launcher that can only share ")+MainName);
        var files=Walk(source).Select(f=>{stop.ThrowIfCancellationRequested();return f;}).ToArray();
        RequireSpace(files.Sum(f=>new FileInfo(f).Length));
        var place=Host?FindOrCreate(branch):null;
        string target=Host?place.Cache:Upload(Grant);
        string next=target+".next";
        Clean(next);Directory.CreateDirectory(Path.Combine(next,".stfolder"));
        var doc=new XElement("release",new XAttribute("version",version),new XAttribute("revision",Host?NextRevision(place):DateTime.UtcNow.Ticks),new XElement("notes",notes));
        try{
            int i=0;
            foreach(string file in files){
                stop.ThrowIfCancellationRequested();
                string rel=file.Substring(source.Length);
                if(rel==PassFile)continue;
                if(rel==Manifest||rel==UploadManifest||rel.StartsWith("."))throw new IOException(L("Лишний файл ","Unexpected file ")+rel);
                string dest=Safe(next,rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                Report(L("Подготовка   ","Preparing   ")+(++i)+" / "+files.Length+"   "+Path.GetFileName(file));
                string hash=Digest(file,stop,dest);
                doc.Add(new XElement("file",new XAttribute("name",rel),new XAttribute("bytes",new FileInfo(dest).Length),new XAttribute("hash",hash)));
            }
            stop.ThrowIfCancellationRequested();
            if(Host){Release(place,doc);return;}
            if(CanCancelUpload)doc.Add(new XAttribute("handoff",1));
            doc.Add(new XAttribute("grant",Grant),new XAttribute("submission",Guid.NewGuid().ToString("N")));
            if(branch!=MainName)doc.Add(new XAttribute("branch",branch));
            doc.Save(Parked(next));
            stop.ThrowIfCancellationRequested();
            Replace(target);scan=null;
            AnnounceUpload();
            // The folder swap can finish after the user clicked Cancel.
            if(stop.IsCancellationRequested&&outgoing?.Managed==true){
                CancelUpload(outgoing);
                stop.ThrowIfCancellationRequested();
            }
        }catch(OperationCanceledException){Clean(next);throw;}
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
        if(new FileInfo(path).Length>16777216)throw new IOException(L("Слишком большой манифест","The file list is too large"));
        return Open(XElement.Load(path));
    }
    // Returns the contents only if they are signed by the administrator of this team.
    XElement Open(XElement signed){
        string key=(string)signed.Element("public");
        if(Fingerprint(key)!=Pin)throw new IOException(L("Другой издатель. Проверь код приглашения.","Another publisher. Check the invitation."));
        var data=Convert.FromBase64String((string)signed.Element("data"));
        using(var rsa=Rsa()){
            rsa.FromXmlString(key);
            if(!rsa.VerifyData(data,"SHA256",Convert.FromBase64String((string)signed.Element("signature"))))throw new IOException(L("Подпись сборки неверна","The signature of the build is wrong"));
        }
        var doc=XElement.Parse(Encoding.UTF8.GetString(data));
        return doc;
    }
    public void Apply()=>Apply(Current);
    public void Apply(Branch b,CancellationToken stop=default(CancellationToken)){
        try{InstallFiles(b,stop);}
        catch(OperationCanceledException){DiscardInstall(b);throw;}
    }
    void InstallFiles(Branch b,CancellationToken stop){
        // The received files must not change while they are being checked.
        var plan=b.UsePatch?b.Delta?.Plan:null;
        if(b.UsePatch&&plan==null)throw new IOException(L("Дождись сравнения файлов","Wait for the file comparison"));
        if(!Host)SetDownload(b,false);
        stop.ThrowIfCancellationRequested();
        RequireClosedGame(b);
        if(plan!=null){
            try{Assemble(b,plan,stop);}
            catch(OperationCanceledException){throw;}
            catch(IOException){ForgetPlan(b);throw;}
        }
        XElement doc=Build(b,b.Cache),previous=Build(b,b.Game);
        if(doc==null)throw new IOException(L("Сборка ещё не получена","The build has not been received yet"));
        if(previous!=null&&(long)previous.Attribute("revision")>(long)doc.Attribute("revision"))throw new IOException(L("Получена устаревшая версия","An older version was received"));
        string next=b.Game+".next";Clean(next);Directory.CreateDirectory(next);
        int i=0;var files=doc.Elements("file").ToArray();
        foreach(var f in files){
            stop.ThrowIfCancellationRequested();
            var rel=(string)f.Attribute("name");
            var dest=Safe(next,rel);
            var input=Safe(b.Cache,rel);
            Report(L("Проверка   ","Checking   ")+(++i)+" / "+files.Length+"   "+Path.GetFileName(dest));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            if(File.Exists(input)){
                var actual=CreateHardLink(dest,input,IntPtr.Zero)?Digest(dest,stop):Digest(input,stop,dest);
                if(actual==(string)f.Attribute("hash"))continue;
            }
            stop.ThrowIfCancellationRequested();
            Clean(next);
            if(Host)throw new IOException(L("Файл ","File ")+rel+L(" повреждён. Опубликуй сборку ещё раз."," is damaged. Publish the build again."));
            if(plan!=null){
                // Local data may have changed after the comparison. Discard
                // the invalid plan instead of repeatedly applying the same bytes.
                File.Delete(input);ForgetPlan(b);SweepPackets();
                throw new IOException(L("Проверка не пройдена. Повтори обновление после сравнения файлов.","Verification failed. Retry after comparing files again."));
            }
            // Remove only the bad file. The engine notices that and receives it again.
            File.Delete(input);SetDownload(b,true);Repair(b);
            throw new IOException(L("Файл ","File ")+rel+L(" повреждён, скачиваем его заново"," is damaged, downloading it again"));
        }
        RequireGame(next);
        File.Copy(Path.Combine(b.Cache,Manifest),Path.Combine(next,Manifest));
        stop.ThrowIfCancellationRequested();
        Swap(b.Game);b.Installed=doc;b.Pass="";HandOut();
        if(!Host){ForgetPlan(b);SweepPackets();}
        Inspect();Survey(null);
    }
    static bool IsInstalledGame(Process process,Branch b){
        try{return process.MainModule.FileName.StartsWith(b.Game+"\\",StringComparison.OrdinalIgnoreCase);}
        catch(Exception e) when(e is System.ComponentModel.Win32Exception||e is InvalidOperationException){return true;}
    }
}
}
