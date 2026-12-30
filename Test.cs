using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.IO.Compression;
using System.Collections.Generic;
using System.Xml.Linq;
namespace BigDig {
// Test.exe <syncthing.exe> live|branches|window|desk|progress|upload|access|terms|update|ghost|ghost-old|cancel|cancel-ui|download|resume|detour|relay|relay-old|github|crowd
// Test.exe <syncthing.exe> full <folder with a real build>
class Check {
    static void CheckThat(bool b,string text){if(!b)throw new Exception(text);Console.WriteLine("OK "+text);}
    static double WaitFor(Func<bool> done,string name,int seconds=72){
        var clock=Stopwatch.StartNew();
        while(clock.Elapsed.TotalSeconds<seconds){if(done()){Console.WriteLine("OK "+name+"   "+clock.Elapsed.TotalSeconds.ToString("0.0")+" s");return clock.Elapsed.TotalSeconds;}Thread.Sleep(400);}
        throw new Exception("Timeout "+name);
    }
    static void Game(string dir,byte[] bytes){
        Directory.CreateDirectory(dir+@"\BigDig_Data");
        File.WriteAllText(dir+@"\BigDig.exe","dummy");File.WriteAllText(dir+@"\BigDig_Data\globalgamemanagers","dummy");
        File.WriteAllBytes(dir+@"\UnityPlayer.dll",bytes);
    }
    static void Meet(Station owner,Station player,string name){
        owner.Loopback[player.Id]=player.Port;player.Loopback[owner.Id]=owner.Port;
        player.Connect(owner.Invite);
    }
    static Player Row(Station s,string name)=>s.Roster.FirstOrDefault(p=>p.Name==name)??new Player();
    [STAThread] static void Main(string[] args){
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);Russian=true; // the tests press Russian buttons on any computer
        string mode=args.Length>1?args[1]:"live",engine=Path.GetFullPath(args[0]),dir="test-"+mode+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
        Directory.CreateDirectory(dir);Directory.SetCurrentDirectory(dir);Console.WriteLine(dir);
        try{
            if(mode=="live")Live(engine);
            else if(mode=="branches")Lines(engine);
            else if(mode=="cancel"){Cancellation(engine);ParallelUploads(engine);}
            else if(mode=="cancel-ui")CancelWindow(engine);
            else if(mode=="delta"){DeltaUpdate(engine);DeltaRestart(engine);}
            else if(mode=="delta-real")RealUpdate(engine,args[2],args[3]);
            else if(mode=="download")DownloadWindow(engine);
            else if(mode=="resume")ResumeDownload(engine);
            else if(mode=="detour")Around(engine);
            else if(mode=="window")Windows(engine);
            else if(mode=="desk")Desk(engine);
            else if(mode=="progress")Slow(engine);
            else if(mode=="upload")Sending(engine);
            else if(mode=="update")Renew(engine);
            else if(mode=="access")Access(engine);
            else if(mode=="terms")Terms(engine);
            else if(mode=="github")GitHub(engine);
            else if(mode=="crowd")Crowd(engine);
            else if(mode=="full")Full(engine,args[2]);
            else if(mode.StartsWith("ghost"))Ghost(engine,mode=="ghost");
            else if(mode.StartsWith("relay"))Relay(engine,mode=="relay");
            else throw new Exception("Unknown test "+mode);
            Console.WriteLine("PASSED "+mode);
        }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
    }
    static void Live(string engine){
        using(var owner=new Station("a",true,engine){Local=true,Port=34311})
        using(var tester=new Station("b",false,engine){Local=true,Port=34312})
        using(var editor=new Station("c",false,engine){Local=true,Port=34313}){
            var bytes=new byte[32*1024*1024];new Random(345).NextBytes(bytes);Game("src",bytes);
            Meet(owner,tester,"Guest");Meet(owner,editor,"Builder");
            owner.Member(editor.Id,"Builder",true);
            owner.Publish("src","1","notes");owner.Start();tester.Start();editor.Start();
            WaitFor(()=>{owner.Poll();editor.Poll();return editor.CanPublish&&editor.Name=="Builder";},"publisher profile");
            // From here nobody may lose the connection until a member is removed.
            owner.Drops=0;
            owner.Member(tester.Id,"Guest",false);
            WaitFor(()=>{owner.Poll();tester.Poll();return Station.Version(tester.Offer)=="1";},"player added while the network is running");
            tester.Drops=editor.Drops=0; // before that the owner refused the unknown player
            CheckThat(!tester.CanPublish&&tester.Roster.Length==0&&!File.Exists(Path.Combine(tester.Cache,"BigDig.exe")),"no game transfer and no team list for a player");
            WaitFor(()=>{owner.Poll();var p=Row(owner,"Guest");return p.Online&&p.Known&&p.Revision==0&&!p.Loading;},"owner sees: not installed");
            try{tester.Publish("src","BAD","");throw new Exception("wrong role");}catch(InvalidOperationException){}
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"first install");
            WaitFor(()=>{owner.Poll();return Row(owner,"Guest").Loading&&Row(owner,"Guest").Percent==100;},"owner sees the download");
            tester.Apply();
            WaitFor(()=>{owner.Poll();tester.Poll();return Row(owner,"Guest").Version=="1"&&!Row(owner,"Guest").Loading;},"owner sees the installed build");
            WaitFor(()=>{owner.Poll();editor.Poll();return Row(editor,"Guest").Version=="1"&&Row(editor,"Администратор").Owner;},"publisher sees the team and its builds");
            CheckThat(owner.Roster.Concat(editor.Roster).Count(p=>p.App==Station.AppVersion)==6,"owner and publisher see the launcher version of everybody");
            bytes[8000000]++;File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);
            editor.Publish("src","2","remote update");
            WaitFor(()=>{editor.Poll();return owner.Poll()==editor.Id;},"authorized upload");owner.AcceptUpload(editor.Id);
            WaitFor(()=>{owner.Poll();tester.Poll();editor.Poll();return Station.Version(tester.Offer)=="2"&&editor.Pending==null;},"publication and receipt");
            CheckThat(Row(owner,"Guest").Revision<Station.Revision(owner.Offer),"owner sees an outdated build");
            long before=tester.Received();
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"update");Console.WriteLine("bytes received "+(tester.Received()-before));
            tester.Apply();CheckThat(bytes.SequenceEqual(File.ReadAllBytes(@"b\Game\UnityPlayer.dll")),"installed bytes");
            owner.Apply();CheckThat(bytes.SequenceEqual(File.ReadAllBytes(@"a\Game\UnityPlayer.dll"))&&owner.Roster[0].Version=="2","owner installs the build from this computer");
            WaitFor(()=>{owner.Poll();tester.Poll();return Row(owner,"Guest").Version=="2";},"owner sees the updated build");
            bytes[9000000]++;File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);owner.Publish("src","3","owner update");
            WaitFor(()=>{owner.Poll();tester.Poll();return Station.Version(tester.Offer)=="3";},"publication without a network restart");
            owner.PackClient(@"..\BigDigLauncher","player.zip");
            using(var zip=ZipFile.OpenRead("player.zip"))using(var text=new StreamReader(zip.GetEntry("BigDigLauncher/team.txt").Open()))
                CheckThat(zip.Entries.Count==7&&text.ReadToEnd()==owner.Invite&&!zip.Entries.Any(e=>e.FullName.Contains("Storage")),"player archive");
            CheckThat(owner.Drops==0&&tester.Drops==0&&editor.Drops==0&&owner.Heals+tester.Heals+editor.Heals==0,"no connection was lost during installs, updates and team changes");
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"third build");tester.SetDownload(false);
            // One wrong byte with the same size and time. The engine cannot notice that by itself.
            string hurt=@"b\Transfer\UnityPlayer.dll";var when=File.GetLastWriteTimeUtc(hurt);
            using(var file=File.OpenWrite(hurt)){file.Position=777;file.WriteByte((byte)~bytes[777]);}
            File.SetLastWriteTimeUtc(hurt,when);
            try{tester.Apply();throw new Exception("accepted a damaged file");}catch(IOException e){Console.WriteLine("OK refused: "+e.Message);}
            CheckThat(Station.Version(tester.Read(tester.Game))=="2"&&File.Exists(@"b\Game\BigDig.exe"),"the installed game is untouched");
            WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"the damaged file is received again");tester.Apply();
            CheckThat(bytes.SequenceEqual(File.ReadAllBytes(@"b\Game\UnityPlayer.dll"))&&Station.Version(tester.Read(tester.Game))=="3","repaired build is installed");
            File.WriteAllText(@"b\State\state.xml","<state app='x' version='"+new string('9',9000)+"' revision='1' loading='false'/>");
            Thread.Sleep(4000);owner.Poll();CheckThat(Row(owner,"Guest").Version.Length<=48,"oversized report is ignored");
            owner.Member(editor.Id,"Guest 2",false);
            WaitFor(()=>{owner.Poll();editor.Poll();return !editor.CanPublish&&editor.Name=="Guest 2"&&editor.Roster.Length==0;},"rename and revoke");
            try{owner.AcceptUpload(editor.Id);throw new Exception("revocation failed");}catch(InvalidOperationException){}
            owner.Member(tester.Id,"",false,true);
            CheckThat(!owner.Peers.ContainsKey(tester.Id)&&owner.Roster.Length==2,"remove");
            WaitFor(()=>{owner.Poll();tester.Poll();return !tester.Linked;},"removed player is disconnected");
            editor.Stop();owner.Stop();
            using(var check=new Station("a",true,engine))
                CheckThat(check.Id==owner.Id&&check.Peers.Count==1&&!check.IsEditor(editor.Id),"owner ID and saved roles after restart");
            using(var check=new Station("c",false,engine))
                CheckThat(check.Id==editor.Id&&check.Name=="Guest 2"&&!check.CanPublish,"tester ID and role after restart");
        }
    }
    static int Links(string file){
        using(var p=Process.Start(new ProcessStartInfo("fsutil.exe","hardlink list \""+Path.GetFullPath(file)+"\""){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true}))
            return p.StandardOutput.ReadToEnd().Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Length;
    }
    // Feature branches next to the main one.
    static void Cancellation(string engine){
        using(var owner=new Station("a",true,engine){Local=true,Port=34411})
        using(var editor=new Station("c",false,engine){Local=true,Port=34412,Limit=2200})
        using(var tester=new Station("b",false,engine){Local=true,Port=34413}){
            var bytes=new byte[32*1024*1024];new Random(44).NextBytes(bytes);Game("src",bytes);
            Game("first",new byte[128]);Meet(owner,editor,"Builder");Meet(owner,tester,"Player");
            owner.Member(editor.Id,"Builder",true);owner.Member(tester.Id,"Player",false);
            owner.Publish("first","base","");owner.Start();editor.Start();tester.Start();
            WaitFor(()=>{owner.Poll();editor.Poll();tester.Poll();return editor.CanPublish&&editor.CanCancelUpload&&Station.Version(tester.Offer)=="base";},"initial profile");
            long old=Station.Revision(owner.Offer);
            var cts=new CancellationTokenSource();
            editor.Report=text=>cts.Cancel();
            try{editor.Publish("src","stop","",Station.MainName,cts.Token);throw new Exception("prepared after cancellation");}catch(OperationCanceledException){}
            editor.Report=text=>{};
            CheckThat(editor.Pending==null&&!Directory.GetDirectories(editor.Destination,"*.next").Any(),"cancel during local preparation");
            Delivery prior=null;
            foreach(bool byOwner in new[]{false,true}){
                long before=owner.Received();
                editor.Publish("src","stop","",byOwner?"cancelled-branch":Station.MainName);
                string request=editor.Pending,grant=editor.Grant;
                WaitFor(()=>{editor.Poll();if(owner.Poll()!=null)throw new Exception("finished too early");return owner.Deliveries.Any(t=>t.Request==request)&&owner.Received()-before>262144;},"receiving a partial upload");
                var current=owner.Deliveries.Single();
                if(prior!=null)try{owner.CancelUpload(prior);throw new Exception("stale cancel accepted");}catch(InvalidOperationException){}
                prior=current;
                try{tester.CancelUpload(current);throw new Exception("tester cancelled upload");}catch(InvalidOperationException){}
                if(byOwner)owner.CancelUpload(current);
                else editor.CancelUpload(editor.Deliveries.Single());
                long atCancel=owner.Received();Console.WriteLine("Sent before cancel "+(atCancel-before));
                WaitFor(()=>{if(owner.Poll()!=null)throw new Exception("cancelled upload accepted");editor.Poll();tester.Poll();
                    return editor.Pending==null&&editor.Cancelled==request&&editor.Grant!=grant&&owner.Deliveries.Length==0;},"cancel from "+(byOwner?"owner":"publisher"));
                Console.WriteLine("After cancel "+(owner.Received()-atCancel));
                CheckThat(owner.Received()-atCancel<8*1024*1024,"traffic stopped");
                CheckThat(!Directory.Exists(Path.Combine(owner.Destination,grant))&&!Directory.Exists(Path.Combine(editor.Destination,grant)),"temporary upload removed on both computers");
                CheckThat(Station.Revision(owner.Offer)==old&&Station.Revision(tester.Offer)==old&&owner.Branches.Length==1&&editor.CanPublish,"published build, branches and rights unchanged");
            }
            editor.Publish("first","offline","");var cancelled=editor.Pending;
            editor.Stop();editor.CancelUpload(editor.Deliveries.Single());
            using(var restart=new Station("c",false,engine){Local=true,Port=34412}){
                restart.Loopback[owner.Id]=owner.Port;
                CheckThat(restart.Deliveries.Single().Phase=="cancel","offline cancellation restored");
                restart.Start();
                WaitFor(()=>{if(owner.Poll()!=null)throw new Exception("offline cancellation lost");restart.Poll();return restart.Cancelled==cancelled&&restart.Pending==null;},"offline cancellation delivered");
                restart.Publish("first","retry","");
                WaitFor(()=>{restart.Poll();return owner.Poll()==restart.Id;},"retry on new channel");
                var accept=new CancellationTokenSource();
                owner.Report=text=>accept.Cancel();
                try{owner.AcceptUpload(restart.Id,accept.Token);throw new Exception("cancel during check ignored");}catch(OperationCanceledException){}
                owner.Report=text=>{};
                WaitFor(()=>{owner.Poll();restart.Poll();return restart.Pending==null;},"owner stopped verification");
                CheckThat(Station.Revision(owner.Offer)==old,"old revision kept after verification cancelled");
                restart.Publish("first","retry","");
                WaitFor(()=>{restart.Poll();return owner.Poll()==restart.Id;},"same version resent");
                var finished=owner.Deliveries.Single();
                owner.AcceptUpload(restart.Id);
                WaitFor(()=>{owner.Poll();restart.Poll();tester.Poll();return Station.Version(tester.Offer)=="retry"&&restart.Pending==null;},"only approved revision visible");
                try{owner.CancelUpload(finished);throw new Exception("cancel after publication");}catch(InvalidOperationException){}
                CheckThat(Station.Version(owner.Offer)=="retry","late cancel rejected");
            }
        }
    }
    // Hold back both commit replies, then cancel just one publisher.
    static void ParallelUploads(string engine){
        using(var owner=new Station("owner",true,engine){Local=true,Port=34431})
        using(var one=new Station("one",false,engine){Local=true,Port=34432})
        using(var two=new Station("two",false,engine){Local=true,Port=34433}){
            Meet(owner,one,"One");Meet(owner,two,"Two");
            owner.Member(one.Id,"One",true);owner.Member(two.Id,"Two",true);
            owner.Start();one.Start();two.Start();
            WaitFor(()=>{owner.Poll();one.Poll();two.Poll();return one.CanCancelUpload&&two.CanCancelUpload;},"two publishers ready");
            one.Publish("first","same","","drop");two.Publish("first","same","","keep");
            WaitFor(()=>{CheckNoCommit(owner);return owner.Deliveries.Length==2&&owner.Deliveries.All(t=>t.Request!="");},"two concurrent transfers");
            var second=two.Pending;
            owner.CancelUpload(owner.Deliveries.Single(t=>t.Peer==one.Id));
            WaitFor(()=>{one.Poll();two.Poll();string id=owner.Poll();
                if(id!=null&&id!=two.Id)throw new Exception("wrong publisher");return id==two.Id;},"other upload still active");
            owner.AcceptUpload(two.Id);
            WaitFor(()=>{one.Poll();two.Poll();owner.Poll();return one.Pending==null&&two.Receipt==second;},"both publishers informed");
            CheckThat(owner.Find("drop")==null&&Station.Version(owner.Find("keep").Offer)=="same"&&one.CanPublish&&two.CanPublish,"cancel isolated by publisher and request");
        }
        void CheckNoCommit(Station s){if(s.Poll()!=null)throw new Exception("published before confirmation");}
    }
    static void CancelWindow(string engine){
        Application.EnableVisualStyles();
        WindowsFormsSynchronizationContext.AutoInstall=false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using(var owner=new Station("a",true,engine){Local=true,Port=34421,Latest="http://127.0.0.1:1/"})
        using(var editor=new Station("b",false,engine){Local=true,Port=34422,Limit=1900,Latest="http://127.0.0.1:1/"}){
            var bytes=new byte[32*1024*1024];new Random(65).NextBytes(bytes);Game("src",bytes);
            Game("base",new byte[128]);Meet(owner,editor,"Builder");owner.Member(editor.Id,"Builder",true);
            owner.Publish("base","original","");
            using(var boss=new Window(owner,false))using(var guest=new Window(editor,false)){
                Window.Answer=_=>true;
                foreach(var w in new[]{boss,guest}){
                    w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-16000,-16000);
                    w.ShowInTaskbar=false;w.Show();
                }
                ActionKey Find(Window w,string text)=>w.Controls.OfType<ActionKey>().FirstOrDefault(b=>b.Text==text&&b.Enabled&&b.Visible);
                void Press(Window w,string text){
                    WaitFor(()=>{Application.DoEvents();return Find(w,text)!=null;},"button "+text);
                    Find(w,text).PerformClick();Application.DoEvents();
                }
                Press(guest,"Публикация");
                var f=guest.Controls.OfType<Field>().Select(field=>field.Edit).ToArray();
                f[0].Text=Path.GetFullPath("src");f[1].Text="withdraw";
                foreach(bool incoming in new[]{false,true}){
                    Press(guest,"Опубликовать");
                    WaitFor(()=>{Application.DoEvents();return Find(boss,"Отменить приём")!=null&&Find(guest,"Отменить отправку")!=null;},"both see this request");
                    guest.Snapshot("outgoing.png");boss.Snapshot("incoming.png");
                    var req=editor.Pending;
                    if(incoming)Press(boss,"Отменить приём");else Press(guest,"Отменить отправку");
                    WaitFor(()=>{Application.DoEvents();return editor.Cancelled==req&&editor.Pending==null&&Find(guest,"Опубликовать")!=null&&Find(boss,"Отменить приём")==null;},"cancel confirmed in both windows");
                    CheckThat(Station.Version(owner.Offer)=="original"&&Station.Version(editor.Offer)=="original","did not replace live version");
                }
                foreach(var w in new[]{guest,boss}){w.Close();WaitFor(()=>{Application.DoEvents();return !w.Visible;},"closed window");}
            }
        }
    }
    static void DownloadWindow(string engine){
        Application.EnableVisualStyles();
        WindowsFormsSynchronizationContext.AutoInstall=false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using(var owner=new Station("a",true,engine){Local=true,Port=34441,Limit=2200})
        using(var player=new Station("b",false,engine){Local=true,Port=34442,Latest="http://127.0.0.1:1/"}){
            var bytes=new byte[24*1024*1024];new Random(36).NextBytes(bytes);Game("src",bytes);
            Meet(owner,player,"Guest");owner.Member(player.Id,"Guest",false);
            owner.Publish("src","1","");owner.Start();
            using(var guest=new Window(player,false)){
                guest.StartPosition=FormStartPosition.Manual;guest.Location=new System.Drawing.Point(-16000,-16000);
                guest.ShowInTaskbar=false;guest.Show();
                ActionKey Find(string name)=>guest.Controls.OfType<ActionKey>().FirstOrDefault(k=>k.Visible&&k.Enabled&&k.Text==name);
                void Until(Func<bool> done,string name)=>WaitFor(()=>{Application.DoEvents();owner.Poll();return done();},name);
                void Click(string name){
                    Until(()=>Find(name)!=null,"button "+name);
                    Find(name).PerformClick();Application.DoEvents();
                }
                void Cancel(string action){
                    Until(()=>Find(action)!=null,action);
                    long before=player.Received();
                    Click(action);
                    Until(()=>player.Download&&player.Received()>before+1048576&&Find("Отменить загрузку")!=null,"part of the build received");
                    guest.Snapshot(action+".png");
                    Click("Пауза");
                    Until(()=>player.Master.Paused&&Find("Продолжить")!=null,"paused "+action);
                    CheckThat(Find("Отменить загрузку")!=null&&File.Exists(player.Master.Mark),"pause keeps cancel and marker");
                    if(action=="Установить"){
                        Click("Продолжить");
                        Until(()=>player.Master.Active&&Find("Пауза")!=null,"resumed from home");
                    }
                    Click("Отменить загрузку");
                    Until(()=>Find(action)!=null&&!player.Download&&!File.Exists(player.Master.Mark),"cancelled "+action);
                    long stopped=player.Received();
                    Thread.Sleep(1500);
                    CheckThat(player.Received()-stopped<1024*1024,"transfer stopped");
                    Until(()=>Row(owner,"Guest").Online&&!Row(owner,"Guest").Loading,"player no longer downloading");
                }
                Cancel("Установить");
                CheckThat(!Directory.Exists(player.Game)&&!Directory.Exists(player.Cache),"first install discarded");
                Click("Установить");Until(()=>Find("Играть")!=null,"installed after cancellation");
                guest.Snapshot("installed.png");
                var id=player.Id;
                var newer=new byte[bytes.Length];new Random(1).NextBytes(newer);Game("src",newer);
                owner.Publish("src","2","");
                Cancel("Обновить");
                CheckThat(Station.Version(player.Read(player.Game))=="1"&&bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(player.Game,"UnityPlayer.dll"))),"previous installation preserved");
                Click("Обновить");Until(()=>Find("Играть")!=null&&Station.Version(player.Master.Installed)=="2","updated after cancellation");
                int dialogs=0;
                Window.Answer=title=>{CheckThat(title=="Удалить с компьютера?","confirm removal");return ++dialogs==2;};
                Click("Удалить сборку");
                CheckThat(dialogs==1&&player.Master.Playable,"declined removal");
                Click("Удалить сборку");
                Until(()=>Find("Установить")!=null&&!player.Master.Stored,"removed only build without branch menu");
                CheckThat(!Directory.Exists(player.Game)&&!Directory.Exists(player.Cache)&&player.Id==id&&player.Offer!=null,"files removed and profile intact");
                Until(()=>Row(owner,"Guest").Revision==0,"team sees removal");
                guest.Close();Until(()=>!guest.Visible,"closed window");
            }
            owner.Apply();
            using(var stop=new CancellationTokenSource()){
                owner.Report=_=>stop.Cancel();
                try{owner.Apply(owner.Master,stop.Token);throw new Exception("verification not cancelled");}
                catch(OperationCanceledException){}
                CheckThat(owner.Master.Playable&&!Directory.Exists(owner.Game+".next"),"cancelled verification preserves installed game");
            }
            owner.Remove(owner.Master);
            CheckThat(!owner.Master.Playable&&owner.Master.Cached&&Station.Version(owner.Offer)=="2","owner uninstalled locally without unpublishing");
        }
    }
    static void ResumeDownload(string engine){
        const int mib=1048576;
        var sample=new Branch(".","","master"){Offer=new XElement("offer",new XAttribute("revision",1))};
        Station.ProgressText(sample,100,60);
        Station.ProgressText(sample,100,100);
        CheckThat(sample.Progress==40&&sample.Rate==0,"a missing partial-block report does not reset progress");
        sample.Offer.SetAttributeValue("revision",2);
        Station.ProgressText(sample,100,95);
        CheckThat(sample.Progress==5,"a different release starts with its own progress");
        using(var host=new Station("a",true,engine){Local=true,Port=34581,DeltaMinimum=1,Limit=2400}){
            byte[] original=new byte[32*mib],extra=new byte[24*mib];
            new Random(11).NextBytes(original);new Random(12).NextBytes(extra);
            var target=extra.Concat(original).ToArray();
            long saved,total;
            void VerifyTraffic(long received){
                Console.WriteLine("Saved "+saved+" of "+total+", received after reconnect "+received);
                CheckThat(received>=0&&received<total-saved+3*mib,"reused partial file, including blocks inside one large file");
            }
            using(var player=new Station("b",false,engine){Local=true,Port=34582}){
                var b=player.Master;
                Meet(host,player,"Guest");host.Member(player.Id,"Guest",false);
                Game("src",original);host.Publish("src","1","");host.Start();player.Start();
                void Until(Func<bool> done,string name)=>WaitFor(()=>{host.Poll();player.Poll();return done();},name,100);
                Until(()=>player.Offer!=null,"initial offer");
                player.SetDownload(true);
                Until(()=>b.Progress>=32&&b.Progress<90,"partial full download");
                saved=b.Last;total=b.Total;
                player.SetPaused(b,true);
                Game("small",new byte[128]);host.Publish("small","test","","parallel");
                Until(()=>player.Find("parallel")!=null,"second branch available");
                var other=player.Find("parallel");
                player.SetDownload(other,true);
                Until(()=>player.Ready==other,"another branch downloads while master is paused");
                player.Apply(other);
                CheckThat(b.Paused&&b.Last==saved&&other.Playable,"other install preserves the pause");
                player.SetPaused(b,false);
                Until(()=>b.Last>saved&&b.Progress<95,"resumed full download");
                saved=b.Last;total=b.Total;
                host.Stop();
                WaitFor(()=>{player.Poll();return !player.Linked;},"lost connection");
                CheckThat(b.Active&&b.Last>=saved&&player.Ready==null,"interruption retains progress");
                long before=player.Received();
                host.Port=34583;player.Loopback[host.Id]=host.Port;
                host.Start();player.NetworkChanged(null,EventArgs.Empty);
                Until(()=>{if(b.Last<saved)throw new Exception("progress reset");return player.Ready==b;},"automatically resumed on a different endpoint");
                VerifyTraffic(player.Received()-before);
                player.Apply();
                CheckThat(original.SequenceEqual(File.ReadAllBytes(Path.Combine(player.Game,"UnityPlayer.dll"))),"full download verified");
                Game("src",target);host.Publish("src","2","");
                Until(()=>b.Delta?.Plan!=null,"delta plan");
                player.SetDownload(true);
                Until(()=>b.UsePatch&&b.Progress>=32&&b.Progress<90,"partial delta");
                player.SetPaused(b,true);saved=b.Last;total=b.Total;
                CheckThat(b.Paused&&!b.Active&&b.UsePatch&&saved>0,"pause preserves delta");
                Until(()=>!Row(host,"Guest").Loading,"host sees pause");
                Thread.Sleep(1000);before=player.Received();Thread.Sleep(1600);
                CheckThat(player.Received()-before<mib&&player.Poll()!="apply","pause stops actual transfer");
            }
            using(var player=new Station("b",false,engine){Local=true,Port=34582}){
                var b=player.Master;player.Loopback[host.Id]=host.Port;
                CheckThat(b.Paused&&b.Download&&b.UsePatch&&b.Last==saved,"pause survives restart");
                player.Start();
                WaitFor(()=>{host.Poll();player.Poll();return player.Linked;},"reconnected while paused");
                long before=player.Received();
                Thread.Sleep(2200);host.Poll();player.Poll();
                CheckThat(player.Received()-before<mib&&player.Ready==null&&b.Paused,"reconnection respects manual pause");
                player.SetPaused(b,false);
                WaitFor(()=>{host.Poll();return player.Poll()=="apply";},"resumed delta",100);
                VerifyTraffic(player.Received()-before);
                player.Apply();
                CheckThat(target.SequenceEqual(File.ReadAllBytes(Path.Combine(player.Game,"UnityPlayer.dll")))&&!File.Exists(b.Mark),"delta verified and marker removed");
            }
        }
    }
    // The administrator's traffic leaves from the chosen address. 127.0.0.2 plays the home adapter here.
    static void Around(string engine){
        Console.WriteLine(Route.Home(out _)==null?"No VPN now":"A VPN now, the builds would go around it");
        var from=IPAddress.Parse("127.0.0.2");
        using(var detour=new Detour(from)){
            var target=new TcpListener(IPAddress.Loopback,0);target.Start();
            var uri=new Uri(detour.Address);string pass=uri.UserInfo.Split(':')[1];
            byte[] ask(Stream s,int count,params byte[] data){
                s.Write(data,0,data.Length);var answer=new byte[count];
                for(int at=0,n;at<count;at+=n)if((n=s.Read(answer,at,count-at))==0)throw new EndOfStreamException();
                return answer;
            }
            byte[] text(string value)=>new[]{(byte)value.Length}.Concat(System.Text.Encoding.ASCII.GetBytes(value)).ToArray();
            TcpClient enter(string word,byte expected){
                var c=new TcpClient("127.0.0.1",uri.Port){ReceiveTimeout=30000};var s=c.GetStream();
                CheckThat(ask(s,2,5,1,2)[1]==2&&ask(s,2,new byte[]{1}.Concat(text("bigdig")).Concat(text(word)).ToArray())[1]==expected,expected==0?"the engine is let in":"a foreign program is refused");
                return c;
            }
            byte[] port(int number)=>new[]{(byte)(number>>8),(byte)number};
            int open=((IPEndPoint)target.LocalEndpoint).Port;
            using(var c=enter("wrong",1)){}
            using(var c=new TcpClient("127.0.0.1",uri.Port))CheckThat(ask(c.GetStream(),2,5,1,0)[1]==255,"no entrance without a password");
            using(var c=enter(pass,0))CheckThat(ask(c.GetStream(),10,new byte[]{5,1,0,1,127,0,0,1}.Concat(port(FreePort())).ToArray())[1]!=0,"a closed port is reported");
            foreach(bool byName in new[]{false,true})
                using(var c=enter(pass,0)){
                    var s=c.GetStream();
                    CheckThat(ask(s,10,new byte[]{5,1,0}.Concat(byName?new byte[]{3}.Concat(text("localhost")):new byte[]{1,127,0,0,1}).Concat(port(open)).ToArray())[1]==0,"connected "+(byName?"by name":"by address"));
                    using(var far=target.AcceptTcpClient()){
                        CheckThat(((IPEndPoint)far.Client.RemoteEndPoint).Address.Equals(from),"the connection comes from the chosen address");
                        var data=new byte[48*1048576];new Random(5).NextBytes(data);var watch=Stopwatch.StartNew();
                        foreach(var pair in new[]{new Stream[]{s,far.GetStream()},new Stream[]{far.GetStream(),s}}){
                            var got=new byte[data.Length];var send=System.Threading.Tasks.Task.Run(()=>pair[0].Write(data,0,data.Length));
                            for(int at=0,n;at<got.Length;at+=n)if((n=pair[1].Read(got,at,got.Length-at))==0)throw new EndOfStreamException();
                            send.Wait();CheckThat(data.SequenceEqual(got),"48 MiB arrived unchanged");
                        }
                        Console.WriteLine("Speed "+(96/watch.Elapsed.TotalSeconds).ToString("0")+" MiB/s");
                        far.Close();
                        CheckThat(s.ReadByte()==-1,"the end of the connection is passed on");
                    }
                }
            target.Stop();
        }
        using(var owner=new Station("a",true,engine){Local=true,Port=34601,Forced=from})
        using(var tester=new Station("b",false,engine){Local=true,Port=34602}){
            var bytes=new byte[8*1048576];new Random(8).NextBytes(bytes);Game("src",bytes);
            Meet(owner,tester,"Guest");owner.Member(tester.Id,"Guest",false);owner.Publish("src","1","notes");
            tester.Loopback[owner.Id]=FreePort(); // only the administrator can connect
            var together=Together(owner,tester);
            tester.Start();owner.Start();
            together(()=>Station.Version(tester.Offer)=="1","the engine uses the detour");
            CheckThat(owner.Detoured>0,"connections through the detour: "+owner.Detoured);
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"downloaded through the detour",60);tester.Apply();
            CheckThat(bytes.SequenceEqual(File.ReadAllBytes(@"b\Game\UnityPlayer.dll")),"installed bytes");
            int before=owner.EngineId;
            owner.NetworkChanged(null,EventArgs.Empty);Thread.Sleep(4300);owner.Poll();
            CheckThat(owner.EngineId==before,"the same way out does not restart the engine");
            owner.SetBypass(false);
            CheckThat(owner.EngineId!=before&&owner.Detoured==0&&(string)XElement.Load(@"a\settings.xml").Attribute("bypass")=="false","switched off and saved");
            together(()=>owner.Linked&&tester.Linked,"connected without the detour");
        }
    }
    static int FreePort(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int port=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return port;}
    static void DeltaRestart(string engine){
        using(var host=new Station("restart-owner",true,engine){Local=true,Port=34481,DeltaMinimum=1,Limit=3600}){
            byte[] original=new byte[16*1048576],extra=new byte[14*1048576];
            new Random(91).NextBytes(original);new Random(92).NextBytes(extra);
            Game("src",original);host.Publish("src","old","");
            using(var player=new Station("restart-tester",false,engine){Local=true,Port=34482}){
                Meet(host,player,"Restart");host.Member(player.Id,"Restart",false);
                host.Start();player.Start();
                WaitFor(()=>{host.Poll();player.Poll();return player.Offer!=null;},"restart test offer");
                player.SetDownload(true);
                WaitFor(()=>{host.Poll();return player.Poll()=="apply";},"restart test install");player.Apply();
                Game("src",extra.Concat(original).ToArray());host.Publish("src","new","");
                WaitFor(()=>{host.Poll();player.Poll();return player.Master.Delta?.Plan!=null;},"restart test plan");
                player.SetDownload(true);
                WaitFor(()=>{host.Poll();player.Poll();return player.Master.Progress>0&&player.Master.Progress<100;},"interrupt partial patch");
            }
            using(var player=new Station("restart-tester",false,engine){Local=true,Port=34482}){
                player.Loopback[host.Id]=host.Port;
                CheckThat(player.Download&&player.Master.UsePatch,"retained transfer mode across restart");
                player.Start();
                WaitFor(()=>{host.Poll();return player.Poll()=="apply";},"resumed packet after restart",100);
                var path=Path.Combine(player.Root,"Delta","Packets",player.Master.Delta.Plan.Id,"data.bin");
                using(var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite)){
                    int first=f.ReadByte();f.Position=0;f.WriteByte((byte)(first^1));
                }
                Fails("tampered packet",()=>player.Apply());
                CheckThat(Station.Version(player.Read(player.Game))=="old"&&!player.Download&&player.Master.Delta==null,"bad patch cannot replace installed game");
                WaitFor(()=>{host.Poll();player.Poll();return player.Master.Delta?.Plan!=null;},"rescan after verification failure");
                player.SetDownload(true);
                WaitFor(()=>{host.Poll();return player.Poll()=="apply";},"clean download after rejection",100);
                player.Apply();
                CheckThat(Station.Version(player.Read(player.Game))=="new","verified after clean retry");
            }
        }
    }
    static void DeltaUpdate(string engine){
        using(var host=new Station("a",true,engine){Local=true,Port=34461,DeltaMinimum=1})
        using(var p=new Station("b",false,engine){Local=true,Port=34462})
        using(var other=new Station("c",false,engine){Local=true,Port=34463}){
            var original=new byte[32*1048576];new Random(44).NextBytes(original);Game("src",original);
            Meet(host,p,"Tester");Meet(host,other,"Guest");
            host.Member(p.Id,"Tester",false);host.Member(other.Id,"Guest",false);
            host.Publish("src","1","");
            host.Start();p.Start();other.Start();
            void Together(Func<bool> done,string name){
                WaitFor(()=>{host.Poll();p.Poll();other.Poll();return done();},name,100);
            }
            Together(()=>p.Offer!=null&&other.Offer!=null,"initial offer");
            p.SetDownload(true);other.SetDownload(true);
            Together(()=>p.Ready!=null&&other.Ready!=null,"initial download for both");
            p.Apply();other.Apply();
            var middle=new byte[1048576];new Random(11).NextBytes(middle);
            Game("src",middle);host.Publish("src","skipped","");
            var added=new byte[6*1048576+123];new Random(95).NextBytes(added);
            var target=added.Concat(original).ToArray();
            Game("src",target);host.Publish("src","3","");
            long before=p.Received();
            Together(()=>p.Master.Delta?.Plan!=null&&other.Master.Delta?.Plan!=null&&Station.Version(p.Offer)=="3"&&Station.Version(other.Offer)=="3","computed plans before update");
            long planned=p.Master.Delta.Plan.Bytes;
            CheckThat(planned>=added.Length&&planned<9*1048576&&p.Received()-before<1048576,"detect shifted blocks without downloading game");
            p.SetDownload(true);other.SetDownload(true);
            CheckThat(p.Master.UsePatch&&other.Master.UsePatch,"both use patch");
            p.CancelDownload(p.Master);
            CheckThat(!p.Download&&!File.Exists(p.Master.Mark)&&p.Master.Playable,"cancel keeps old build");
            Together(()=>other.Ready!=null,"other player not interrupted");
            other.Apply();
            CheckThat(File.ReadAllBytes(Path.Combine(other.Game,"UnityPlayer.dll")).SequenceEqual(target),"other player installed correct bytes");
            p.SetDownload(true);
            Together(()=>p.Ready!=null,"resubmitted patch");
            CheckThat(p.Received()-before<12*1048576,"actual traffic below 12 MiB: "+(p.Received()-before));
            using(var cancel=new CancellationTokenSource()){
                p.Report=_=>cancel.Cancel();
                try{p.Apply(p.Master,cancel.Token);throw new Exception("accepted cancelled install");}catch(OperationCanceledException){}
                p.Report=_=>{};
            }
            CheckThat(!Directory.Exists(p.Cache+".next")&&Station.Version(p.Read(p.Game))=="1","cancelled reconstruction preserved original");
            p.SetDownload(true);
            Together(()=>p.Ready!=null,"resume staged patch");
            p.Apply();
            CheckThat(Station.Version(p.Read(p.Game))=="3"&&File.ReadAllBytes(Path.Combine(p.Game,"UnityPlayer.dll")).SequenceEqual(target),"updated directly from old version");
            host.Publish("src","4","");
            Together(()=>p.Master.Delta?.Plan!=null&&Station.Version(p.Offer)=="4","identical update plan");
            CheckThat(p.Master.Delta.Plan.Bytes==0,"no payload needed");
            p.SetDownload(true);Together(()=>p.Ready!=null,"offline reuse ready");p.Apply();
            CheckThat(Station.Version(p.Read(p.Game))=="4","metadata-only update");
        }
    }
    // Measure both the catalog exchange and the update on two isolated loopback peers.
    // The local first install is deliberately outside the traffic counter.
    static void RealUpdate(string engine,string old,string current){
        using(var host=new Station("owner",true,engine){Local=true,Port=34471})
        using(var player=new Station("client",false,engine){Local=true,Port=34472}){
            Meet(host,player,"Tester");host.Member(player.Id,"Tester",false);
            var clock=Stopwatch.StartNew();
            Action<string> note=s=>Console.WriteLine(clock.Elapsed.ToString(@"hh\:mm\:ss")+"   "+s);
            note("Preparing old build");host.Publish(old,"before","");
            note("Initial size "+Station.Size(host.Offer));
            Directory.Move(host.Cache,player.Cache);
            player.Apply();
            note("Preparing new build");host.Publish(current,"after","");
            note("New size "+Station.Size(host.Offer)+" files "+host.Offer.Elements("file").Count());
            host.Report=note;
            host.Start();player.Start();
            long previous=0;
            WaitFor(()=>{
                host.Poll();player.Poll();
                if(clock.ElapsedMilliseconds>previous+10000){previous=clock.ElapsedMilliseconds;note(player.UpdateSize(player.Master)+" net "+player.Received());}
                if(player.Master.Delta?.Failure.Length>0)throw new Exception(player.Master.Delta.Failure);
                return player.Master.Delta?.Plan!=null;
            },"index and comparison",1500);
            var plan=player.Master.Delta.Plan;
            long before=player.Received();
            note("Catalog traffic "+before+" expected patch "+plan.Bytes+" reused "+(Station.Size(host.Offer)-plan.Bytes));
            player.SetDownload(true);
            CheckThat(player.Master.UsePatch,"using delta");
            WaitFor(()=>{
                host.Poll();bool done=player.Poll()=="apply";
                if(clock.ElapsedMilliseconds>previous+5000){previous=clock.ElapsedMilliseconds;note(player.Master.Hint+" net "+player.Received());}
                return done;
            },"payload",2400);
            long total=player.Received();
            note("Network bytes including index "+total+", payload phase "+(total-before));
            CheckThat(total<Station.Size(host.Offer),"less traffic than full build");
            using(var verify=new CancellationTokenSource())player.Apply(player.Master,verify.Token);
            CheckThat(Station.Version(player.Master.Installed)=="after"&&Station.Revision(player.Master.Installed)==Station.Revision(host.Offer),"verified and installed exact release");
            WaitFor(()=>{host.Poll();player.Poll();return Row(host,"Tester").Version=="after"&&!Directory.EnumerateFiles(Path.Combine(host.Root,"Delta","Packets"),"data.bin",SearchOption.AllDirectories).Any();},"host released temporary packet",60);
            note("Finished");
        }
    }
    static void Lines(string engine){
        using(var owner=new Station("a",true,engine){Local=true,Port=34391})
        using(var tester=new Station("b",false,engine){Local=true,Port=34392})
        using(var editor=new Station("c",false,engine){Local=true,Port=34393}){
            var main=new byte[48*1024*1024];new Random(9).NextBytes(main);Game("src",main);
            var rope=(byte[])main.Clone();rope[20000000]++;Game("rope",rope);
            Meet(owner,tester,"Guest");Meet(owner,editor,"Builder");
            owner.Member(tester.Id,"Guest",false);owner.Member(editor.Id,"Builder",true);
            owner.Publish("src","1","");owner.Start();tester.Start();editor.Start();
            Action<Func<bool>,string> all=(done,name)=>WaitFor(()=>{owner.Poll();tester.Poll();editor.Poll();return done();},name);
            Action<Branch> get=b=>{tester.SetDownload(b,true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply"&&tester.Ready==b;},"downloaded "+b.Name);};
            Func<string,byte[]> data=dir=>File.ReadAllBytes(dir+@"\UnityPlayer.dll");
            all(()=>Station.Version(tester.Offer)=="1"&&editor.CanPublish,"main branch is offered");
            owner.Drops=tester.Drops=editor.Drops=0;
            CheckThat(tester.Branches.Length==1&&tester.Branching,"one branch at first");
            get(tester.Master);tester.Apply(tester.Ready);
            CheckThat(Links(@"b\Game\UnityPlayer.dll")==2,"the game and the received files take the disk once");

            foreach(string bad in new[]{"../up","a\\b","<x>",new string('a',41)})try{owner.Publish("rope","1",bad,bad);throw new Exception("accepted "+bad);}catch(IOException){}
            CheckThat(Station.BranchName(" Main ")=="master"&&Station.BranchName("")=="master","names of the main branch");
            owner.Publish("rope","r1","rope","rope-test");
            all(()=>tester.Find("rope-test")?.Offer!=null&&editor.Branches.Length==2,"new branch is offered");
            var b1=tester.Find("rope-test");
            CheckThat(tester.Current.Main&&Station.Version(tester.Offer)=="1"&&!b1.Stored&&!Directory.Exists(b1.Home),"nothing changes until the player chooses");
            tester.Select(b1);long before=tester.Received();get(b1);long cost=tester.Received()-before;
            CheckThat(cost<12*1048576,"only the difference is received: "+(cost/1048576d).ToString("0.0")+" of 48 MB");
            tester.Apply(b1);
            CheckThat(rope.SequenceEqual(data(b1.Game))&&main.SequenceEqual(data(@"b\Game")),"both branches are installed");
            all(()=>{var p=Row(owner,"Guest");return p.Key==b1.Key&&p.Version=="r1"&&Row(editor,"Guest").Key==b1.Key;},"owner and publisher see the chosen branch");
            before=tester.Received();tester.Select(tester.Master);
            CheckThat(tester.Current.Playable&&!tester.Current.Outdated,"switching back is immediate");
            all(()=>Row(owner,"Guest").Key==""&&Row(owner,"Guest").Version=="1","owner sees the main branch again");
            CheckThat(tester.Received()-before<1048576,"switching downloads nothing");

            var main2=(byte[])main.Clone();main2[30000000]++;Game("src",main2);owner.Publish("src","2","");
            all(()=>tester.Master.Outdated&&!b1.Outdated,"an update of one branch does not touch the other");
            tester.Select(b1);tester.SetDownload(tester.Master,true);
            WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"the main branch is updated in the background");
            CheckThat(main.SequenceEqual(data(@"b\Game")),"the installed game does not change while an update is received");
            tester.Apply(tester.Ready);CheckThat(main2.SequenceEqual(data(@"b\Game"))&&rope.SequenceEqual(data(b1.Game))&&tester.Current==b1,"main branch updated, chosen branch kept");

            editor.Publish("rope","t1","town","new-map");
            WaitFor(()=>{editor.Poll();return owner.Poll()==editor.Id;},"upload for a new branch");owner.AcceptUpload(editor.Id);
            all(()=>tester.Branches.Length==3&&editor.Pending==null&&Station.Version(tester.Find("new-map").Offer)=="t1","publisher opened a branch");
            CheckThat(Station.Version(owner.Master.Offer)=="2","main branch is not replaced by the upload");
            var b2=tester.Find("new-map");get(b2);tester.Apply(b2);
            tester.Remove(b2);CheckThat(!Directory.Exists(b2.Home)&&!b2.Stored&&tester.Branches.Length==3,"player freed the disk");
            get(b2);tester.SetDownload(b2,false);CheckThat(b2.Cached&&!b2.Playable,"downloaded again, but not installed");
            CheckThat(rope.SequenceEqual(data(b1.Game))&&main2.SequenceEqual(data(@"b\Game")),"the other branches are intact");

            string home=owner.Find("new-map").Home;owner.CloseBranch(owner.Find("new-map"));owner.CloseBranch(owner.Find("rope-test"));
            CheckThat(!Directory.Exists(home)&&owner.Branches.Length==1,"owner closed the branches");
            all(()=>tester.Branches.Length==2&&b1.Closed&&!Directory.Exists(b2.Home),"a branch that was not installed disappears");
            CheckThat(tester.Current==b1&&b1.Playable&&!b1.Cached&&rope.SequenceEqual(data(b1.Game)),"the installed game of a closed branch still works");
            CheckThat(owner.Drops+tester.Drops+editor.Drops+owner.Heals+tester.Heals+editor.Heals==0,"no connection was lost");
            owner.Publish("rope","r2","","rope-test");all(()=>tester.Branches.Length==3,"the same name can be used again");
            var b3=tester.Branches.Single(b=>b.Name=="rope-test"&&!b.Closed);get(b3);tester.Apply(b3);tester.Select(b3);
            tester.Stop();owner.Stop();
            using(var again=new Station("b",false,engine))CheckThat(again.Current.Key==b3.Key&&again.Current.Playable&&!again.Current.Closed&&again.Branches.Length==3&&again.Branches.Count(b=>b.Closed)==1,"choice and branches after a restart");
            using(var again=new Station("a",true,engine))CheckThat(again.Branches.Length==2&&Station.Version(again.Find("rope-test").Offer)=="r2","owner keeps the branches after a restart");
            File.Copy(b3.Cache+@"\release.xml",@"b\Transfer\release.xml",true);
            try{tester.Apply(tester.Master);throw new Exception("accepted a build of another branch");}catch(IOException e){Console.WriteLine("OK refused: "+e.Message);}
            tester.Remove(b1);CheckThat(tester.Branches.Length==2&&!Directory.Exists(b1.Home),"a closed branch leaves the list with its files");
        }
    }
    // Real windows of the owner and of a player, operated through their buttons.
    static void Windows(string engine){
        Application.EnableVisualStyles();
        // DoEvents removes the automatic context, then "await" would continue on another thread.
        WindowsFormsSynchronizationContext.AutoInstall=false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using(var owner=new Station("a",true,engine){Local=true,Port=34341,Latest="http://127.0.0.1:1/"})
        using(var player=new Station("b",false,engine){Local=true,Port=34342,Latest="http://127.0.0.1:1/"})
        using(var boss=new Window(owner,false))using(var guest=new Window(player,false)){
            var asked=new List<string>();Window.Answer=title=>{asked.Add(title);return true;};
            var bytes=new byte[4*1024*1024];new Random(5).NextBytes(bytes);Game("src",bytes);
            Meet(owner,player,"Guest");
            foreach(var w in new[]{boss,guest}){w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-16000,-16000);w.ShowInTaskbar=false;w.Show();}
            Func<Window,string,ActionKey> find=(w,text)=>w.Controls.OfType<ActionKey>().FirstOrDefault(b=>b.Text==text&&b.Enabled);
            Action<Window,string> press=(w,text)=>{WaitFor(()=>{Application.DoEvents();return find(w,text)!=null;},"button «"+text+"»",40);find(w,text).PerformClick();Application.DoEvents();};
            Action<Func<bool>,string> until=(done,name)=>WaitFor(()=>{Application.DoEvents();return done();},name,60);
            Func<Window,TextBox[]> fields=w=>w.Controls.OfType<Field>().Select(f=>f.Edit).ToArray();
            // Windows captures the mouse for every pressed button, also in the parts that do not move the window.
            Action<string,int,int> mouse=(what,x,y)=>{typeof(Control).GetMethod(what,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(guest,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,0)});guest.Capture=what!="OnMouseUp";};
            var place=guest.Location;mouse("OnMouseDown",400,20);mouse("OnMouseUp",400,20);mouse("OnMouseDown",600,300);mouse("OnMouseMove",602,300);
            bool jumped=guest.Location!=place;guest.Location=place;mouse("OnMouseUp",602,300);CheckThat(!jumped,"a click on the picture does not move the window");
            mouse("OnMouseDown",400,20);mouse("OnMouseMove",410,20);bool moved=guest.Location!=place;guest.Location=place;mouse("OnMouseUp",410,20);CheckThat(moved,"the header moves the window");
            CheckThat(find(guest,"Команда")==null&&find(guest,"Публикация")==null,"player has no extra tabs");
            press(boss,"Команда");press(boss,"+ Добавить");
            fields(boss)[0].Text=player.Id;fields(boss)[1].Text="Guest";press(boss,"Добавить");
            until(()=>find(boss,"Изменить")!=null,"player is in the list");
            press(boss,"Публикация");fields(boss)[0].Text=Path.GetFullPath("src");fields(boss)[1].Text="1.0";press(boss,"Опубликовать");
            press(guest,"Установить");until(()=>find(guest,"Играть")!=null,"player installed the game");
            press(guest,"RU");CheckThat(find(guest,"Play")!=null&&find(guest,"Играть")==null&&File.ReadAllText(@"b\language.txt")=="en","the player switched to English");guest.Snapshot("english.png");
            press(guest,"EN");CheckThat(find(guest,"Играть")!=null,"and back to Russian");
            press(boss,"Игра");press(boss,"Установить");until(()=>find(boss,"Играть")!=null,"owner installed the game");
            press(boss,"Команда");until(()=>Row(owner,"Guest").Version=="1.0"&&!Row(owner,"Guest").Loading,"list shows the build");boss.Snapshot("owner.png");
            press(boss,"Изменить");press(boss,"Паблишер");press(boss,"Сохранить");
            press(guest,"Команда");until(()=>player.Roster.Length==2&&Row(player,"Guest").Version=="1.0","new publisher sees the team");guest.Snapshot("publisher.png");
            CheckThat(find(guest,"Изменить")==null&&find(guest,"+ Добавить")==null,"publisher cannot change the team");
            bytes[5]++;File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);
            press(guest,"Публикация");fields(guest)[0].Text=Path.GetFullPath("src");fields(guest)[1].Text="1.1";press(guest,"Опубликовать");
            press(guest,"Игра");press(guest,"Обновить");until(()=>find(guest,"Играть")!=null&&Station.Version(player.Read(player.Game))=="1.1","publisher installed his own update");
            CheckThat(find(guest,"Ветка:  master   ▾")==null,"no branch button while there is one branch");
            bytes[6]++;File.WriteAllBytes(@"src\UnityPlayer.dll",bytes);
            press(boss,"Публикация");fields(boss)[1].Text="r1";fields(boss)[3].Text="rope-test";press(boss,"Опубликовать");
            press(guest,"Ветка:  master   ▾");press(guest,"Выбрать");press(guest,"Установить");until(()=>find(guest,"Играть")!=null,"player installed the branch");guest.Snapshot("branch-play.png");
            press(guest,"Ветка:  rope-test   ▾");guest.Snapshot("branches.png");press(guest,"Выбрать");
            until(()=>find(guest,"Ветка:  master   ▾")!=null&&find(guest,"Играть")!=null,"player switched back");
            press(boss,"Команда");until(()=>{var p=Row(owner,"Guest");return p.Key==""&&p.Version=="1.1";},"list shows the main branch again");
            press(guest,"Ветка:  master   ▾");press(guest,"Удалить");until(()=>!player.Master.Stored&&find(guest,"Удалить")!=null,"player removed one build");
            press(boss,"Игра");press(boss,"Ветка:  master   ▾");press(boss,"Закрыть");
            until(()=>player.Branches.Last().Closed&&player.Branches.Last().Playable,"owner closed the branch");guest.Snapshot("closed.png");
            press(guest,"Удалить");until(()=>player.Branches.Length==1&&player.Current.Main,"player removed the closed branch");
            press(guest,"Назад");until(()=>find(guest,"Установить")!=null,"only the main branch is left");
            CheckThat(owner.Drops==0&&owner.Heals+player.Heals==0,"windows kept the connection");
            CheckThat(string.Join(",",asked)=="Опубликовать сборку?,Дать права паблишера?,Опубликовать сборку?,Опубликовать сборку?,Удалить с компьютера?,Закрыть ветку?,Удалить с компьютера?","dialogs: "+string.Join(",",asked));
            player.Deliveries=new[]{new Delivery{Step=Step.Moving,Total=100,Done=10}};
            Window.Answer=title=>{asked.Add(title);return false;};guest.Close();Application.DoEvents();
            CheckThat(asked.Last()=="Сборка передана не целиком"&&guest.Visible&&player.Running,"closing in the middle of a transfer asks first");Window.Answer=title=>true;
            foreach(var w in new[]{guest,boss}){w.Close();until(()=>!w.Visible,"window closed");}
            CheckThat(!owner.Running&&!player.Running,"network stopped with the windows");
        }
    }
    // The whole way of a tester in real windows: a group, a key, the invitation, the name and the end of the access.
    static void Desk(string engine){
        Application.EnableVisualStyles();WindowsFormsSynchronizationContext.AutoInstall=false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using(var owner=new Station("a",true,engine){Local=true,Port=34421,Latest="http://127.0.0.1:1/"})
        using(var player=new Station("b",false,engine){Local=true,Port=34422,Latest="http://127.0.0.1:1/"})
        using(var other=new Station("c",false,engine){Local=true,Port=34423,Latest="http://127.0.0.1:1/"})
        using(var boss=new Window(owner,false))using(var guest=new Window(player,false))using(var founder=new Window(other,false)){
            string copied="";var asked=new List<string>();Window.Quiet=true;Window.Copy=text=>copied=text;Window.Answer=title=>{asked.Add(title);return true;};
            Game("src",new byte[1000000]);owner.Publish("src","1.0","");Near(owner,player);
            foreach(var w in new[]{boss,guest,founder}){w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-16000,-16000);w.ShowInTaskbar=false;w.Show();}
            Func<Window,string,ActionKey> find=(w,text)=>w.Controls.OfType<ActionKey>().FirstOrDefault(b=>b.Text==text&&b.Enabled&&b.Visible);
            Action<Func<bool>,string> until=(done,name)=>WaitFor(()=>{Application.DoEvents();return done();},name,30);
            Action<Window,string> press=(w,text)=>{until(()=>find(w,text)!=null,"button «"+text+"»");find(w,text).PerformClick();Application.DoEvents();};
            Func<Window,TextBox[]> fields=w=>w.Controls.OfType<Field>().Select(f=>f.Edit).ToArray();
            Action<string> choose=text=>boss.Last.Items.Cast<ToolStripItem>().First(i=>i.Text.StartsWith(text)).PerformClick();
            until(()=>find(guest,"Войти")!=null&&find(founder,"Войти")!=null,"windows are open");
            CheckThat(find(guest,"Играть")==null&&find(guest,"Команда")==null&&find(guest,"Назад")==null,"without a team the launcher asks for a key");guest.Snapshot("join.png");
            press(guest,"Войти");CheckThat(!player.KeyWaits,"an empty page does nothing");
            press(founder,"Создать свою команду");until(()=>!founder.Visible,"the other way: a team of one's own");CheckThat(founder.Founding&&asked.Last()=="Создать новую команду?","the launcher will start again as an administrator");
            press(boss,"Команда");press(boss,"Команда   ▾");choose("+ Новая группа");
            fields(boss)[0].Text="Тест, январь";fields(boss)[1].Text="31.13.2099";press(boss,"Создать");until(()=>find(boss,"Создать")!=null,"back on the page");
            CheckThat(owner.Groups.Length==1,"a wrong date is not accepted");
            fields(boss)[1].Text="31.01.2099";press(boss,"Создать");until(()=>owner.Groups.Length==2&&fields(boss).Length==1,"the group is created, now the keys");
            CheckThat(owner.Groups[1].Until==new DateTime(2099,2,1,0,0,0,DateTimeKind.Local).ToUniversalTime(),"the last day counts as a whole");
            fields(boss)[0].Text="anna@example.com\r\npeter@example.com";press(boss,"Создать");press(boss,"Копировать");boss.Snapshot("keys.png");
            CheckThat(copied.Contains("BigDigLauncher.zip")&&copied.Contains("BIGDIG")&&copied.Contains("31.01.2099"),"the invitation is copied");
            fields(guest)[0].Text=copied;fields(guest)[1].Text="Аня";press(guest,"Войти");
            until(()=>find(guest,"Установить")!=null&&owner.Peers.ContainsValue("Аня"),"the tester has joined");
            until(()=>find(boss,"Игрок")!=null,"the list of keys shows it by itself");boss.Snapshot("used.png");
            press(guest,"Установить");until(()=>find(guest,"Играть")!=null,"the game is installed");guest.Snapshot("tester.png");
            var profile=guest.Controls.OfType<ActionKey>().First(b=>b.Profile);profile.PerformClick();
            CheckThat(fields(guest)[0].Text=="Аня","the name in the profile");fields(guest)[0].Text="Анна";press(guest,"Сохранить");
            press(boss,"Назад");until(()=>owner.Peers.ContainsValue("Анна")&&owner.Roster.Any(p=>p.Name=="Анна"&&p.Known),"the owner sees the new name");boss.Snapshot("group.png");
            press(boss,"Изменить");boss.Snapshot("person.png");press(boss,"Закрыть доступ сейчас");
            press(guest,"Назад");until(()=>player.Over&&guest.Controls.OfType<ActionKey>().Any(b=>b.Hero&&!b.Enabled),"the access is closed, the game does not start");guest.Snapshot("closed.png");
            press(boss,"Изменить");fields(boss)[2].Text="";press(boss,"Сохранить");until(()=>find(guest,"Играть")!=null,"and opened again");
            press(boss,"Изменить");press(boss,"Новый ключ");until(()=>owner.Tickets.Any(t=>t.Free&&t.Old==player.Id)&&copied.Contains(owner.Code(owner.Tickets.Last())),"a key for another computer");
            boss.Controls.OfType<ActionKey>().First(b=>b.Profile).PerformClick();fields(boss)[0].Text="Саша";press(boss,"Сохранить");until(()=>owner.Name=="Саша"&&boss.Controls.OfType<ActionKey>().First(b=>b.Profile).Text=="Саша","the owner has a name too");
            press(boss,"Команда");press(boss,"Тест, январь   ▾");boss.Last.Items[0].PerformClick();press(boss,"+ Добавить");CheckThat(fields(boss).Length==2&&find(boss,"Паблишер")!=null,"adding by ID still works");
            press(boss,"Назад");press(boss,"Команда   ▾");choose("Тест");press(boss,"Настроить");press(boss,"Удалить");until(()=>owner.Groups.Length==1&&owner.Peers.Count==0,"the group is removed");
            CheckThat(string.Join(",",asked)=="Создать новую команду?,Закрыть доступ?,Создать новый ключ?,Удалить группу?","dialogs: "+string.Join(",",asked));
            foreach(var w in new[]{guest,boss}){w.Close();until(()=>!w.Visible,"window closed");}
        }
        // The same folder starts as an administrator now.
        using(var team=new Station("c",true,engine))CheckThat(team.Host&&File.Exists(@"c\private.xml"),"a new team in the same folder");
    }
    // Answers like GitHub: the description of the latest release and its archive.
    sealed class FakeGitHub {
        public string Tag,Url,Digest;public byte[] Zip;
        public FakeGitHub(int port){
            var listener=new TcpListener(IPAddress.Loopback,port);listener.Start();
            new Thread(()=>{while(true)using(var client=listener.AcceptTcpClient())try{
                var stream=client.GetStream();var reader=new StreamReader(stream);string first=reader.ReadLine();while(!string.IsNullOrEmpty(reader.ReadLine())){}
                byte[] body=first.Contains(".zip")?Zip:System.Text.Encoding.UTF8.GetBytes("{\"tag_name\":\""+Tag+"\",\"assets\":[{\"name\":\"BigDigLauncher.zip\",\"browser_download_url\":\""+Url+"\",\"digest\":\"sha256:"+Digest+"\"}]}");
                var head=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\n\r\n");
                stream.Write(head,0,head.Length);stream.Write(body,0,body.Length);
            }catch(IOException){}}){IsBackground=true}.Start();
        }
    }
    static string Sum(byte[] data){using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
    static void Refused(Station s,string name){
        try{s.InstallUpdate();throw new Exception("accepted: "+name);}catch(IOException e){Console.WriteLine("OK refused: "+name+"   ("+e.Message+")");}
        CheckThat(!File.Exists(s.Program+".new")&&!File.Exists(s.Program+".old"),"program is untouched");
    }
    // The player presses the button and the real program starts instead of the old one.
    static void Renew(string engine){
        string built=Path.GetFullPath(@"..\BigDigLauncher\BigDigLauncher.exe"),mine=Path.GetFullPath(@"player\BigDigLauncher.exe"),site="http://127.0.0.1:34381/";
        Directory.CreateDirectory(@"player\Engine");File.Copy(engine,@"player\Engine\syncthing.exe");File.Copy(built,mine);
        using(var tail=File.Open(mine,FileMode.Append))tail.WriteByte(1); // the previous version differs from the new one
        Func<string,string,byte[]> pack=(exe,motor)=>{
            File.Delete("new.zip");
            using(var zip=ZipFile.Open("new.zip",ZipArchiveMode.Create)){zip.CreateEntryFromFile(exe,"BigDigLauncher/BigDigLauncher.exe");zip.CreateEntryFromFile(@"..\BigDigLauncher\README.txt","BigDigLauncher/README.txt");zip.CreateEntryFromFile(motor,"BigDigLauncher/Engine/syncthing.exe");}
            return File.ReadAllBytes("new.zip");
        };
        var good=pack(built,engine);
        var web=new FakeGitHub(34381){Tag="v"+Station.AppVersion,Url=site+"get/BigDigLauncher.zip",Zip=good,Digest=Sum(good)};
        Application.EnableVisualStyles();WindowsFormsSynchronizationContext.AutoInstall=false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using(var player=new Station(@"player\Storage",false,Path.GetFullPath(@"player\Engine\syncthing.exe")){Local=true,Port=34382,Program=mine,Latest=site+"latest",Downloads=site+"get/"}){
            CheckThat(player.CheckUpdate()&&player.Update=="","the same version is not offered");
            player.App="9.0.0";CheckThat(player.CheckUpdate()&&player.Update=="","an older version is not offered");
            player.App="0.0.1";web.Url="http://127.0.0.1:34381/other/BigDigLauncher.zip";CheckThat(player.CheckUpdate()&&player.Update=="","a file from another address is not offered");
            web.Url=site+"get/BigDigLauncher.zip";CheckThat(player.CheckUpdate()&&player.Update==Station.AppVersion,"a new version is offered");
            web.Zip=(byte[])good.Clone();web.Zip[70000]^=1;Refused(player,"changed archive");
            web.Zip=pack(engine,engine);web.Digest=Sum(web.Zip);player.CheckUpdate();Refused(player,"not a launcher");
            web.Zip=pack(built,built);web.Digest=Sum(web.Zip);player.CheckUpdate();Refused(player,"another engine");
            web.Zip=good;web.Digest=Sum(good);web.Tag="v7.7.7";player.CheckUpdate();Refused(player,"version differs from the release");
            web.Tag="v"+Station.AppVersion;player.Latest="http://127.0.0.1:1/";CheckThat(!player.CheckUpdate(),"no answer is not an error");
            player.Latest=site+"latest";player.App=Station.AppVersion;player.CheckUpdate();CheckThat(player.Update=="","nothing to install");
            Window.LookEvery=TimeSpan.FromSeconds(3);
            using(var guest=new Window(player,false)){
                guest.StartPosition=FormStartPosition.Manual;guest.Location=new System.Drawing.Point(-16000,-16000);guest.ShowInTaskbar=false;guest.Show();
                Func<string,ActionKey> find=text=>guest.Controls.OfType<ActionKey>().FirstOrDefault(b=>b.Text==text&&b.Enabled);
                var quiet=Stopwatch.StartNew();while(quiet.Elapsed.TotalSeconds<5){Application.DoEvents();Thread.Sleep(50);}
                Func<int,TextBox> field=i=>guest.Controls.OfType<Field>().ElementAt(i).Edit;
                CheckThat(find("Позже")==null,"no bar while there is nothing new");field(0).Text="half of a key";field(1).Text="Аня";player.App="0.0.1";
                WaitFor(()=>{Application.DoEvents();return find("Обновить")!=null&&find("Позже")!=null;},"a version released later appears in the open window",30);guest.Snapshot("bar.png");
                CheckThat(field(0).Text=="half of a key"&&field(1).Text=="Аня","the typed text stays");
                Window.LaunchArguments=" --ui-test player";find("Обновить").PerformClick();
                WaitFor(()=>{Application.DoEvents();return !guest.Visible;},"old launcher closed itself",30);
            }
            CheckThat(File.ReadAllBytes(mine).SequenceEqual(File.ReadAllBytes(built))&&File.Exists(@"player\README.txt")&&!File.Exists(@"player\Storage\BigDigLauncher.zip"),"player has the new program");
            CheckThat(File.Exists(mine+".old")&&!File.Exists(@"player\player-play.png"),"new program waits for the old one");
        }
    }
    // The real latest release on GitHub. The program is replaced inside the test folder and is not started.
    static void GitHub(string engine){
        string mine=Path.GetFullPath("BigDigLauncher.exe");File.WriteAllText(mine,"previous version");
        using(var player=new Station("Storage",false,engine){Program=mine,App="0.0.1"}){
            CheckThat(player.CheckUpdate(),"GitHub answered");CheckThat(player.Update!="","latest release is "+player.Update);
            player.InstallUpdate();CheckThat(new FileInfo(mine).Length>1000000&&File.ReadAllText(mine+".old")=="previous version","downloaded, checked and replaced");
        }
    }
    // The owner must see the progress inside one large file, and also after a lost connection.
    static void Slow(string engine){
        using(var owner=new Station("a",true,engine){Local=true,Port=34371,Limit=12000})
        using(var tester=new Station("b",false,engine){Local=true,Port=34372}){
            var bytes=new byte[40*1024*1024];var random=new Random(3);random.NextBytes(bytes);Game("src",bytes);
            using(var big=File.Create(@"src\BigDig_Data\big.resS"))for(int i=0;i<9;i++){random.NextBytes(bytes);big.Write(bytes,0,bytes.Length);}
            Meet(owner,tester,"Guest");owner.Member(tester.Id,"Guest",false);owner.Publish("src","1","");owner.Start();tester.Start();
            WaitFor(()=>{owner.Poll();tester.Poll();return tester.Linked&&Station.Version(tester.Offer)=="1";},"build is offered");
            owner.Drops=tester.Drops=0;tester.SetDownload(true);
            Func<double> gap=()=>{owner.Poll();if(tester.Poll()=="apply")throw new Exception("downloaded too early");double own=tester.Current.Progress,seen=Row(owner,"Guest").Percent;Console.WriteLine("   player "+own.ToString("0")+"%, owner sees "+seen.ToString("0")+"%");return own>30?Math.Abs(own-seen):100;};
            WaitFor(()=>{Thread.Sleep(1500);return gap()<18;},"owner sees the progress inside a large file",30);
            CheckThat(owner.Drops+tester.Drops+owner.Heals+tester.Heals==0,"no connection was lost");
            WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"downloaded",60);
        }
    }
    static string Fails(string name,Action act){try{act();}catch(IOException e){Console.WriteLine("OK refused: "+name+"   ("+e.Message+")");return e.Message;}throw new Exception("accepted: "+name);}
    // The contents of the signed pass next to the installed game.
    static XElement PassOf(Station s){var x=XElement.Load(Path.Combine(s.Game,"pass.xml"));return XElement.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String((string)x.Element("data"))));}
    static void Near(Station owner,params Station[] others){foreach(var s in others){owner.Loopback[s.Id]=s.Port;s.Loopback[owner.Id]=owner.Port;}}
    static Action<Func<bool>,string> Together(params Station[] stations)=>(done,name)=>WaitFor(()=>{foreach(var s in stations)if(s.Running)s.Poll();return done();},name,35);
    // Groups of testers, their keys and names.
    static void Access(string engine){
        Func<DateTime> clock=()=>DateTime.UtcNow;
        using(var owner=new Station("a",true,engine){Local=true,Port=34401})
        using(var tester=new Station("b",false,engine){Local=true,Port=34402})
        using(var editor=new Station("c",false,engine){Local=true,Port=34403})
        using(var second=new Station("d",false,engine){Local=true,Port=34404}){
            var main=new byte[24*1024*1024];new Random(21).NextBytes(main);Game("src",main);
            var trial=(byte[])main.Clone();trial[9000000]++;Game("trial",trial);
            Near(owner,tester,editor,second);var all=Together(owner,tester,editor,second);
            owner.Publish("src","1","");owner.Publish("trial","t1","","closed-test");owner.Start();CheckThat(!owner.Running,"nobody to wait for yet");
            var trialKey=owner.Find("closed-test").Key;

            Fails("group without a name",()=>owner.SaveGroup(new Group()));
            Fails("group without branches",()=>owner.SaveGroup(new Group{Name="Тест",Branches=new string[0]}));
            var group=new Group{Name="Тест, январь",Until=DateTime.UtcNow.AddDays(30),Branches=new[]{trialKey}};owner.SaveGroup(group);
            Fails("two groups with one name",()=>owner.SaveGroup(new Group{Name="тест, ЯНВАРЬ"}));
            Fails("no guests",()=>Station.Guests(" \n "));Fails("too many keys",()=>Station.Guests("501"));
            CheckThat(Station.Guests("25").Length==25&&Station.Guests("anna@example.com\r\n\r\n=Пётр\r\n").SequenceEqual(new[]{"anna@example.com","=Пётр"}),"a list of people or just a number");
            var keys=owner.Issue(group,new[]{"anna@example.com","=Пётр",""});
            owner.Start();CheckThat(owner.Running,"the network waits for the first key");
            string code=owner.Code(keys[0]);
            CheckThat(code.Length==131&&code==owner.Code(keys[0])&&keys.Select(owner.Code).Distinct().Count()==3,"keys: "+code.Substring(0,14)+"… of "+code.Length+" characters");
            string table=owner.Table(group);CheckThat(table.Contains(code)&&table.Contains("\"'=Пётр\"")&&table.Split('\n').Length==5,"table for a mail service");

            Fails("empty key",()=>tester.Join("",""));
            Fails("mistake in a key",()=>tester.Join(code.Substring(0,60)+(code[60]=='A'?'B':'A')+code.Substring(61),""));
            Fails("half of a key",()=>tester.Join(code.Substring(0,80),""));
            CheckThat(string.IsNullOrEmpty(tester.Publisher),"nothing is saved after a mistake");
            tester.Join("> "+owner.Letter(keys[0]).Replace(code,code.Insert(50,"\r\n> ")).ToLowerInvariant()+"Good luck","  Аня ");
            CheckThat(tester.Publisher==owner.Id&&tester.Pin==owner.Pin&&tester.KeyWaits&&tester.Shown=="Аня","the key is found in the whole letter");
            tester.Start();
            all(()=>tester.Name=="Аня"&&!tester.KeyWaits,"joined with a key, no ID was sent");
            var row=Row(owner,"Аня");
            CheckThat(row.Id==tester.Id&&row.Place==group.Name&&!row.Editor&&!keys[0].Free&&keys[0].Peer==tester.Id,"owner sees the new player in the group");
            CheckThat(tester.Roster.Length==0&&!tester.CanPublish&&tester.Place==group.Name,"a tester does not see the team");
            CheckThat(tester.Master.Offer==null&&tester.Visible.Length==1&&tester.Current.Key==trialKey,"only the branch of the group is offered, and it is chosen");
            CheckThat(Math.Abs((tester.Until-group.Until).TotalSeconds)<1&&!tester.Over&&!tester.Stale,"end date is known");
            CheckThat(tester.Valid>clock().AddDays(3)&&tester.Valid<=clock().AddDays(3).AddHours(6),"without a connection the game works for 3 days");
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"first install");tester.Apply();
            CheckThat(trial.SequenceEqual(File.ReadAllBytes(tester.Game+@"\UnityPlayer.dll"))&&(string)PassOf(tester).Attribute("id")==tester.Id&&PassOf(tester).Attribute("until")!=null&&PassOf(tester).Attribute("valid")!=null,"the pass lies next to the game");

            second.Join(code,"Второй");second.Start();
            all(()=>second.Rejected,"a used key is not accepted again");
            CheckThat(owner.Peers.Count==1&&second.Name==null,"a stranger stays outside");
            var forTeam=owner.Issue(owner.Groups[0],new[]{"Builder"})[0];
            editor.Join(owner.Code(forTeam),"");editor.Start();
            all(()=>editor.Name!=null&&!editor.KeyWaits,"a key for the team");
            CheckThat(editor.Name=="Новый игрок "+forTeam.Number&&editor.Until==DateTime.MaxValue&&editor.Valid==DateTime.MaxValue&&Station.Version(editor.Master.Offer)=="1"&&editor.Branches.Length==2,"the team has all branches and no end: "+editor.Name);

            editor.Rename("аня");all(()=>editor.NameRefused&&editor.Name!="аня","somebody else's name is refused");
            editor.Rename("Администратор");all(()=>!editor.NameWaits&&editor.NameRefused,"nobody can call themselves the administrator");
            Fails("invisible characters in a name",()=>editor.Rename("a\u202Eb"));Fails("long name",()=>editor.Rename(new string('a',33)));
            editor.Rename("Боря");all(()=>editor.Name=="Боря"&&Row(owner,"Боря").Id==editor.Id,"own name");
            editor.Rename("Борис");all(()=>owner.SeatOf(editor.Id).Was=="Боря","owner sees the previous name");
            owner.Member(editor.Id,"Борис Б.",true);all(()=>editor.Name=="Борис Б."&&!editor.NameRefused&&editor.CanPublish,"owner corrected the name and gave a role");
            Fails("two people with one name",()=>owner.Member(editor.Id,"Аня",true));
            Fails("a tester cannot publish",()=>owner.Member(tester.Id,"Аня",true));
            owner.Rename("Саша");all(()=>Row(editor,"Саша").Owner&&Row(editor,"Аня").Place==group.Name,"publisher sees the name of the owner and the groups");
            editor.Join(owner.Code(keys[2]),"");all(()=>editor.KeyRefused&&!editor.KeyWaits,"a key of testers does not take the role away");CheckThat(editor.CanPublish&&keys[2].Free,"the publisher and the key are untouched");

            foreach(var s in new[]{owner,tester,editor})s.Stop();
            string settings=File.ReadAllText(@"a\settings.xml");
            using(var again=new Station("a",true,engine)){
                CheckThat(again.Name=="Саша"&&again.Groups.Length==2&&again.Groups[1].Name==group.Name&&again.Groups[1].Branches.SequenceEqual(group.Branches)&&again.Tickets.Length==4&&again.GroupOf(tester.Id).Key==group.Key&&again.IsEditor(editor.Id),"groups, keys and names after a restart");
                again.Save();CheckThat(File.ReadAllText(@"a\settings.xml")==settings,"settings are the same after a restart");
                Fails("a used key cannot be deleted",()=>again.Void(again.Tickets[0]));again.Void(again.Tickets[2]);
                again.DropGroup(again.Groups[1]);CheckThat(again.Groups.Length==1&&again.Peers.Count==1&&again.Tickets.All(t=>t.Group==""),"a deleted group leaves with its people and keys");
            }
            using(var again=new Station("b",false,engine))CheckThat(again.Name=="Аня"&&again.Place==group.Name&&again.Until<DateTime.MaxValue&&again.Shown=="Аня","access of the player after a restart");
            // The profile is signed: a change is noticed.
            string file=@"b\Profiles\"+tester.Id+@"\release.xml";var doc=XElement.Load(file);
            doc.Element("data").Value=Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String((string)doc.Element("data"))).Replace("Аня","Оля")));doc.Save(file);
            Fails("a changed profile",()=>new Station("b",false,engine).Dispose());
        }
    }
    // The end of the access, days without a connection and another computer. All launchers live in the same moved time.
    static void Terms(string engine){
        var shift=TimeSpan.Zero;Func<DateTime> clock=()=>DateTime.UtcNow+shift;
        using(var owner=new Station("a",true,engine){Local=true,Port=34411,Clock=clock})
        using(var tester=new Station("b",false,engine){Local=true,Port=34412,Clock=clock})
        using(var editor=new Station("c",false,engine){Local=true,Port=34413,Clock=clock})
        using(var second=new Station("d",false,engine){Local=true,Port=34414,Clock=clock}){
            var trial=new byte[24*1024*1024];new Random(22).NextBytes(trial);Game("trial",trial);Game("src",new byte[1000]);
            Near(owner,tester,editor,second);var all=Together(owner,tester,editor,second);
            owner.Publish("src","1","");owner.Publish("trial","t1","","closed-test");string trialKey=owner.Find("closed-test").Key;
            var group=new Group{Name="Тест, январь",Until=clock().AddDays(30),Branches=new[]{trialKey}};owner.SaveGroup(group);
            Meet(owner,editor,"Builder");owner.Member(editor.Id,"Builder",true);
            tester.Join(owner.Code(owner.Issue(group,new[]{""})[0]),"Аня");owner.Start();tester.Start();editor.Start();
            all(()=>tester.Name=="Аня"&&editor.CanPublish&&editor.Linked,"a tester and a publisher are here");
            owner.Drops=tester.Drops=editor.Drops=0;
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"first install");tester.Apply();
            string cached=Path.Combine(tester.Cache,"UnityPlayer.dll");
            owner.Member(tester.Id,"Аня",false,false,group.Key,clock());
            all(()=>tester.Over&&Row(owner,"Аня").Ended,"access of one person is closed at once");
            Fails("download after the end",()=>tester.SetDownload(true));
            Func<string,bool> shared=key=>XElement.Load(@"a\Transport\config.xml").Elements("folder").Single(f=>(string)f.Attribute("id")=="bd-branch-"+key).Elements("device").Any(d=>(string)d.Attribute("id")==tester.Id);
            WaitFor(()=>!shared(trialKey),"the owner's network shares nothing with this person",10);
            trial[100]++;Game("trial",trial);File.WriteAllText(@"trial\pass.xml","somebody's pass");owner.Publish("trial","t2","","closed-test");
            CheckThat(!File.Exists(Path.Combine(owner.Find("closed-test").Cache,"pass.xml")),"a pass is never a part of a build");
            all(()=>Station.Version(tester.Offer)=="t2","the news still arrive");Thread.Sleep(3000);
            CheckThat(File.Exists(cached)&&tester.Current.Playable&&!tester.Current.Closed,"the installed game and the received files stay");
            owner.Member(tester.Id,"Аня",false,false,group.Key,null);
            all(()=>!tester.Over&&shared(trialKey),"access is open again");
            long before=tester.Received();tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"update after the pause");tester.Apply();
            CheckThat(tester.Received()-before<4*1048576&&trial.SequenceEqual(File.ReadAllBytes(tester.Game+@"\UnityPlayer.dll")),"only the difference is received: "+((tester.Received()-before)/1048576d).ToString("0.0")+" MB");
            CheckThat(owner.Drops+tester.Drops+editor.Drops+owner.Heals+tester.Heals+editor.Heals==0,"no connection was lost");

            owner.Stop();shift=TimeSpan.FromDays(2);tester.Poll();CheckThat(!tester.Stale,"two days without a connection");
            shift=TimeSpan.FromDays(4);tester.Poll();CheckThat(tester.Stale&&!tester.Over&&!editor.Stale,"after four days a tester has to go online, the team has not");
            owner.Start();all(()=>!tester.Stale,"one connection is enough");
            CheckThat((DateTime)PassOf(tester).Attribute("valid")>clock().AddDays(3),"the pass next to the game is fresh too");
            shift=TimeSpan.FromDays(31);all(()=>tester.Over&&!editor.Over,"the group has ended by itself");
            owner.SaveGroup(new Group{Key=group.Key,Name=group.Name,Until=clock().AddDays(7),Days=5,Branches=new[]{trialKey,""}});
            all(()=>!tester.Over&&tester.Valid>clock().AddDays(5)&&tester.Visible.Length==2&&Station.Version(tester.Master.Offer)=="1","the group is prolonged and gets one more branch");
            tester.Join(owner.Code(owner.Issue(owner.Groups[0],new[]{""})[0]),"");
            all(()=>tester.Place==""&&tester.Until==DateTime.MaxValue&&!tester.KeyWaits,"another key moves a player to another group");
            owner.Member(tester.Id,"Аня",false,false,group.Key,null);all(()=>tester.Place==group.Name,"and the owner moves them back");

            var fresh=owner.Reissue(tester.Id);second.Join(owner.Code(fresh),"");second.Start();
            all(()=>second.Name=="Аня"&&second.Place==group.Name&&!second.KeyWaits,"a new key moves the player to another computer");
            CheckThat(!owner.Peers.ContainsKey(tester.Id)&&owner.Peers.Count==2&&owner.Tickets.Count(t=>t.Peer==second.Id)==1&&owner.Tickets.All(t=>t.Peer!=tester.Id),"the old computer has left the list");
            // A stranger's program could send anything instead of the small report.
            string report=@"d\State\state.xml";second.Stop();
            using(var huge=File.Create(report))huge.SetLength(300*1048576L);
            second.Start();File.Delete(report);using(var huge=File.Create(report))huge.SetLength(300*1048576L);
            var place=new DirectoryInfo(@"a\States\"+second.Id);
            WaitFor(()=>{owner.Poll();return place.GetFiles().Any(f=>f.Length>1048576);},"a huge report begins",40);
            for(int i=0;i<4;i++){owner.Poll();Thread.Sleep(500);}
            CheckThat(owner.Peers.Count==2,"the owner stops receiving it");second.Stop();

        }
    }
    // A list of a hundred people: how long the administrator's launcher needs for its usual work.
    static void Crowd(string engine){
        using(var owner=new Station("a",true,engine){Local=true,Port=34431}){
            Game("src",new byte[1000000]);owner.Publish("src","1","");
            var group=new Group{Name="Crowd",Until=DateTime.UtcNow.AddDays(30)};owner.SaveGroup(group);
            var clock=Stopwatch.StartNew();
            for(int i=0;i<100;i++){string id=owner.Stranger(i);owner.Loopback[id]=34440;owner.Member(id,"Player "+i,false,false,group.Key);}
            Console.WriteLine("100 people added in "+clock.Elapsed.TotalSeconds.ToString("0.0")+" s");clock.Restart();
            owner.Issue(group,Station.Guests("100"));owner.Start();Console.WriteLine("network started in "+clock.Elapsed.TotalSeconds.ToString("0.0")+" s");
            var times=new List<double>();
            for(int i=0;i<12;i++){clock.Restart();owner.Poll();times.Add(clock.Elapsed.TotalMilliseconds);Thread.Sleep(1000);}
            Console.WriteLine("questions, ms: "+string.Join(" ",times.Select(t=>t.ToString("0"))));
            clock.Restart();owner.Member(owner.Stranger(5),"Another name",false);Console.WriteLine("a change of the list: "+clock.Elapsed.TotalSeconds.ToString("0.0")+" s");
            foreach(var p in Process.GetProcessesByName("syncthing"))using(p)if(p.StartTime>Process.GetCurrentProcess().StartTime)Console.WriteLine("engine "+p.WorkingSet64/1048576+" MB, processor "+p.TotalProcessorTime.TotalSeconds.ToString("0.0")+" s");
            CheckThat(times.Skip(3).Average()<700,"the launcher stays quick with 100 people");
        }
    }
    // The computer falls asleep, but its connections look alive. The engine is a pair of processes, the child does the work.
    [DllImport("ntdll.dll")]static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")]static extern int NtResumeProcess(IntPtr process);
    [DllImport("ntdll.dll")]static extern int NtQueryInformationProcess(IntPtr process,int kind,IntPtr[] info,int size,out int written);
    static void Freeze(Station s,bool asleep){
        int count=0;
        foreach(var p in Process.GetProcessesByName("syncthing"))using(p)try{
            var info=new IntPtr[6];
            if(NtQueryInformationProcess(p.Handle,0,info,6*IntPtr.Size,out _)!=0||(int)info[5]!=s.EngineId)continue;
            if(asleep)NtSuspendProcess(p.Handle);else NtResumeProcess(p.Handle);count++;
        }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        CheckThat(count==1,asleep?"the publisher's computer fell asleep":"the publisher's computer woke up");
    }
    // A publisher sends a build and everything goes wrong. Both sides have to notice it and to finish the transfer.
    static void Sending(string engine){
        using(var owner=new Station("a",true,engine){Local=true,Port=34381,Patience=7,Grace=3})
        using(var editor=new Station("b",false,engine){Local=true,Port=34382,Limit=12000,Patience=7,Grace=3}){
            var bytes=new byte[30*1024*1024];var random=new Random(4);random.NextBytes(bytes);Game("src",bytes);
            using(var big=File.Create(@"src\BigDig_Data\big.resS"))for(int i=0;i<8;i++){random.NextBytes(bytes);big.Write(bytes,0,bytes.Length);}
            Meet(owner,editor,"Builder");owner.Member(editor.Id,"Builder",true);owner.Start();editor.Start();
            string ready=null;
            Func<Station,Delivery> look=s=>s.Deliveries.SingleOrDefault()??new Delivery{Build="-"};
            Func<Station,string> show=s=>look(s).Build+" "+look(s).Step+" "+look(s).Percent+"%";
            string before="";
            Action<Func<bool>,string,int> both=(done,name,time)=>WaitFor(()=>{
                if(owner.Running)ready=owner.Poll();if(editor.Running)editor.Poll();
                string now="   owner: "+show(owner)+"   publisher: "+show(editor);if(now!=before)Console.WriteLine(before=now);
                return done();},name,time);
            both(()=>editor.CanPublish,"publisher profile",40);
            CheckThat(owner.Deliveries.Length==0&&editor.Deliveries.Length==0,"nothing is shown before an upload");
            editor.Publish("src","1","","rope");
            CheckThat(!File.Exists(Path.Combine(editor.Destination,editor.Grant,"submission.xml"))&&editor.Pending!=null,"the list of files waits until the files are read");
            both(()=>look(owner).Percent>=20&&look(editor).Percent>=20,"both see the progress inside a large file",40);
            CheckThat(look(owner).Build=="rope 1"&&look(editor).Build=="rope 1"&&Math.Abs(look(owner).Percent-look(editor).Percent)<=25&&!look(owner).Broken&&!look(editor).Broken,"both know the build and there is no false alarm");
            editor.Crash();both(()=>look(owner).Step==Step.Lost,"owner sees that the publisher is gone",20);
            int kept=look(owner).Percent;CheckThat(kept>=20,"the received part is kept: "+kept+"%");
            editor.Start();both(()=>look(owner).Step==Step.Moving&&look(owner).Percent>kept,"the transfer continues by itself",40);
            owner.Stop();both(()=>look(editor).Step==Step.Lost,"publisher sees that the owner is gone",20);
            owner.Start();kept=look(owner).Percent;both(()=>owner.Linked&&look(editor).Step==Step.Moving&&look(owner).Percent>kept,"both are together again",40);
            both(()=>look(editor).Percent>30&&Math.Abs(look(owner).Percent-look(editor).Percent)<=25,"the publisher's percentage grows again",25);
            Freeze(editor,true);
            try{WaitFor(()=>{owner.Poll();return look(owner).Step==Step.Stuck;},"owner sees a connection without data",25);}finally{Freeze(editor,false);}
            owner.Retry(look(owner));both(()=>!look(owner).Broken&&!look(editor).Broken,"the button on the owner's side",40);
            both(()=>ready==editor.Id,"the whole build is here",60);CheckThat(look(owner).Step==Step.Checking,"owner checks it");
            string here=Path.Combine(owner.Destination,editor.Grant,"UnityPlayer.dll");
            Action spoil=()=>{using(var f=new FileStream(here,FileMode.Open,FileAccess.ReadWrite)){f.Position=1000;f.WriteByte(7);f.WriteByte(8);f.WriteByte(9);}};
            Func<string> accept=()=>{try{owner.AcceptUpload(editor.Id);return "";}catch(IOException e){return e.Message;}};
            File.Delete(here);CheckThat(owner.Poll()==null,"a build without a file is not checked");
            both(()=>ready==editor.Id&&File.Exists(here),"the missing file is received again",60);
            spoil();CheckThat(accept().Contains("скачиваем его заново"),"a damaged file is found");
            both(()=>ready==editor.Id,"and received again without questions",60);
            spoil();string why=accept();CheckThat(why.EndsWith("повреждён"),"the second time the build is refused: "+why);
            both(()=>look(owner).Step==Step.Refused&&look(editor).Step==Step.Refused&&look(editor).Reason=="damaged","both sides know that",30);
            CheckThat(ready==null,"a refused build is not checked in a circle");
            owner.Retry(look(owner));both(()=>ready==editor.Id,"the owner's button receives the file again",60);
            CheckThat(accept()==""&&owner.Branches.Any(b=>b.Name=="rope"&&Station.Version(b.Offer)=="1"),"the build is published");
            both(()=>editor.Pending==null&&owner.Deliveries.Length==0&&editor.Deliveries.Length==0,"nothing is left on the screen",30);
            // Now the publisher presses the button.
            File.WriteAllText(@"src\BigDig.exe","dummy 2");editor.Limit=0;editor.Publish("src","2","","rope");
            here=Path.Combine(owner.Destination,editor.Grant,"BigDig.exe");
            both(()=>ready==editor.Id,"second build",60);
            foreach(int turn in new[]{1,2}){File.WriteAllText(here,"dummy X");accept();if(turn==1)both(()=>ready==editor.Id,"received again",40);}
            both(()=>look(editor).Step==Step.Refused,"publisher sees the refusal",30);
            editor.Retry(look(editor));both(()=>ready==editor.Id,"the publisher's button sends it again",40);
            string last=accept();if(last!=""){both(()=>ready==editor.Id,"the damaged copy is replaced",40);last=accept();}
            CheckThat(last=="","the second build is published");both(()=>editor.Pending==null,"receipt",30);
        }
    }
    // A real build of several gigabytes. The connection must survive the long checks of files.
    static void Full(string engine,string source){
        using(var owner=new Station("a",true,engine){Local=true,Port=34361})
        using(var tester=new Station("b",false,engine){Local=true,Port=34362}){
            Meet(owner,tester,"Guest");owner.Member(tester.Id,"Guest",false);owner.Start();tester.Start();
            WaitFor(()=>{owner.Poll();tester.Poll();return owner.Linked&&tester.Linked;},"connection");
            owner.Drops=tester.Drops=0;int errors=0,streak=0,worst=0;var percents=new HashSet<int>();
            Func<Station,string> poll=s=>{try{var c=s.Poll();streak=0;return c;}catch(Exception){errors++;worst=Math.Max(worst,++streak);return null;}};
            for(int version=1;version<3;version++){
                var clock=Stopwatch.StartNew();owner.Publish(source,version.ToString(),"");Console.WriteLine("published in "+clock.Elapsed.TotalSeconds.ToString("0")+" s");
                WaitFor(()=>{poll(owner);poll(tester);return Station.Version(tester.Offer)==version.ToString();},"build "+version+" is offered",300);
                long before=tester.Received();tester.SetDownload(true);
                WaitFor(()=>{poll(owner);var p=Row(owner,"Guest");if(p.Loading&&p.Percent>=0)percents.Add((int)p.Percent);return poll(tester)=="apply";},"build "+version+" is downloaded",400);
                Console.WriteLine("received MB "+(tester.Received()-before)/1048576);
                clock.Restart();tester.Apply();Console.WriteLine("installed in "+clock.Elapsed.TotalSeconds.ToString("0")+" s");
                WaitFor(()=>{poll(owner);poll(tester);return Row(owner,"Guest").Version==version.ToString();},"owner sees build "+version);
            }
            Console.WriteLine("download percents seen by the owner: "+string.Join(" ",percents.OrderBy(x=>x)));
            Console.WriteLine("poll errors "+errors+", longest streak "+worst);
            CheckThat(owner.Drops+tester.Drops+owner.Heals+tester.Heals==0,"no connection was lost");
        }
    }
    // A relay or a VPN that does not tell the owner that the player's process is gone.
    sealed class DeafRelay {
        readonly TcpListener listener;readonly int target;
        public DeafRelay(int port,int target){this.target=target;listener=new TcpListener(IPAddress.Loopback,port);listener.Start();new Thread(Accept){IsBackground=true}.Start();}
        static readonly List<TcpClient> open=new List<TcpClient>();
        void Accept(){while(true){var inner=listener.AcceptTcpClient();var outer=new TcpClient();outer.Connect(IPAddress.Loopback,target);lock(open){open.Add(inner);open.Add(outer);}Pump(inner,outer,false);Pump(outer,inner,true);}}
        // The owner's half keeps swallowing data after the player's half has gone.
        static void Pump(TcpClient from,TcpClient to,bool close){
            new Thread(()=>{
                var buffer=new byte[65536];int n;
                try{
                    while((n=from.GetStream().Read(buffer,0,buffer.Length))>0)
                        try{to.GetStream().Write(buffer,0,n);}catch(IOException){}catch(InvalidOperationException){}
                }catch(IOException){}catch(InvalidOperationException){}
                if(close)to.Close();
            }){IsBackground=true}.Start();
        }
    }
    static void Ghost(string engine,bool repaired){
        int port=repaired?34321:34331;
        new DeafRelay(port+5,port);
        using(var owner=new Station("a",true,engine){Local=true,Port=port,Watchdog=repaired})
        using(var tester=new Station("b",false,engine){Local=true,Port=port+1}){
            var bytes=new byte[8*1024*1024];new Random(7).NextBytes(bytes);Game("src",bytes);
            Meet(owner,tester,"Guest");
            owner.Loopback[tester.Id]=port+9;tester.Loopback[owner.Id]=port+5; // only the player can call
            owner.Member(tester.Id,"Guest",false);owner.Publish("src","1","notes");
            owner.Start();tester.Start();
            WaitFor(()=>{owner.Poll();tester.Poll();return Station.Version(tester.Offer)=="1"&&owner.Linked;},"first connection");
            tester.Crash();Thread.Sleep(1500);owner.Poll();
            CheckThat(owner.Linked,"owner still keeps the dead connection");
            tester.SetDownload(true);tester.Start();
            if(repaired){WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"install after the lost goodbye",60);CheckThat(owner.Heals>0,"dead connection was dropped");}
            else{
                bool worked=false;var clock=Stopwatch.StartNew();
                while(clock.Elapsed.TotalSeconds<50&&!worked){owner.Poll();worked=tester.Poll()=="apply";Thread.Sleep(400);}
                CheckThat(!worked,"without the watchdog the player is stuck for at least 50 s");
            }
        }
    }
    // Real discovery and relay servers. The owner restarts and receives another relay.
    static void Relay(string engine,bool repaired){
        using(var owner=new Station("a",true,engine){RelayOnly=true})
        using(var tester=new Station("b",false,engine){RelayOnly=true,Watchdog=repaired}){
            var bytes=new byte[1024*1024];new Random(7).NextBytes(bytes);Game("src",bytes);
            tester.Connect(owner.Invite);owner.Member(tester.Id,"Guest",false);owner.Publish("src","1","notes");
            owner.Start();tester.Start();
            WaitFor(()=>{owner.Poll();tester.Poll();return Station.Version(tester.Offer)=="1";},"first connection through a relay",400);
            owner.Stop();owner.Start();
            Thread.Sleep(1500);tester.Poll();
            WaitFor(()=>{owner.Poll();tester.Poll();return tester.Linked&&owner.Linked;},"connection after the owner restarted",420);
            tester.SetDownload(true);WaitFor(()=>{owner.Poll();return tester.Poll()=="apply";},"install through a relay",120);
        }
    }
}
}
