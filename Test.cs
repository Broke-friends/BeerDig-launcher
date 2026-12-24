using System;
using System.IO;
using System.Threading;
using System.Linq;
namespace BigDig {
class Check {
 static void Wait(Station s,string v){
   for(int i=0;i<120;i++){
    Thread.Sleep(500);string msg;double progress;
    if(s.Status(out msg,out progress)&&s.Read(s.Cache)?.Attribute("version").Value==v)return;
    if(i%12==1)Console.WriteLine(msg);
   }
   throw new Exception("Timeout "+v);
 }
 static void Main(string[] args){
   try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
 }
 static void Run(string[] args){
  string engine=Path.GetFullPath(args[0]); string dir=Guid.NewGuid().ToString("N");Directory.CreateDirectory(dir);Directory.SetCurrentDirectory(dir);
  Console.WriteLine(dir);
  using(var a=new Station("a",true,engine){Local=true,Port=34201})
  using(var b=new Station("b",false,engine){Local=true,Port=34202})
  using(var c=new Station("c",false,engine){Local=true,Port=34203}){
    Directory.CreateDirectory(@"src\BigDig_Data");
    File.WriteAllText(@"src\BigDig.exe","dummy");File.WriteAllText(@"src\BigDig_Data\globalgamemanagers","dummy");
    var bytes=new byte[32*1024*1024];new Random(345).NextBytes(bytes);
    File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);
    foreach(var peer in new[]{b,c}){a.Pair(peer.Id,"tester");a.Loopback[peer.Id]=peer.Port;peer.Pair(a.Invite,"");peer.Loopback[a.Id]=a.Port;}
    a.Publish("src","1","hello");a.Start();b.Start();c.Start();
    Wait(b,"1");Wait(c,"1");Console.WriteLine("2 clients initial download OK");
    b.Stop();b.Apply();b.Start();a.Stop();
    long before=b.Received();
    bytes[8000000]++;File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);a.Publish("src","2","patch");a.Start();
    Wait(b,"2");Wait(c,"2");Console.WriteLine("patch bytes "+(b.Received()-before));
    b.Stop();b.Apply();if(!bytes.SequenceEqual(File.ReadAllBytes(@"b\Game\UnityPlayer.dll")))throw new Exception("invalid");
    File.WriteAllText(@"b\Transfer\BigDig.exe","changed");
    try{b.Apply();throw new Exception("accepted tamper");}catch(IOException){}
    if(File.ReadAllText(@"b\Game\BigDig.exe")!="dummy")throw new Exception("game damaged");
    Console.WriteLine("tamper rejected, game intact");
    a.Stop();b.Pair(c.Id,"peer");c.Stop();c.Pair(b.Id,"peer");c.Loopback[b.Id]=b.Port;b.Loopback[c.Id]=c.Port;
    b.Start();c.Start();Thread.Sleep(2000);b.Repair();Wait(b,"2");Thread.Sleep(1200);b.Stop();b.Apply();Console.WriteLine("repair from peer OK");
  }
 }
}
}