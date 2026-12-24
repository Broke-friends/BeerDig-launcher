using System;
using System.IO;
using System.Linq;
using System.Threading;
namespace BigDig {
class Check {
    static void CheckThat(bool b,string text){if(!b)throw new Exception(text);Console.WriteLine("OK "+text);}
    static void WaitFor(Func<bool> done,string name){
        for(int i=0;i<180;i++){if(done()){Console.WriteLine("OK "+name);return;}Thread.Sleep(400);}
        throw new Exception("Timeout "+name);
    }
    static string Pump(Station p){
        string cmd=p.Poll();
        if(cmd=="reload"){p.Stop();p.Start();}
        return cmd;
    }
    static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args){
        string engine=Path.GetFullPath(args[0]); string dir=Guid.NewGuid().ToString("N");Directory.CreateDirectory(dir);Directory.SetCurrentDirectory(dir);Console.WriteLine(dir);
        using(var owner=new Station("a",true,engine){Local=true,Port=34311})
        using(var tester=new Station("b",false,engine){Local=true,Port=34312})
        using(var editor=new Station("c",false,engine){Local=true,Port=34313}){
            Directory.CreateDirectory(@"src\BigDig_Data");
            File.WriteAllText(@"src\BigDig.exe","dummy");File.WriteAllText(@"src\BigDig_Data\globalgamemanagers","dummy");
            var bytes=new byte[32*1024*1024];new Random(345).NextBytes(bytes);
            File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);
            foreach(var peer in new[]{tester,editor}){
                owner.Member(peer.Id,"Guest",false);owner.Loopback[peer.Id]=peer.Port;peer.Connect(owner.Invite);peer.Loopback[owner.Id]=owner.Port;
            }
            owner.Member(editor.Id,"Builder",true);
            owner.Publish("src","1","notes");owner.Start();tester.Start();editor.Start();
            WaitFor(()=>{Pump(tester);Pump(editor);return Station.Version(tester.Offer)=="1"&&editor.CanPublish&&editor.Name=="Builder";},"signed profiles and offer");
            CheckThat(!tester.CanPublish&&!File.Exists(Path.Combine(tester.Cache,"BigDig.exe")),"no game transfer before install");
            tester.Stop();try{tester.Publish("src","BAD","");throw new Exception("wrong role");}catch(InvalidOperationException){}
            tester.SetDownload(true);tester.Start();WaitFor(()=>Pump(tester)=="apply","first install");tester.Stop();tester.Apply();tester.SetDownload(false);tester.Start();
            bytes[8000000]++;File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);
            editor.Stop();editor.Publish("src","2","remote update");editor.Start();
            WaitFor(()=>owner.Poll()==editor.Id,"authorized upload");owner.Stop();owner.AcceptUpload(editor.Id);owner.Start();
            WaitFor(()=>{Pump(tester);Pump(editor);return Station.Version(tester.Offer)=="2"&&editor.Pending==null;},"publication and receipt");
            tester.Stop();tester.SetDownload(true);tester.Start();WaitFor(()=>Pump(tester)=="apply","update");Console.WriteLine("bytes received "+tester.Received());
            tester.Stop();tester.Apply();CheckThat(bytes.SequenceEqual(File.ReadAllBytes(@"b\Game\UnityPlayer.dll")),"installed bytes");
            File.WriteAllText(@"b\Transfer\BigDig.exe","corrupt");
            try{tester.Apply();throw new Exception("accepted tamper");}catch(IOException){}
            CheckThat(File.ReadAllText(@"b\Game\BigDig.exe")=="dummy","tamper rejection");
            owner.Stop();owner.Member(editor.Id,"Guest 2",false);owner.Start();
            WaitFor(()=>{Pump(editor);return !editor.CanPublish&&editor.Name=="Guest 2";},"rename and revoke");
            owner.Stop();try{owner.AcceptUpload(editor.Id);throw new Exception("revocation failed");}catch(InvalidOperationException){}
            owner.Member(tester.Id,"",false,true);
            CheckThat(!owner.Peers.ContainsKey(tester.Id),"remove");
            editor.Stop();
            using(var check=new Station("a",true,engine)){
                CheckThat(check.Id==owner.Id&&check.Peers.Count==1&&!check.IsEditor(editor.Id),"owner ID and saved roles after restart");
            }
            using(var check=new Station("c",false,engine)){
                CheckThat(check.Id==editor.Id&&check.Name=="Guest 2"&&!check.CanPublish,"tester ID and role after restart");
            }
        }
    }
}
}