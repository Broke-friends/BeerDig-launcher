using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Linq;
using System.Xml.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace BigDig {
class Window:Form {
    enum Page { Home, Team, Member, Build, Profile, News, Branches, Join, Group, Keys, Issue }
    const int W=1024,H=598,Rows=5;
    readonly Station s;
    readonly Bitmap cover,shade,logo;
    readonly Timer timer=new Timer{Interval=2200};
    readonly bool preview;
    bool working,polling,closing,editor;
    string notice="",selection="",pending="",postponed="";
    bool offered;
    int offset,failures;
    string drawn="",space="";
    Page page;
    Point? drag; // where the header was taken, empty while the window is not being moved
    ActionKey profile,cta,again,hide,stopDownload,removeGame;
    Branch installing;
    System.Threading.CancellationTokenSource installStop;
    bool confirmingRemoval;
    string hidden="",alarm=""; // failures that the user has closed and has been told about
    string folder="",version="",changelog="",line=Station.MainName;
    TextBox inputId,inputName,source,release,notes,target,inputUntil,inputDays,inputKey,guests;
    string place=""; // the name of the group on the team page
    string typedKey="",typedName="",typedUntil="",typedId="",typedPlace=""; // survive when a page is drawn again
    Group draft;
    bool told;
    internal bool Founding { get; private set; } // the player wants to create a team instead of joining one
    internal static Action<string> Copy=text=>Clipboard.SetText(text); // the tests leave the clipboard alone
    public Window(Station station,bool demo){
        s=station;preview=demo;
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
        ClientSize=new Size(W,H);BackColor=Art.Bg;DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;
        KeyPreview=true;Text="BigDig";
        cover=Art.Landscape(W,H,false);shade=Art.Landscape(W,H,true);logo=Art.Resource("Logo.png");
        if(File.Exists(Path.Combine(s.Root,"source.txt")))folder=File.ReadAllText(Path.Combine(s.Root,"source.txt"));
        version=DateTime.Now.ToString("yyyy.MM.dd-HHmm");
        if(!s.Host)pending=s.Pending;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        s.Report=msg=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>Say(msg)));};
        MouseDown+=(o,e)=>drag=e.Button==MouseButtons.Left&&e.Y<82?e.Location:(Point?)null;
        MouseMove+=(o,e)=>{if(drag is Point start&&e.Button==MouseButtons.Left)Location=new Point(Cursor.Position.X-start.X,Cursor.Position.Y-start.Y);};
        MouseUp+=(o,e)=>drag=null;MouseCaptureChanged+=(o,e)=>{if(!Capture)drag=null;};
        KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape&&!working)Go(Above(page));};
        MouseWheel+=(o,e)=>Turn(-Math.Sign(e.Delta));
        timer.Tick+=async(o,e)=>{var look=LookForUpdate();await Poll();await look;};
        Shown+=async(o,e)=>{
            Go(Page.Home);
            if(preview)return;
            if(!s.Local){
                try{
                    NetworkChange.NetworkAddressChanged+=s.NetworkChanged;
                    Disposed+=(sender,args)=>NetworkChange.NetworkAddressChanged-=s.NetworkChanged;
                }catch(NetworkInformationException){} // the regular connection checks still run
            }
            await Work(()=>s.Start(),"");
            timer.Start();
        };
        FormClosing+=async(o,e)=>{
            if(closing)return;
            e.Cancel=true;
            if(working){Say(L("Дождись завершения операции","Wait until the operation is finished"));return;}
            if(!restarting&&e.CloseReason==CloseReason.UserClosing&&Unfinished is Delivery d&&!Confirm(Amount(d)+L(". Если закрыть лаунчер, передача остановится и продолжится, когда он снова откроется.",". If you close the launcher, the transfer stops and continues when it is opened again."),L("Сборка передана не целиком","The build is not complete yet"),L("Закрыть","Close")))return;
            if(working||closing)return;
            timer.Stop();working=true;Say(L("Завершаем передачу…","Finishing the transfer…"));
            while(polling)await Task.Delay(60);
            try{await Task.Run(()=>s.Stop());closing=true;BeginInvoke((Action)Close);}
            catch(Exception ex){working=false;timer.Start();Say(ex.Message);}
        };
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Art.Corners(this,18);}
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();cover.Dispose();shade.Dispose();logo.Dispose();}
        base.Dispose(disposing);
    }
    // These pages keep the line below for the answers to their own buttons.
    bool Bare=>page==Page.Member||page==Page.Group||page==Page.Issue||page==Page.Keys;
    static Page Above(Page page)=>page==Page.Member||page==Page.Group||page==Page.Keys?Page.Team:page==Page.Issue?Page.Keys:Page.Home;
    void Say(string text){notice=text;Invalidate();}
    bool restarting;
    // The transfer that is shown: a failure is more important than a transfer that goes well.
    ActionKey cancel,nextUpload,publishButton;
    string selectedUpload="";
    Delivery localJob,shown;
    System.Threading.CancellationTokenSource jobStop;
    Delivery Parcel=>localJob??s.Deliveries.FirstOrDefault(d=>selectedUpload!=""&&d.Peer==selectedUpload&&Key(d)!=hidden)
        ??s.Deliveries.FirstOrDefault(d=>d.Broken&&Key(d)!=hidden)??s.Deliveries.FirstOrDefault(d=>!d.Broken);
    void NextUpload(){
        var list=s.Deliveries;
        if(working||list.Length<2)return;
        hidden="";
        selectedUpload=list[(Array.FindIndex(list,x=>x.Peer==shown?.Peer)+1)%list.Length].Peer;
        RefreshHome();
    }
    void RefreshTransfer(){
        if(publishButton!=null)publishButton.Enabled=!working&&(s.Host||s.Deliveries.Length==0);
        if(cancel==null||cancel.IsDisposed)return;
        var list=s.Deliveries;
        if(list.Length<2)selectedUpload="";
        var d=shown=Parcel;
        again.Visible=hide.Visible=!working&&d?.Broken==true;
        nextUpload.Visible=!working&&list.Length>1&&d!=null;
        if(nextUpload.Visible)nextUpload.Text=(Array.FindIndex(list,x=>x.Peer==d.Peer)+1)+"/"+list.Length+" ›";
        cancel.Visible=localJob!=null||d!=null&&d.Request!=""&&(d.Incoming||d.Managed&&(d.Phase==""||d.Step==Step.Refused));
        cancel.Enabled=localJob!=null?!jobStop.IsCancellationRequested:!working;
        cancel.Text=localJob!=null&&jobStop.IsCancellationRequested?L("Отменяем…","Cancelling…"):
            s.Host?L("Отменить приём","Cancel transfer"):L("Отменить отправку","Cancel upload");
        if(d!=null&&page==Page.Home){
            cancel.Top=Top2+(d.Broken?98:nextUpload.Visible?12:34);
            nextUpload.Top=Top2+(d.Broken?98:54);
            nextUpload.Left=d.Broken?683:853;
        }
    }
    async void CancelTransfer(){
        if(localJob!=null){jobStop.Cancel();RefreshTransfer();return;}
        var job=shown;
        if(working||job==null)return;
        await Work(()=>s.CancelUpload(job),s.Host?L("Приём сборки отменён","Incoming build cancelled"):
            L("Передача остановлена. Ждём подтверждения отмены","Upload stopped. Waiting for cancellation confirmation"));
    }
    async Task<bool> TransferWork(Delivery job,Action<System.Threading.CancellationToken> run,string ok){
        if(working)return false;
        using(var stop=new System.Threading.CancellationTokenSource()){
            jobStop=stop;localJob=job;
            try{return await Work(()=>run(stop.Token),ok);}
            finally{localJob=null;jobStop=null;RefreshHome();}
        }
    }
    Delivery Unfinished=>s.Deliveries.FirstOrDefault(d=>d.Phase!="cancel"&&(d.Incoming?d.Step==Step.Moving:d.Step!=Step.Checking&&d.Step!=Step.Refused));
    static string Key(Delivery d)=>d.Peer+d.Build+d.Step;
    static string Gib(long bytes)=>(bytes/1073741824d).ToString("0.0");
    static string Amount(Delivery d)=>(d.Incoming?L("Получено ","Received "):L("Отправлено ","Sent "))+Gib(d.Done)+L(" из "," of ")+Gib(d.Total)+L(" ГиБ"," GiB")+"   ·   "+d.Percent+"%";
    static string Head(Delivery d){
        if(d.Phase=="cancel")return L("Отправка остановлена","Upload stopped");
        string build=d.Build==""?L("новая сборка","a new build"):d.Build;
        if(d.Incoming)switch(d.Step){
            case Step.Checking:return L("Проверяем сборку от ","Checking the build from ")+d.Name;
            case Step.Lost:return L("Сбой: сборка от ","Failed: the build from ")+d.Name+L(" не дошла"," has not arrived");
            case Step.Stuck:return L("Сбой: сборка от ","Failed: the build from ")+d.Name+L(" не приходит"," is not coming");
            case Step.Disk:return L("Сбой: мало места для сборки от ","Failed: not enough space for the build from ")+d.Name;
            case Step.Refused:return L("Сбой: сборка от ","Failed: the build from ")+d.Name+L(" не принята"," was not accepted");
            default:return d.Name+L(" отправляет: "," is sending: ")+build;
        }
        switch(d.Step){
            case Step.Preparing:return L("Готовим к отправке: ","Preparing to send: ")+build;
            case Step.Checking:return L("Отправлено, администратор проверяет","Sent, the administrator is checking");
            case Step.Lost:return L("Сбой отправки: нет связи с администратором","Sending failed: no connection to the administrator");
            case Step.Stuck:return L("Сбой отправки: данные не идут","Sending failed: no data is moving");
            case Step.Disk:return L("Сбой отправки: у администратора мало места","Sending failed: the administrator's disk is full");
            case Step.Refused:return L("Сбой: администратор не принял сборку","Failed: the administrator did not accept the build");
            default:return L("Отправляем: ","Sending: ")+build;
        }
    }
    static string Hint(Delivery d){
        if(d.Phase=="cancel")return L("Подтверждение придёт после подключения к администратору","Waiting for the administrator to confirm cancellation");
        switch(d.Step){
            case Step.Lost:return d.Incoming?L("Продолжится само, когда лаунчер там снова будет в сети","It continues when their launcher is online again"):L("Проверь интернет. Когда связь вернётся, отправка продолжится","Check the internet. Sending continues when the connection is back");
            case Step.Stuck:return L("Связь есть, но файлы стоят. Нажми «Повторить»","There is a connection, but no progress. Press \"Try again\"");
            case Step.Disk:return d.Incoming?L("Освободи место на диске и нажми «Повторить»","Free some disk space and press \"Try again\""):L("Попроси освободить место на диске и нажми «Повторить»","Ask them to free some space, then press \"Try again\"");
            case Step.Refused:return d.Incoming?L("Нажми «Повторить». Не поможет — сборку нужно опубликовать заново","Press \"Try again\". If it fails, the build must be published again"):L("Нажми «Повторить», чтобы отправить ещё раз","Press \"Try again\" to send it once more");
            case Step.Checking:return d.Incoming?"":L("Дождись надписи «Сборка опубликована»","Wait until it says \"The build is published\"");
            default:return d.Incoming?L("Не закрывай лаунчер, пока сборка не придёт","Keep the launcher open until the build arrives"):L("Не закрывай лаунчер до надписи «Сборка опубликована»","Keep the launcher open until it says \"The build is published\"");
        }
    }
    static string Detail(Delivery d){
        if(d.Step!=Step.Refused)return d.Step==Step.Preparing?L("Лаунчер читает файлы","The launcher is reading the files"):Amount(d);
        if(d.Incoming)return d.Reason;
        return d.Reason=="disk"?L("Там закончилось место на диске","Their disk is full"):d.Reason=="damaged"?L("Файл дошёл повреждённым","A file arrived damaged"):L("Там не удалось собрать файлы","The files could not be put together there");
    }
    async void Retry(){
        var d=Parcel;
        if(d==null||!await Work(()=>s.Retry(d),""))return;
        if(!s.Host)pending=s.Pending;
        alarm="";Say(L("Пробуем снова…","Trying again…"));
    }
    // Tells about a new failure once, also when the window is behind the game.
    void Alarm(){
        var d=Parcel;string now=d!=null&&d.Broken?Key(d):"";
        if(now!=alarm&&now!=""&&!preview)Art.Call(this);
        if(notice==L("Пробуем снова…","Trying again…"))notice="";
        alarm=now;
        if(s.Deliveries.All(x=>!x.Broken))hidden="";
    }
    string UserName=>Station.Called(s.Shown)??L("Профиль","Profile");
    bool Barred=>s.Over||s.Stale;
    string UserRole=>s.Host?L("Управление командой","Manages the team"):s.Name==null?L("Скопировать ID","Copy ID"):Station.Role(s.CanPublish);
    bool Has(Branch b)=>b.Installed!=null&&(preview||b.Playable);
    bool NeedsUpdate=>s.Current.Outdated;
    bool Installed=>Has(s.Current);
    static string PauseTitle(Branch b)=>b.Paused?L("Продолжить","Resume"):L("Пауза","Pause");
    string MainTitle=>installing==s.Current?L("Установка…","Installing…"):s.Download?PauseTitle(s.Current):!Installed?L("Установить","Install"):NeedsUpdate?L("Обновить","Update"):L("Играть","Play");
    void RefreshDownload(){
        if(stopDownload==null)return;
        bool applying=installing==s.Current;
        stopDownload.Visible=applying||s.Download;
        stopDownload.Enabled=applying?!installStop.IsCancellationRequested:!working;
        stopDownload.Text=applying?(installStop.IsCancellationRequested?L("Отменяем…","Cancelling…"):L("Отменить установку","Cancel install")):L("Отменить загрузку","Cancel download");
        removeGame.Visible=!applying&&!s.Download&&(s.Current.Installed!=null||!s.Host&&s.Current.Cached);
        removeGame.Enabled=!working;
    }
    void RefreshHome(){
        if(profile!=null&&!profile.IsDisposed){profile.Text=UserName;profile.Subtitle=UserRole;profile.Invalidate();}
        if(cta!=null&&!cta.IsDisposed){
            cta.Text=MainTitle;
            cta.Enabled=!working&&!Barred&&(s.Download||!s.Planning(s.Current)&&(Installed||s.Offer!=null));
        }
        RefreshDownload();RefreshTransfer();
        Invalidate();
    }
    ActionKey ButtonAt(string title,int x,int y,int w,int h,Action click,bool primary=false,bool onPhoto=false){
        var b=new ActionKey{Left=x,Top=y,Width=w,Height=h,Text=title,Primary=primary,Header=onPhoto?(page==Page.Home?cover:shade):null,Font=new Font("Segoe UI",14,FontStyle.Bold,GraphicsUnit.Pixel)};
        b.Click+=(o,e)=>{try{click();}catch(Exception ex){Say(ex.Message);}};
        Controls.Add(b);return b;
    }
    TextBox FieldAt(string value,int x,int y,int w,int h,string hint="",bool multi=false){
        var f=new Field(w,h,value,multi,hint){Left=x,Top=y};Controls.Add(f);return f.Edit;
    }
    void Navigate(Page next){
        if(working)return;
        selection="";editor=false;notice="";
        if(page==Page.Branches||next==Page.Branches||page==Page.Keys||next==Page.Keys)offset=0;
        Go(next);
    }
    bool Outside=>!s.Host&&!preview&&string.IsNullOrEmpty(s.Publisher);
    void Go(Page next){
        if(page==Page.Build&&source!=null&&!source.IsDisposed){folder=source.Text;version=release.Text;changelog=notes.Text;line=target.Text;}
        if(page==Page.Join&&inputKey!=null&&!inputKey.IsDisposed){typedKey=inputKey.Text;typedName=inputName.Text;}
        // One program for everybody. The rights decide which tabs are visible.
        if((next==Page.Build||next==Page.Team)&&!s.CanPublish||(next==Page.Member||next==Page.Group||next==Page.Keys||next==Page.Issue)&&!s.Host||next==Page.Join&&s.Host)next=Page.Home;
        bool outside=Outside;
        if(outside)next=Page.Join; // without a team there is nothing else to show
        page=next;drawn=Look();SuspendLayout();
        foreach(Control c in Controls.Cast<Control>().ToArray())c.Dispose();
        cta=again=hide=cancel=nextUpload=publishButton=stopDownload=removeGame=null;
        profile=ButtonAt(UserName,27,15,233,52,()=>Navigate(page==Page.Profile?Page.Home:Page.Profile),false,true);
        profile.Profile=true;profile.Subtitle=UserRole;profile.AccessibleName=L("Профиль и ID","Profile and ID");profile.Visible=!outside;
        if(s.CanPublish){
            ButtonAt(L("Игра","Game"),306,20,104,40,()=>Navigate(Page.Home),page==Page.Home,true).Plain=true;
            ButtonAt(L("Команда","Team"),418,20,126,40,()=>Navigate(Page.Team),page==Page.Team||Above(page)==Page.Team||page==Page.Issue,true).Plain=true;
            ButtonAt(L("Публикация","Publishing"),552,20,151,40,()=>Navigate(Page.Build),page==Page.Build,true).Plain=true;
        }
        // The language is taken from Windows until the player chooses another one.
        if(page!=Page.Member&&page!=Page.Group&&page!=Page.Issue)ButtonAt(Russian?"RU":"EN",W-157,21,44,37,()=>{if(working)return;Russian=!Russian;if(!preview)File.WriteAllText(Path.Combine(s.Root,"language.txt"),Russian?"ru":"en");notice="";Go(page);},false,true).Chrome=true;
        ButtonAt("–",W-107,21,39,37,()=>WindowState=FormWindowState.Minimized,false,true).Chrome=true;
        ButtonAt("×",W-62,21,39,37,Close,false,true).Chrome=true;
        switch(page){
            case Page.Home:
                cta=ButtonAt(MainTitle,48,H-109,276,65,MainAction,true,true);cta.Hero=true;
                if(!s.Host&&s.Name==null)ButtonAt(L("Ввести ключ","Enter a key"),340,H-101,190,49,()=>Navigate(Page.Join),false,true);
                else if(s.Visible.Length>1)ButtonAt(L("Ветка:  ","Branch:  ")+s.Current.Name+"   ▾",340,H-101,268,49,()=>Navigate(Page.Branches),false,true);
                stopDownload=ButtonAt("",s.Visible.Length>1||!s.Host&&s.Name==null?624:340,H-101,198,49,()=>CancelDownload(s.Current),false,true);
                removeGame=ButtonAt(L("Удалить сборку","Remove build"),810,H-101,166,49,()=>RemoveGame(s.Current),false,true);
                Offer(88);
                break;
            case Page.Profile:
                inputName=FieldAt(Station.Called(s.Shown)??"",231,240,392,40,L("Как тебя называть","Your name"));inputName.MaxLength=32;
                ButtonAt(L("Сохранить","Save"),634,240,157,40,Rename);
                ButtonAt(L("Копировать ID","Copy ID"),231,376,250,47,()=>{Copy(s.Id);Say(L("ID скопирован","ID copied"));},true);
                ButtonAt(L("Назад","Back"),492,376,132,47,()=>Navigate(Page.Home));
                if(Installed&&!Barred&&!s.Download)ButtonAt(L("Восстановить","Repair"),634,376,157,47,()=>Download(true));
                if(s.Host)ButtonAt(L("Архив игрока","Player archive"),231,433,250,44,Pack);
                if(s.Host&&(s.Vpn!=""||!s.Bypass))ButtonAt(s.Bypass?L("Мимо VPN: да","Past the VPN: on"):L("Мимо VPN: нет","Past the VPN: off"),634,433,157,44,ToggleBypass);
                if(!s.Host)ButtonAt(L("Ввести ключ","Enter a key"),231,433,250,44,()=>Navigate(Page.Join));
                if(!s.Host&&!string.IsNullOrWhiteSpace(Station.Notes(s.Offer)))
                    ButtonAt(L("Что нового","What's new"),634,433,157,44,()=>Navigate(Page.News));
                break;
            case Page.News:
                FieldAt(Station.Notes(s.Offer).Replace("\r\n","\n").Replace("\n",Environment.NewLine),230,218,564,157,"",true).ReadOnly=true;
                ButtonAt(L("Назад","Back"),230,391,180,42,()=>Navigate(Page.Home),true);
                break;
            case Page.Team:
                TeamControls();break;
            case Page.Branches:
                BranchControls();break;
            case Page.Member:
                MemberControls();break;
            case Page.Group:
                GroupControls();break;
            case Page.Keys:
                KeyControls();break;
            case Page.Issue:
                guests=FieldAt("",231,214,562,168,"",true);
                ButtonAt(L("Создать","Create"),231,452,230,47,IssueKeys,true);
                ButtonAt(L("Назад","Back"),472,452,132,47,()=>Navigate(Page.Keys));
                break;
            case Page.Join:
                inputKey=FieldAt(typedKey,231,214,562,92,"",true);inputKey.MaxLength=20000;
                ButtonAt(L("Вставить","Paste"),693,178,100,30,()=>inputKey.Text=Clipboard.GetText());
                inputName=FieldAt(typedName!=""?typedName:s.Shown??"",231,342,276,40,L("Как тебя называть","Your name"));inputName.MaxLength=32;
                ButtonAt(L("Войти","Join"),231,452,230,47,JoinTeam,true);
                if(outside){ButtonAt(L("Создать свою команду","Create my own team"),563,452,230,47,Found);Offer(21);}
                else ButtonAt(L("Назад","Back"),472,452,132,47,()=>Navigate(Page.Home));
                break;
            case Page.Build:
                source=FieldAt(folder,68,227,721,43,L("Выбери папку с BigDig.exe","Choose the folder with BigDig.exe"));
                ButtonAt(L("Выбрать","Choose"),800,227,156,43,Pick);
                release=FieldAt(version,68,320,228,45,L("Номер сборки","Build number"));
                notes=FieldAt(changelog,316,320,640,120,"",true);notes.MaxLength=4096;
                target=FieldAt(line,68,397,180,43,Station.MainName);target.MaxLength=40;
                ButtonAt("▾",256,399,40,39,PickBranch);
                publishButton=ButtonAt(L("Опубликовать","Publish"),68,460,238,53,Publish,true);
                ButtonAt(L("Папка игры","Game folder"),320,460,158,53,()=>Process.Start("explorer.exe","\""+(s.Host?s.Cache:s.Root)+"\""));
                break;
        }
        // On the main page these buttons stand on the card of the transfer, on the others in the line below.
        if(s.CanPublish&&!Bare){
            bool home=page==Page.Home;int y=home?Top2+14:545;
            cancel=ButtonAt("",home?753:792,y,184,home?34:31,CancelTransfer,false,!home);
            nextUpload=ButtonAt("",home?853:508,y,65,home?34:31,NextUpload,false,!home);
            nextUpload.AccessibleName=L("Следующая отправка","Next upload");
            again=ButtonAt(L("Повторить","Try again"),home?812:580,y,home?122:110,home?34:31,Retry,true,!home);
            hide=ButtonAt(L("Скрыть","Hide"),home?812:696,home?y+42:y,home?122:90,home?34:31,()=>{if(Parcel?.Broken==true)hidden=Key(Parcel);RefreshHome();},false,!home);
            again.Visible=hide.Visible=false;
        }
        ResumeLayout();RefreshHome();
    }
    // News about the launcher. Without a team there are no tabs, so it takes their place.
    void Offer(int y){
        offered=HasUpdate;if(!offered)return;
        ButtonAt(L("Обновить","Update"),612,y,122,36,UpdateLauncher,true);
        ButtonAt(L("Позже","Later"),742,y,86,36,()=>{postponed=s.Update;Go(Page.Home);});
    }
    int Top2=>offered?142:80; // the card of the transfer is below the news about the launcher
    void Pack(){
        using(var d=new SaveFileDialog{FileName="BigDigLauncher.zip",Filter="ZIP|*.zip",OverwritePrompt=true}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            string dest=d.FileName,program=AppDomain.CurrentDomain.BaseDirectory;
            if(dest.StartsWith(s.Root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException(L("Выбери другую папку","Choose another folder"));
            _=Work(()=>s.PackClient(program,dest),L("Архив игрока готов","The player archive is ready"));
        }
    }
    bool HasUpdate=>s.Update!=""&&s.Update!=postponed;
    internal static string LaunchArguments=""; // only for the update test
    internal static TimeSpan LookEvery=TimeSpan.FromMinutes(5); // GitHub allows 60 questions an hour from one address
    DateTime nextLook;
    async Task LookForUpdate(){
        if(working||closing||DateTime.UtcNow<nextLook)return;
        nextLook=DateTime.UtcNow+LookEvery;
        await Task.Run(()=>s.CheckUpdate());
        if(working||closing||page!=Page.Home&&!Outside||offered==HasUpdate)return;
        // Somebody may be typing on this page right now.
        bool key=page==Page.Join&&inputKey.Focused,name=page==Page.Join&&inputName.Focused;int at=key?inputKey.SelectionStart:name?inputName.SelectionStart:0;
        Go(page);
        if(key||name){var box=key?inputKey:inputName;box.Focus();box.Select(at,0);}
    }
    // The new program waits until this one is closed. An unfinished download continues after the restart.
    async void UpdateLauncher(){
        if(s.Host&&s.Roster.Any(p=>p.Online&&p.Loading)&&!Confirm(L("Кто-то сейчас скачивает сборку. Закачка прервётся и продолжится после перезапуска.","Someone is downloading a build. The download will pause and continue after the restart."),L("Обновить лаунчер?","Update the launcher?"),L("Обновить","Update")))return;
        if(Unfinished!=null&&!Confirm(L("Сборка передана не целиком. Передача прервётся и продолжится после перезапуска.","The build is not complete yet. The transfer will pause and continue after the restart."),L("Обновить лаунчер?","Update the launcher?"),L("Обновить","Update")))return;
        if(!await Work(()=>s.InstallUpdate(),L("Перезапускаем лаунчер…","Restarting the launcher…")))return;
        try{Process.Start(new ProcessStartInfo(s.Program,"--after "+Process.GetCurrentProcess().Id+LaunchArguments){WorkingDirectory=Path.GetDirectoryName(s.Program),UseShellExecute=false});}
        catch(Exception ex){s.UndoUpdate();Say(L("Не удалось запустить новую версию: ","Could not start the new version: ")+ex.Message);return;}
        restarting=true;Close();
    }
    void TeamControls(){
        if(!Places.Contains(place))place="";
        var list=People;
        offset=Math.Max(0,Math.Min(offset,(list.Length-1)/Rows*Rows));
        if(s.Host||Places.Length>1)ButtonAt(PlaceName(place)+"   ▾",66,129,214,40,()=>PickPlace(66,171,true,name=>{place=name;offset=0;notice="";Go(Page.Team);}));
        if(s.Host){
            if(place==""){
                ButtonAt(L("+ Добавить","+ Add"),816,129,144,40,()=>OpenMember(""),true);
                ButtonAt(L("Ключи","Keys"),700,129,106,40,()=>Navigate(Page.Keys));
            }else{
                ButtonAt(L("Ключи","Keys"),816,129,144,40,()=>Navigate(Page.Keys),true);
                ButtonAt(L("Настроить","Settings"),686,129,120,40,()=>OpenGroup(Chosen));
            }
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var p=list[offset+i];
                if(!p.Owner)ButtonAt(L("Изменить","Edit"),850,227+52*i,110,36,()=>OpenMember(p.Id));
            }
        }
        Pager(list.Length);
    }
    void Pager(int count){
        if(offset>0)ButtonAt("‹",872,490,40,34,()=>{offset-=Rows;Go(page);});
        if(offset+Rows<count)ButtonAt("›",920,490,40,34,()=>{offset+=Rows;Go(page);});
    }
    void Turn(int step){
        if(working||page!=Page.Team&&page!=Page.Keys&&page!=Page.Branches)return;
        Controls.OfType<ActionKey>().FirstOrDefault(b=>b.Text==(step<0?"‹":"›"))?.PerformClick();
    }
    // The groups of testers. A publisher takes their names from the list of players.
    string[] Places=>s.Host?s.Groups.Select(g=>g.Name).ToArray():new[]{""}.Concat(s.Roster.Select(p=>p.Place)).Distinct().ToArray();
    Player[] People=>s.Roster.Where(p=>p.Place==place).ToArray();
    Group Chosen=>s.Groups.FirstOrDefault(g=>g.Name==place)??s.Groups[0];
    static string PlaceName(string name)=>name==""?L("Команда","Team"):name;
    static ContextMenuStrip Popup(bool marks=false)=>new ContextMenuStrip{BackColor=Art.Card,ForeColor=Art.Light,ShowImageMargin=false,ShowCheckMargin=marks,Font=new Font("Segoe UI",14,GraphicsUnit.Pixel)};
    internal static bool Quiet; // the window test chooses in the menus without showing them
    internal ContextMenuStrip Last;
    void Open(ContextMenuStrip menu,int x,int y){
        Last=menu;if(Quiet)return;
        menu.Closed+=(o,e)=>BeginInvoke((Action)menu.Dispose);
        menu.Show(this,new Point(x,y));
    }
    void PickPlace(int x,int y,bool counts,Action<string> chosen){
        var menu=Popup();
        foreach(string name in Places)menu.Items.Add(PlaceName(name).Replace("&","&&")+(counts?"   ·   "+s.Roster.Count(p=>p.Place==name):""),null,(o,e)=>chosen(name));
        if(s.Host&&counts)menu.Items.Add(L("+ Новая группа тестеров","+ New group of testers"),null,(o,e)=>OpenGroup(null));
        Open(menu,x,y);
    }
    // ---- A group of testers
    void OpenGroup(Group g){
        if(working)return;
        draft=g==null?new Group{Until=EndOf(DateTime.Today.AddDays(30))}:new Group{Key=g.Key,Name=g.Name,Until=g.Until,Days=g.Days,Branches=g.Branches};
        notice="";Go(Page.Group);
    }
    static DateTime EndOf(DateTime day)=>DateTime.SpecifyKind(day.Date.AddDays(1),DateTimeKind.Local).ToUniversalTime();
    static string DayText(DateTime until)=>until==DateTime.MaxValue?"":until.ToLocalTime().AddSeconds(-1).ToString("dd.MM.yyyy");
    // An empty field means that there is no date.
    static DateTime? ReadDay(string text){
        if(string.IsNullOrWhiteSpace(text))return null;
        if(!DateTime.TryParseExact(text.Trim(),new[]{"d.M.yyyy","d.M.yy","yyyy-M-d","d/M/yyyy"},System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var day))throw new IOException(L("Дата пишется так: 31.01.2027","Write the date like this: 31.01.2027"));
        return EndOf(day);
    }
    void GroupControls(){
        inputName=FieldAt(draft.Name,231,214,562,38,L("Например: Тест, январь","For example: January test"));inputName.MaxLength=32;
        inputUntil=FieldAt(DayText(draft.Until),231,286,166,38,L("без срока","no end date"));
        inputDays=FieldAt(draft.Days.ToString(),407,286,100,38);inputDays.MaxLength=2;
        ActionKey lines=null;Func<string> chosen=()=>{
            var names=s.Branches.Where(b=>draft.Branches.Contains(b.Key)).Select(b=>b.Name).ToArray();
            return (names.Length==0?L("Выбрать","Choose"):names.Length>1?names[0]+L(" и ещё "," and ")+(names.Length-1)+L(""," more"):names[0])+"   ▾";
        };
        lines=ButtonAt(chosen(),517,286,276,38,()=>{
            var menu=Popup(true);
            foreach(var b in s.Branches){
                var item=new ToolStripMenuItem(b.Name.Replace("&","&&")){Checked=draft.Branches.Contains(b.Key),CheckOnClick=true};
                item.CheckedChanged+=(o,e)=>{draft.Branches=item.Checked?draft.Branches.Concat(new[]{b.Key}).ToArray():draft.Branches.Where(k=>k!=b.Key).ToArray();lines.Text=chosen();lines.Invalidate();};
                menu.Items.Add(item);
            }
            menu.Closing+=(o,e)=>e.Cancel=e.CloseReason==ToolStripDropDownCloseReason.ItemClicked; // several branches can be marked at once
            Open(menu,517,326);
        });
        Action<int> days=n=>{var from=ReadDay(inputUntil.Text)??DateTime.UtcNow;inputUntil.Text=DayText(EndOf((from>DateTime.UtcNow?from.ToLocalTime().AddSeconds(-1):DateTime.Today).AddDays(n)));};
        ButtonAt(L("+7 дней","+7 days"),231,334,84,32,()=>days(7));ButtonAt(L("+30 дней","+30 days"),323,334,88,32,()=>days(30));ButtonAt(L("Без срока","No end"),419,334,88,32,()=>inputUntil.Text="");
        ButtonAt(draft.Key==""?L("Создать","Create"):L("Сохранить","Save"),231,452,230,47,SaveGroup,true);
        ButtonAt(L("Назад","Back"),472,452,132,47,()=>Navigate(Page.Team));
        if(draft.Key!="")ButtonAt(L("Удалить","Remove"),636,452,157,47,DropGroup);
    }
    async void SaveGroup(){
        DateTime until;
        try{until=ReadDay(inputUntil.Text)??DateTime.MaxValue;}catch(IOException e){Say(e.Message);return;}
        int.TryParse(inputDays.Text,out int days);
        var g=new Group{Key=draft.Key,Name=inputName.Text,Until=until,Days=days,Branches=draft.Branches};bool fresh=g.Key=="";
        if(until<=DateTime.UtcNow&&!Confirm(L("Этот день уже прошёл. Игра у группы перестанет запускаться сразу.","This day has already passed. The game of this group stops starting at once."),L("Закрыть доступ группе?","Close the access of the group?"),L("Закрыть доступ","Close access")))return;
        if(!await Work(()=>s.SaveGroup(g),""))return;
        place=g.Name;offset=0;Go(fresh?Page.Issue:Page.Team);Say(fresh?L("Группа создана. Теперь создай ключи","The group is created. Now create the keys"):L("Изменения сохранены","Changes saved"));
    }
    async void DropGroup(){
        var g=draft;int people=s.Roster.Count(p=>p.Place==Chosen.Name),free=s.Tickets.Count(t=>t.Group==g.Key&&t.Free);
        if(!Confirm(L("Участники: ","Players: ")+people+L(", свободные ключи: ",", unused keys: ")+free+L(". Все они потеряют доступ: ключи перестанут работать сразу, а скачанная игра — через несколько дней. Чтобы закрыть её сразу, сначала укажи прошедшую дату.",". All of them lose access: the keys stop working at once, a downloaded game in a few days. To close it at once, first set a date in the past."),L("Удалить группу?","Remove the group?"),L("Удалить","Remove")))return;
        if(await Work(()=>s.DropGroup(g),L("Группа удалена","The group was removed"))){place="";Go(Page.Team);}
    }
    // ---- Keys
    Ticket[] Tickets=>s.Tickets.Where(t=>t.Group==Chosen.Key).OrderBy(t=>!t.Free).ThenBy(t=>t.Number).ToArray(); // the unused ones first
    void KeyControls(){
        var list=Tickets;
        offset=Math.Max(0,Math.Min(offset,(list.Length-1)/Rows*Rows));
        ButtonAt(L("+ Создать","+ Create"),816,129,144,40,()=>{notice="";Go(Page.Issue);},true);
        if(list.Length>0)ButtonAt(L("Сохранить список","Save the list"),640,129,166,40,SaveKeys);
        for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
            var t=list[offset+i];int y=227+52*i;
            if(t.Free){
                ButtonAt(L("Копировать","Copy"),690,y,126,36,()=>{Copy(s.Letter(t));Say(L("Приглашение с ключом скопировано, вставь его в письмо или чат","The invitation with the key is copied, paste it into a letter or a chat"));});
                ButtonAt(L("Отозвать","Revoke"),826,y,134,36,()=>VoidKey(t));
            }else ButtonAt(L("Игрок","Player"),826,y,134,36,()=>OpenMember(t.Peer));
        }
        ButtonAt(L("Назад","Back"),716,490,140,34,()=>Navigate(Page.Team));
        Pager(list.Length);
    }
    async void IssueKeys(){
        string text=guests.Text;var g=Chosen;Ticket[] made=null;
        if(!await Work(()=>{made=s.Issue(g,Station.Guests(text));s.Start();},""))return;
        offset=Array.IndexOf(Tickets,made[0])/Rows*Rows;Go(Page.Keys);Say(L("Создано ключей: ","Keys created: ")+made.Length);
    }
    async void VoidKey(Ticket t){
        if(!Confirm(L("Ключ ","Key ")+t.Number+(t.Note==""?"":", "+t.Note)+L(" перестанет работать."," will stop working."),L("Отозвать ключ?","Revoke the key?"),L("Отозвать","Revoke")))return;
        if(await Work(()=>s.Void(t),L("Ключ отозван","The key was revoked")))Go(Page.Keys);
    }
    void SaveKeys(){
        string name=string.Concat(PlaceName(place).Split(Path.GetInvalidFileNameChars()));
        using(var d=new SaveFileDialog{FileName="BigDig "+name+".csv",Filter="CSV|*.csv",OverwritePrompt=true})
            if(d.ShowDialog(this)==DialogResult.OK){File.WriteAllText(d.FileName,s.Table(Chosen),new System.Text.UTF8Encoding(true));Say(L("Список сохранён. В нём рабочие ключи, не выкладывай его","The list is saved. It contains working keys, keep it private"));}
    }
    // ---- The player's side
    async void JoinTeam(){
        string text=inputKey.Text,name=inputName.Text;
        if(string.IsNullOrWhiteSpace(name)){Say(L("Напиши своё имя","Enter your name"));return;}
        if(await Work(()=>{s.Join(text,name);s.Start();},"")){typedKey=typedName="";told=false;Navigate(Page.Home);}
    }
    void Found(){
        if(!Confirm(L("Новая команда получит свой список игроков и свои сборки, а этот компьютер станет её администратором.\r\n\r\nЕсли тебя пригласили в команду, нажми «Отмена» и введи ключ.","A new team gets its own list of players and its own builds, and this computer becomes its administrator.\r\n\r\nIf you were invited to a team, press \"Cancel\" and enter the key."),L("Создать новую команду?","Create a new team?"),L("Создать команду","Create a team")))return;
        Founding=true;Close();
    }
    async void Rename(){
        string name=inputName.Text;
        if(await Work(()=>s.Rename(name),""))Say(s.Host||!s.NameWaits?L("Имя сохранено","The name is saved"):"");
        if(page==Page.Profile&&s.Host)inputName.Text=UserName;
    }
    async void ToggleBypass(){
        bool enable=!s.Bypass;
        if(await Work(()=>s.SetBypass(enable),enable?L("Сборки идут через домашнюю сеть, мимо VPN","The builds go through the home network, past the VPN"):L("Сборки идут как весь трафик, через VPN","The builds go through the VPN like everything else"))){string said=notice;Go(Page.Profile);Say(said);}
    }
    string NameHint=>s.NameWaits?(s.Naming?L("Имя сменится, когда администратор будет в сети","The name changes when the administrator is online"):L("У администратора старый лаунчер, имя сменится после его обновления","The administrator has an older launcher, the name changes after its update")):
        s.NameRefused?L("Это имя уже занято или не подходит, выбери другое","This name is taken or not suitable, choose another one"):s.Host?L("Его видят паблишеры","Publishers see it"):L("Его видят администратор и паблишеры. В игре имя берётся из Steam","The administrator and publishers see it. The game takes your name from Steam");
    string Access=>s.Host||s.Name==null?"":(s.Place==""?"":"   ·   "+s.Place)+(s.Until==DateTime.MaxValue?"":"   ·   "+(s.Over?L("доступ закончился ","access ended "):L("доступ до ","access until "))+s.Until.ToLocalTime().AddSeconds(-1).ToString("dd.MM.yyyy"));
    void BranchControls(){
        var list=s.Visible;
        offset=Math.Max(0,Math.Min(offset,(list.Length-1)/Rows*Rows));
        space=s.FreeSpace<0?"":L("Свободно на диске  ","Free disk space  ")+(s.FreeSpace/1073741824d).ToString("0")+L(" ГиБ"," GiB");
        ButtonAt(L("Назад","Back"),816,129,144,40,()=>Navigate(Page.Home));
        for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
            var b=list[offset+i];int y=227+52*i;
            if(b!=s.Current)ButtonAt(L("Выбрать","Choose"),706,y,110,36,()=>SelectBranch(b),true);
            if(b.Download){
                var toggle=ButtonAt(PauseTitle(b),826,y,36,36,()=>TogglePause(b));
                toggle.IconOnly=true;toggle.AccessibleName=toggle.Text;
                ButtonAt(L("Отменить","Cancel"),868,y,92,36,()=>CancelDownload(b));
            }
            else if(s.Host?!b.Main:b.Stored)ButtonAt(s.Host?L("Закрыть","Close"):L("Удалить","Remove"),826,y,134,36,()=>{if(s.Host)DropBranch(b);else RemoveGame(b);});
        }
        Pager(list.Length);
    }
    // Only the choice changes. The files of the other branches stay in their own folders.
    async void SelectBranch(Branch b){if(await Work(()=>s.Select(b),""))Navigate(Page.Home);}
    async void DropBranch(Branch b){
        if(!s.Host)return;
        if(!Confirm(L("Ветка ","Branch ")+b.Name+L(" пропадёт из раздачи, а её файлы удалятся с этого компьютера. У игроков останется только то, что уже установлено."," will no longer be shared, and its files will be deleted from this computer. Players keep only what they have installed."),L("Закрыть ветку?","Close the branch?"),L("Закрыть ветку","Close branch")))return;
        if(await Work(()=>s.CloseBranch(b),L("Ветка ","Branch ")+b.Name+L(" закрыта"," is closed")))Go(Page.Branches);
    }
    async void RemoveGame(Branch b){
        if(working||confirmingRemoval)return;
        string message=L("Удалить файлы игры для ветки «","Remove game files for branch “")+b.Name+L("» с этого компьютера?","” from this computer?")+" "+
            (s.Host?L("Раздача для игроков продолжится.","Players will still be able to download the build."):
            b.Closed?L("Ветка закрыта. Скачать её заново не получится.","This branch is closed. You will not be able to download it again."):
            L("Другие ветки и профиль останутся на месте.","Other branches and your profile will be kept."));
        confirmingRemoval=true;
        try{
            if(!Confirm(message,L("Удалить с компьютера?","Remove from this computer?"),L("Удалить","Remove")))return;
        }finally{confirmingRemoval=false;}
        if(await Work(()=>s.Remove(b),L("Сборка удалена с компьютера","Build removed from this computer")))Go(page);
    }
    async void TogglePause(Branch b){
        if(working||!b.Download)return;
        bool pause=!b.Paused;
        if(await Work(()=>s.SetPaused(b,pause),"")&&page==Page.Branches)Go(page);
    }
    async void CancelDownload(Branch b){
        if(installing==b){installStop.Cancel();RefreshDownload();return;}
        if(working||!b.Download)return;
        if(await Work(()=>s.CancelDownload(b),L("Загрузка отменена","Download cancelled")))Go(page);
    }
    void PickBranch(){
        var menu=Popup();
        foreach(var b in s.Branches.Where(b=>!b.Closed))menu.Items.Add(b.Name,null,(o,e)=>target.Text=b.Name);
        menu.Closed+=(o,e)=>BeginInvoke((Action)menu.Dispose);
        menu.Show(target.Parent,new Point(0,target.Parent.Height+2));
    }
    void OpenMember(string id){
        if(working)return;
        if(id!=""&&!s.Peers.ContainsKey(id)){Go(Page.Team);return;}
        selection=typedId=id;editor=id!=""&&s.IsEditor(id);notice="";
        var seat=s.SeatOf(id);typedName=id==""?"":s.Peers[id];typedPlace=id==""?place:s.GroupOf(id).Name;typedUntil=seat.Until is DateTime t?DayText(t):"";
        Go(Page.Member);
    }
    void MemberControls(){
        bool known=selection!="";
        inputId=FieldAt(typedId,231,206,562,38,L("ID из профиля игрока","ID from the player's profile"));inputId.ReadOnly=known;
        inputName=FieldAt(typedName,231,274,276,38,L("Имя игрока","Player name"));inputName.MaxLength=32;
        ButtonAt(PlaceName(typedPlace)+"   ▾",517,274,276,38,()=>PickPlace(517,314,false,name=>{typedId=inputId.Text;typedName=inputName.Text;typedPlace=name;if(name!="")editor=false;Go(Page.Member);}));
        ButtonAt(known?L("Сохранить","Save"):L("Добавить","Add"),231,426,230,44,()=>SaveMember(false),true);
        ButtonAt(L("Назад","Back"),472,426,132,44,()=>Navigate(Page.Team));
        if(known){
            ButtonAt(L("Удалить","Remove"),636,426,157,44,()=>SaveMember(true));
            ButtonAt(L("Новый ключ","New key"),231,482,230,36,NewKey);
        }
        inputUntil=null;
        if(typedPlace!=""){
            inputUntil=FieldAt(typedUntil,231,342,276,40,L("как у группы: ","as in the group: ")+Station.Day(s.Groups.First(g=>g.Name==typedPlace).Until));
            if(known)ButtonAt(L("Закрыть доступ сейчас","Close the access now"),517,342,276,40,CloseAccess);
            return;
        }
        ActionKey t=null,pub=null;
        Action<bool> setRole=flag=>{editor=flag;t.Primary=!editor;pub.Primary=editor;Invalidate();};
        t=ButtonAt(L("Тестер","Tester"),231,342,276,40,()=>setRole(false),!editor);
        pub=ButtonAt(L("Паблишер","Publisher"),517,342,276,40,()=>setRole(true),editor);
    }
    // The player joins from another computer with this key and keeps the name and the group.
    async void NewKey(){
        string id=selection,name=s.Peers[id];
        if(!Confirm(name+L(" войдёт с другого компьютера по новому ключу. Старый компьютер выйдет из списка, как только ключ сработает."," will join from another computer with a new key. The old computer leaves the list as soon as the key is used."),L("Создать новый ключ?","Create a new key?"),L("Создать ключ","Create a key")))return;
        Ticket t=null;
        if(!await Work(()=>{t=s.Reissue(id);s.Start();},""))return;
        Copy(s.Letter(t));place=s.GroupOf(id).Name;offset=0;Go(Page.Keys);Say(L("Приглашение для ","The invitation for ")+name+L(" скопировано"," is copied"));
    }
    async void CloseAccess(){
        string id=selection,name=s.Peers[id],group=s.Groups.First(g=>g.Name==typedPlace).Key;bool role=false;
        if(!Confirm(name+L(" больше не сможет запускать игру и получать сборки. Если лаунчер не в сети, игра закроется через несколько дней. Чтобы вернуть доступ, очисти дату и сохрани."," can no longer start the game or get builds. If the launcher is offline, the game stops working in a few days. To give the access back, clear the date and save."),L("Закрыть доступ?","Close the access?"),L("Закрыть доступ","Close access")))return;
        if(await Work(()=>{s.Member(id,name,role,false,group,DateTime.UtcNow);s.Start();},L("Доступ закрыт","The access is closed"))){place=typedPlace;Go(Page.Team);}
    }
    async void SaveMember(bool remove){
        var id=inputId.Text.Trim().ToUpperInvariant();var name=inputName.Text.Trim();bool role=editor;
        string group=s.Groups.First(g=>g.Name==typedPlace).Key;DateTime? until=null;
        try{if(!remove&&inputUntil!=null)until=ReadDay(inputUntil.Text);}catch(IOException e){Say(e.Message);return;}
        // A closed access keeps its exact time while the date is not changed.
        if(selection!=""&&s.SeatOf(id).Until is DateTime exact&&until!=null&&DayText(exact)==DayText(until.Value))until=exact;
        if(selection==""&&s.Peers.ContainsKey(id)){Say(L("Этот игрок уже есть. Нажми «Изменить» в списке.","This player is already in the team. Press \"Edit\" in the list."));return;}
        if(remove&&!Confirm(L("Отключить ","Disconnect ")+name+L(" от будущих обновлений?"," from future updates?"),L("Удалить участника","Remove the member"),L("Удалить","Remove")))return;
        if(!remove&&role&&!s.IsEditor(id)&&!Confirm(name+L(" сможет публиковать исполняемые сборки для всей команды."," will be able to publish builds that run on every computer of the team."),L("Дать права паблишера?","Make this member a publisher?"),L("Подтвердить","Confirm")))return;
        // The other players stay connected while the list changes.
        bool ok=await Work(()=>{s.Member(id,name,role,remove,group,until);s.Start();},remove?L("Участник удалён","The member was removed"):L("Изменения сохранены","Changes saved"));
        if(ok){selection="";editor=false;place=typedPlace;Go(Page.Team);}
    }
    void Pick(){
        using(var d=new FolderBrowserDialog{Description=L("Папка сборки BigDig","Folder with the BigDig build"),ShowNewFolderButton=false}){
            if(d.ShowDialog(this)==DialogResult.OK)source.Text=d.SelectedPath;
        }
    }
    async void Publish(){
        if(working||!s.Host&&s.Pending!=null)return;
        var src=source.Text.Trim().Trim('"');var ver=release.Text.Trim();var description=notes.Text;var name=Station.BranchName(target.Text);
        if(!File.Exists(Path.Combine(src,"BigDig.exe"))||string.IsNullOrWhiteSpace(ver)){Say(L("Укажи папку с BigDig.exe и номер версии","Choose the folder with BigDig.exe and enter a version"));return;}
        if(!Confirm(s.Find(name)?.Closed==false?L("Версия ","Version ")+ver+L(" станет последней в ветке "," will become the latest one in branch ")+name+L(" у всей команды."," for the whole team."):L("Появится новая ветка ","A new branch ")+name+L(" с версией "," with version ")+ver+L(". Игроки смогут скачать её отдельно и переключаться, "," will appear. Players can download it separately and switch, ")+Station.MainName+L(" не изменится."," stays the same."),L("Опубликовать сборку?","Publish the build?"),L("Опубликовать","Publish")))return;
        void send(System.Threading.CancellationToken stop){
            s.Publish(src,ver,description,name,stop);
            File.WriteAllText(Path.Combine(s.Root,"source.txt"),src);
        }
        if(s.Host)await Work(()=>send(System.Threading.CancellationToken.None),L("Опубликована версия ","Published version ")+ver+"   ·   "+name);
        else{
            await TransferWork(new Delivery{Step=Step.Preparing,Build=name+" "+ver},send,"");
            pending=s.Pending;
        }
    }
    void MainAction(){
        if(Barred)return;
        if(s.Download){TogglePause(s.Current);return;}
        if(!Installed||NeedsUpdate){Download(false);return;}
        Process.Start(new ProcessStartInfo(Path.Combine(s.Game,"BigDig.exe")){WorkingDirectory=s.Game,UseShellExecute=false});
    }
    async void Download(bool repair){
        if(repair&&!Confirm(L("Проверить и заново установить последнюю сборку?","Check the files and install the latest build again?"),L("Проверка игры","Repair the game"),L("Восстановить","Repair")))return;
        if(page!=Page.Home)Navigate(Page.Home);
        // The owner already has the files on this computer, a player receives them from the owner.
        var b=s.Current;
        if(s.Host)await Install(b);
        else await Work(()=>{s.SetDownload(b,true,repair);s.Start();if(repair)s.Repair(b);},"");
    }
    async Task Install(Branch b){
        // A branch may finish downloading while another page is open.
        if(working)return;
        using(var stop=new System.Threading.CancellationTokenSource()){
            installing=b;installStop=stop;
            try{await Work(()=>s.Apply(b,stop.Token),"");}
            finally{
                installing=null;installStop=null;
                if(page==Page.Home||page==Page.Branches)Go(page);
            }
        }
    }
    async Task<bool> Work(Action operation,string ok){
        if(working)return false;
        working=true;Say(L("Подготовка…","Preparing…"));
        foreach(Control c in Controls)if((c is ActionKey b&&!b.Chrome)||c is Field)c.Enabled=false;
        RefreshDownload();RefreshTransfer();
        try{
            while(polling)await Task.Delay(50);
            await Task.Run(operation);
            Say(ok);return true;
        }catch(OperationCanceledException){Say(installing!=null?L("Установка отменена","Installation cancelled"):L("Передача сборки отменена","Build transfer cancelled"));return false;}
        catch(Exception e){Say(e.Message);return false;}
        finally{
            working=false;
            foreach(Control c in Controls)if(c is ActionKey||c is Field)c.Enabled=true;
            RefreshHome();
        }
    }
    async Task Poll(){
        if(working||polling||closing||confirmingRemoval)return;
        if(!s.Running){
            if(s.Needed)await Work(()=>s.Start(),"");
            return;
        }
        string command=null;bool tabs=s.CanPublish;
        polling=true;
        try{
            command=await Task.Run(()=>s.Poll());
            if(failures>2&&!working)Say("");
            failures=0;
        }catch(Exception ex){
            // The engine may be busy for a moment while it checks a large build.
            if(++failures>2&&!working)Say(ex.Message);
        }finally{polling=false;}
        if(working||closing||confirmingRemoval)return;
        if(command=="apply")await Install(s.Ready);
        else if(s.Host&&command!=null){
            var job=s.Deliveries.FirstOrDefault(d=>d.Peer==command);
            if(job!=null&&await TransferWork(job,token=>s.AcceptUpload(command,token),L("Сборка принята и опубликована","The build was received and published")))Art.Call(this);
        }
        else if(command=="access"&&tabs!=s.CanPublish||(page==Page.Home||page==Page.Team||page==Page.Branches||page==Page.Keys)&&drawn!=Look())Go(page);
        if(s.KeyRefused&&!told){told=true;Say(L("Ключ не принят: он уже использован, отозван или не подходит","The key was not accepted: it is already used, revoked or not suitable"));}
        if(!string.IsNullOrEmpty(pending)&&pending==s.Receipt){pending=null;Say(L("Сборка опубликована","The build is published"));Art.Call(this);}
        if(!string.IsNullOrEmpty(pending)&&pending==s.Cancelled){pending=null;Say(L("Отправка сборки отменена","Build upload cancelled"));}
        if(!s.Host&&!s.CanPublish)pending=null;
        Alarm();RefreshHome();
    }
    // Everything that decides which buttons a page has.
    string Look()=>string.Join(",",People.Skip(offset).Take(Rows).Select(p=>p.Id+p.Name))+People.Length+"|"+string.Join(",",Places)+"|"+Tickets.Count(t=>t.Free)+"/"+Tickets.Length+"|"+(s.Name==null)+Barred+"|"+s.Current.Key+"|"+string.Join("|",s.Branches.Select(b=>b.Key+","+Station.Revision(b.Offer)+","+b.Stored+","+b.Closed+","+b.Download+","+b.Paused));
    string SearchHint(){
        double wait=s.Waiting.TotalSeconds;
        return wait<25?L("Подключаемся к администратору…","Connecting to the administrator…"):wait<100?L("Ищем администратора. Обычно хватает минуты, ничего нажимать не нужно","Looking for the administrator. It usually takes a minute, just wait"):
            L("Администратор не отвечает. Проверь, что у него открыт лаунчер. Поиск продолжается","The administrator does not answer. Is their launcher open? Still searching");
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.DrawImageUnscaled(page==Page.Home?cover:shade,0,0);
        Art.Type(g,L("Лаунчер ","Launcher ")+s.App,W/2-150,574,300,18,12,Art.Dim,false,true);
        void TextAt(string text,int x,int y,int w,int h,int size,bool bold=false,Color? color=null){
            Art.Type(g,text,x,y,w,h,size,color??Art.Light,bold);
        }
        void Note(string txt,int x,int y,int width=410)=>TextAt(txt,x,y,width,23,14,false,Art.Dim);
        void Card(int x,int y,int width,int h)=>Art.Tile(g,new Rectangle(x,y,width,h),Art.Card,Art.Edge,17);
        if(page==Page.Home){
            g.DrawImage(logo,new Rectangle(59,121,238,270));
            string versionText=Installed?L("Версия ","Version ")+Station.Version(s.Current.Installed):L("Закрытое тестирование","Closed testing");
            if(NeedsUpdate&&Installed)versionText=L("Доступна версия ","New version: ")+Station.Version(s.Offer);
            else if(!Installed&&s.Offer!=null)versionText=L("Версия ","Version ")+Station.Version(s.Offer);
            TextAt(versionText,48,396,490,30,17,true);
            string prompt=s.Over?L("Доступ закончился ","Your access ended on ")+s.Until.ToLocalTime().ToString("dd.MM.yyyy HH:mm")+L(". Чтобы продлить, напиши администратору",". Ask the administrator to prolong it"):
                s.Stale?L("Давно не было связи с администратором. Игра запустится, как только он будет в сети","No connection to the administrator for too long. The game starts again when they are online"):
                s.Name==null&&!s.Host&&s.KeyWaits?(s.Rejected?L("Ключ не принят: он уже использован или отозван. Попроси новый","The key was not accepted: it is already used or revoked. Ask for a new one"):s.Waiting.TotalSeconds<25?L("Проверяем ключ у администратора…","Checking the key with the administrator…"):SearchHint()):
                s.Current.Closed?L("Администратор закрыл эту ветку, обновлений больше не будет","The administrator closed this branch, there will be no more updates"):s.Host&&s.Offer==null?L("Опубликуй первую сборку на вкладке «Публикация»","Publish the first build on the \"Publishing\" tab"):Installed&&s.Offer==null?L("Автономный режим","Offline"):s.Offer==null?(s.Name==null?L("Введи ключ от администратора или отправь ему свой ID из профиля","Enter the key from the administrator or send them the ID from your profile"):L("Ожидаем первую сборку","Waiting for the first build")):
                (NeedsUpdate||!Installed)?s.UpdateSize(s.Current):
                (s.Linked||s.Host?L("Установлена последняя версия","The latest version is installed")+(s.Until==DateTime.MaxValue||s.Host?"":"   ·   "+L("доступ до ","access until ")+s.Until.ToLocalTime().AddSeconds(-1).ToString("dd.MM.yyyy")):L("Автономный режим","Offline"));
            if(s.Download&&!Barred){
                string position=s.Current.Progress.ToString("0.#")+"%";
                prompt=s.Current.Paused?L("На паузе","Paused")+"   ·   "+position:s.Linked?s.Current.Hint:
                    position+"   ·   "+L("Восстанавливаем соединение. Загрузка продолжится автоматически","Reconnecting. The download will resume automatically");
                using(var b=new SolidBrush(Art.Edge))g.FillRectangle(b,50,468,270,5);
                using(var b=new SolidBrush(Art.Amber))g.FillRectangle(b,50,468,(int)Math.Min(270,2.7*s.Current.Progress),5);
            }
            TextAt(notice.Length>0?notice:prompt,48,432,Barred?700:620,23,14,false,notice.Length>0?Art.Dim:s.Over||s.Rejected?Art.Red:s.Stale?Art.Amber:Art.Dim);
            if(Parcel is Delivery d){
                bool extra=d.Broken&&(cancel.Visible||nextUpload.Visible);
                Card(312,Top2,640,extra?142:104);int room=d.Broken?470:cancel.Visible||nextUpload.Visible?410:600;
                TextAt(Head(d),332,Top2+10,room,27,16,true,d.Broken?Art.Red:Art.Amber);
                TextAt(Detail(d),332,Top2+38,room,23,14);Note(Hint(d),332,Top2+60,room);
                using(var b=new SolidBrush(Art.Edge))g.FillRectangle(b,332,Top2+90,room-12,4);
                using(var b=new SolidBrush(d.Broken?Art.Red:Art.Amber))g.FillRectangle(b,332,Top2+90,(room-12)*d.Percent/100,4);
            }
            if(offered){
                Card(312,80,528,52);
                TextAt(L("Вышел лаунчер ","New launcher ")+s.Update,332,93,274,28,16,true,Art.Amber);
            }
            return;
        }
        if(page==Page.Profile){
            Card(195,110,634,390);
            TextAt(L("Мой профиль","My profile"),229,130,552,39,26,true);
            TextAt(!s.Host&&s.Name==null?L("Введи ключ или отправь ID администратору","Enter a key or send your ID to the administrator"):UserRole+Access,229,172,562,29,16,true,s.Over?Art.Red:Art.Amber);
            Note(L("Имя","Name"),229,212);
            TextAt(NameHint,229,284,562,23,14,false,s.NameRefused?Art.Red:s.NameWaits?Art.Amber:Art.Dim);
            Note(L("ID устройства","Device ID"),229,316);
            TextAt(s.Id,229,336,563,32,13,true);
        }
        else if(page==Page.News){
            Card(195,126,634,343);
            TextAt((s.Current.Main?"":s.Current.Name+"   ·   ")+L("Версия ","Version ")+Station.Version(s.Offer),228,155,550,40,25,true);
        }
        else if(page==Page.Team){
            var list=People;var branches=s.Branches;
            bool fresh(Player p)=>p.Known&&p.Revision>0&&branches.FirstOrDefault(b=>b.Key==p.Key) is Branch b&&!b.Closed&&p.Revision>=Station.Revision(b.Offer);
            Card(38,110,949,432);
            if(!s.Host&&Places.Length<2)TextAt(L("Команда","Team"),66,129,200,40,26,true);
            string about=s.Master.Offer==null?"":L("Последняя сборка у ","Up to date: ")+list.Count(fresh)+L(" из "," of ")+list.Length;
            var group=Chosen;bool ended=s.Host&&!group.Team&&group.Until<=s.Clock();
            if(s.Host&&!group.Team)about=(ended?L("Доступ закончился ","Access ended "):group.Until==DateTime.MaxValue?"":L("До ","Until "))+Station.Day(group.Until)+L("   ·   свободных ключей: ","   ·   unused keys: ")+s.Tickets.Count(t=>t.Free&&t.Group==group.Key);
            TextAt(about,298,133,s.Host?380:500,34,14,true,ended?Art.Red:Art.Amber);
            Note(L("Игрок","Player"),68,186,200);Note(L("Связь","Connection"),366,186,200);Note(L("Сборка","Build"),566,186,200);
            using(var line=new Pen(Art.Edge))g.DrawLine(line,66,215,960,215);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var p=list[offset+i];int y=219+52*i;
                using(var b=new SolidBrush(Art.Edge))g.FillEllipse(b,68,y+8,37,37);
                Art.Person(g,69,y+9,35,Art.Amber);
                TextAt(Station.Called(p.Name),114,y+3,240,25,16,true);
                TextAt((p.Owner?L("Управляет","Manages"):p.Ended?L("Доступ закрыт","No access"):Station.Role(p.Editor))+(string.IsNullOrEmpty(p.App)?"":L("  ·  лаунчер ","  ·  launcher ")+p.App),114,y+25,250,23,14,false,p.Ended?Art.Red:Station.Older(p.App,s.App)?Art.Amber:Art.Dim);
                using(var b=new SolidBrush(p.Online?Art.Green:Art.Edge))g.FillEllipse(b,369,y+11,9,9);
                TextAt(p.Online?L("В сети","Online"):L("Не в сети","Offline"),384,y+3,170,25,15,false,p.Online?Art.Light:Art.Dim);
                Note(p.Owner&&s.Host?s.Vpn==""?L("этот компьютер","this computer"):L("раздача мимо VPN","sharing past the VPN"):p.Online?p.Link:p.Seen.Year>2000?L("видели ","seen ")+p.Seen.ToLocalTime().ToString("dd.MM HH:mm"):L("подключений не было","never connected"),384,y+25,176);
                string build,state;Color mark=Art.Dim;var own=branches.FirstOrDefault(b=>b.Key==p.Key);
                if(!p.Known){build=L("Нет данных","No data");state=p.Online?L("старая версия лаунчера","old launcher"):"";}
                else if(p.Loading){build=p.Percent>=0&&p.Online?L("Скачивает  ","Downloading  ")+p.Percent.ToString("0")+"%":L("Скачивает","Downloading");state=p.Revision>0?L("сейчас ","now ")+p.Version:L("первая установка","first install");mark=Art.Amber;}
                else if(p.Revision==0){build=L("Не скачана","Not downloaded");state=L("игра не установлена","the game is not installed");}
                else if(own==null||own.Closed){build=p.Version;state=L("ветка закрыта","closed branch");}
                else if(fresh(p)){build=p.Version;state=L("последняя","latest");mark=Art.Green;}
                else{build=p.Version;state=L("устарела","outdated");mark=Art.Amber;}
                if(p.Known&&branches.Length>1&&own!=null)state=own.Name+(state==""?"":"  ·  "+state);
                var sent=s.Host&&!p.Loading?s.Deliveries.FirstOrDefault(d=>d.Peer==p.Id):null;
                if(sent!=null){build=(sent.Broken?L("Сбой отправки","Sending failed"):sent.Step==Step.Checking?L("Проверяем сборку","Checking the build"):L("Отправляет сборку","Sending a build"))+"  "+sent.Percent+"%";state=sent.Build;mark=sent.Broken?Art.Red:Art.Amber;}
                TextAt(build,566,y+3,276,25,15,true,sent!=null||p.Known&&(p.Revision>0||p.Loading)?Art.Light:Art.Dim);
                TextAt(state,566,y+25,276,23,14,false,mark);
            }
            if(list.Length>Rows)Note(L("Страница ","Page ")+(offset/Rows+1)+L(" из "," of ")+((list.Length+Rows-1)/Rows),68,496);
            else if(list.Length<(place==""?2:1))Note(!s.Host?L("Список придёт от администратора.","The list comes from the administrator."):place==""?L("Добавь первого игрока: создай для него ключ или попроси ID из профиля лаунчера.","Add the first player: create a key or ask for the ID from their launcher profile."):L("Здесь пока никого. Открой «Ключи», создай их и разошли приглашения.","Nobody is here yet. Open \"Keys\", create them and send the invitations."),68,300,700);
        }else if(page==Page.Keys){
            var list=Tickets;
            Card(38,110,949,432);
            TextAt(L("Ключи","Keys"),66,129,200,40,26,true);
            TextAt(PlaceName(place)+L("   ·   свободных: ","   ·   unused: ")+list.Count(t=>t.Free)+L(" из "," of ")+list.Length,200,133,430,34,14,true,Art.Amber);
            Note(L("Кому","For"),68,186,200);Note(L("Состояние","Status"),400,186,240);
            using(var pen=new Pen(Art.Edge))g.DrawLine(pen,66,215,960,215);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var t=list[offset+i];int y=219+52*i;
                TextAt(t.Note==""?L("Без записи","No note"):t.Note,68,y+3,320,25,16,true,t.Note==""?Art.Dim:Art.Light);
                Note(L("Ключ ","Key ")+t.Number,68,y+25,320);
                bool known=s.Peers.TryGetValue(t.Peer,out var name);
                TextAt(t.Free?L("Свободен","Unused"):known?name:"",400,y+3,280,25,15,true,t.Free?Art.Green:Art.Light);
                Note(t.Free?(t.Old!=""?L("для нового компьютера","for a new computer"):L("ещё никто не вошёл","nobody has joined yet")):L("в команде с ","joined on ")+t.Used.ToLocalTime().ToString("dd.MM.yyyy"),400,y+25,280);
            }
            if(list.Length>Rows)Note(L("Страница ","Page ")+(offset/Rows+1)+L(" из "," of ")+((list.Length+Rows-1)/Rows),68,496);
            else if(list.Length==0)Note(L("Ключ заменяет обмен ID: человек вставляет его в лаунчер и сразу попадает в эту группу.","A key replaces sending the ID: the player pastes it into the launcher and gets into this group."),68,300,860);
        }else if(page==Page.Issue){
            Card(195,110,634,424);
            TextAt(L("Новые ключи","New keys"),229,133,250,40,26,true);
            TextAt(PlaceName(place),480,138,313,34,14,true,Art.Amber);
            Note(L("Кому: по одному в строке, имя или почта. Или просто количество","For: one per line, a name or an e-mail. Or just a number"),231,186,562);
            Note(L("Каждый ключ подходит одному человеку и срабатывает один раз.","Every key is for one person and works once."),231,390,562);Note(L("Записи видишь только ты.","Only you can see the notes."),231,412,562);
        }else if(page==Page.Group){
            Card(195,110,634,424);
            TextAt(draft.Key==""?L("Новая группа тестеров","New group of testers"):L("Группа тестеров","Group of testers"),229,133,552,40,26,true);
            Note(L("Название","Name"),231,190);Note(L("Последний день","Last day"),231,262,170);Note(L("Без связи, дн.","Offline, days"),407,262,110);Note(L("Доступные ветки","Available branches"),517,262,276);
            Note(L("После последнего дня игра не запустится и сборки не придут.","After the last day the game does not start and no builds arrive."),231,378,562);
            Note(L("Без связи с тобой игра работает указанное число дней.","Without a connection to you the game works for the given number of days."),231,402,562);
        }else if(page==Page.Join){
            if(Outside&&offered)TextAt(L("Вышел лаунчер ","New launcher ")+s.Update,229,26,370,28,16,true,Art.Amber);
            Card(195,110,634,424);
            TextAt(L("Вход в закрытый тест","Join the closed test"),229,130,460,40,26,true);
            Note(L("Ключ из приглашения, можно вставить письмо целиком","The key from the invitation, you can paste the whole letter"),231,186,450);
            Note(L("Твоё имя","Your name"),231,316);
            Note(L("Имя видят администратор и паблишеры, потом его можно сменить в профиле.","The administrator and publishers see it. You can change it in the profile."),231,392,562);
        }else if(page==Page.Branches){
            var list=s.Visible;
            Card(38,110,949,432);
            TextAt(L("Ветки","Branches"),66,129,200,40,26,true);
            TextAt(space,270,133,530,34,14,true,Art.Amber);
            Note(L("Сборка","Build"),68,186,200);Note(L("На этом компьютере","On this computer"),430,186,240);
            using(var pen=new Pen(Art.Edge))g.DrawLine(pen,66,215,960,215);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var b=list[offset+i];int y=219+52*i;var shown=b.Offer??b.Installed;
                TextAt(b.Name,68,y+3,350,25,16,true,b==s.Current?Art.Amber:Art.Light);
                Note(shown==null?L("сборок пока нет","no builds yet"):Station.Version(shown)+"   ·   "+(Station.Size(shown)/1073741824d).ToString("0.0")+L(" ГиБ"," GiB"),68,y+25,350);
                string state,more="";Color mark=Art.Dim;
                if(b.Download){state=(b.Paused?L("На паузе  ","Paused  "):L("Скачивает  ","Downloading  "))+b.Progress.ToString("0")+"%";more=Has(b)?L("сейчас ","now ")+Station.Version(b.Installed):L("первая установка","first install");mark=Art.Amber;}
                else if(!Has(b)){state=L("Не установлена","Not installed");more=s.Host?L("игроки могут её скачать","players can download it"):"";}
                else if(b.Closed){state=L("Установлена","Installed");more=L("закрыта, обновлений не будет","closed, no more updates");}
                else if(b.Outdated){state=L("Есть обновление","Update available");more=L("сейчас ","now ")+Station.Version(b.Installed);mark=Art.Amber;}
                else{state=L("Установлена","Installed");more=L("последняя версия","latest version");mark=Art.Green;}
                TextAt(state,430,y+3,266,25,15,true,mark==Art.Dim?Art.Dim:Art.Light);
                TextAt(more,430,y+25,266,23,14,false,mark);
                if(b==s.Current)TextAt(L("Выбрана","Selected"),724,y+8,100,36,14,true,Art.Amber);
            }
            if(list.Length>Rows)Note(L("Страница ","Page ")+(offset/Rows+1)+L(" из "," of ")+((list.Length+Rows-1)/Rows),68,496);
            else Note(L("У каждой ветки своя папка, поэтому переключение ничего не перекачивает","Every branch has its own folder, so switching downloads nothing"),68,496,700);
        }else if(page==Page.Member){
            Card(195,110,634,424);
            TextAt(selection!=""?L("Участник","Member"):L("Новый участник","New member"),229,128,300,40,26,true);
            string was=selection==""?"":s.SeatOf(selection).Was;
            if(was!="")TextAt(L("раньше: ","before: ")+was,530,135,263,30,14,true,Art.Amber);
            Note(L("ID устройства","Device ID"),231,182);Note(L("Имя","Name"),231,250);Note(L("Группа","Group"),517,250,276);
            Note(typedPlace==""?L("Роль","Role"):L("Последний день доступа","Last day of access"),231,318);
            if(selection!="")Note(L("если человек сменил компьютер","if they have changed the computer"),472,488,321);
            Note(typedPlace!=""?L("Пустое поле — срок такой же, как у всей группы","An empty field means the same date as the whole group"):editor?L("Выпускает сборки для всех и видит, у кого какая сборка","Publishes builds for everyone and sees who has which build"):L("Получает обновления и запускает игру","Gets updates and plays the game"),231,391,560);
        }else if(page==Page.Build){
            Card(38,110,949,432);
            TextAt(L("Публикация","Publishing"),66,133,383,43,26,true);
            TextAt(s.Master.Offer==null?L("Нет опубликованных сборок","No published builds"):L("В раздаче   ·   ","Shared   ·   ")+Station.MainName+" "+Station.Version(s.Master.Offer)+(s.Branches.Any(b=>!b.Main&&!b.Closed)?L("   ·   ещё веток: ","   ·   other branches: ")+s.Branches.Count(b=>!b.Main&&!b.Closed):""),420,141,536,29,16,true,Art.Amber);
            Note(L("Папка с BigDig.exe","Folder with BigDig.exe"),66,197);
            Note(L("Версия","Version"),66,292,200);Note(L("Ветка","Branch"),66,371,200);Note(L("Что изменилось","What has changed"),315,292);
            Note(s.Host?L("Подписывает и раздаёт этот ПК","Signed and shared by this PC"):L("Публикация через ПК администратора","Published through the administrator's PC"),540,463,407);
            Note(L("Новое название в поле «Ветка» создаст ещё одну ветку","A new name in the \"Branch\" field creates another branch"),540,487,420);
        }
        var parcel=Bare?null:Parcel;
        if(working||parcel==null){TextAt(notice,48,548,localJob!=null?727:918,34,14,false,Art.Amber);return;}
        TextAt(Head(parcel)+(parcel.Step==Step.Refused?"":"   ·   "+Detail(parcel)),48,546,nextUpload.Visible?450:parcel.Broken?522:cancel.Visible?733:918,27,14,false,parcel.Broken?Art.Red:Art.Amber);
    }
    internal static Func<string,bool> Answer; // replaces the dialogs in the window test
    static bool Confirm(string message,string title,string action=null){
        if(Answer!=null)return Answer(title);
        using(var dialog=new Form{Text=title,FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,BackColor=Art.Card,
            StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(500,233)}){
            dialog.HandleCreated+=(o,e)=>Art.Corners(dialog,14);
            dialog.Controls.Add(new Label{Text=title,Left=24,Top=21,Width=452,Height=34,ForeColor=Art.Amber,Font=new Font("Segoe UI",18,FontStyle.Bold,GraphicsUnit.Pixel)});
            var details=new Field(456,98,message,true,""){Left=22,Top=57};details.Edit.ReadOnly=true;
            dialog.Controls.Add(details);
            var ok=new ActionKey{Left=283,Top=170,Width=195,Height=40,Text=action??L("Закрыть","Close"),Primary=true,DialogResult=DialogResult.OK,Font=new Font("Segoe UI",14,FontStyle.Bold,GraphicsUnit.Pixel)};
            dialog.Controls.Add(ok);dialog.AcceptButton=ok;
            if(action!=null){
                var cancel=new ActionKey{Text=L("Отмена","Cancel"),Left=22,Top=170,Width=130,Height=40,DialogResult=DialogResult.Cancel,Font=ok.Font};
                dialog.Controls.Add(cancel);dialog.CancelButton=cancel;dialog.ActiveControl=cancel;
            }else{dialog.CancelButton=ok;dialog.ActiveControl=ok;}
            return dialog.ShowDialog(Form.ActiveForm)==DialogResult.OK;
        }
    }
    internal void Snapshot(string file){
        RefreshHome();Application.DoEvents();
        using(var image=new Bitmap(W,H)){
            DrawToBitmap(image,new Rectangle(0,0,W,H));
            // Every text of the English pages must have a translation.
            if(Art.Drawn!=null&&!Russian){
                var texts=Art.Drawn.Concat(Controls.OfType<ActionKey>().SelectMany(b=>new[]{b.Text,b.Subtitle,b.AccessibleName})).Concat(Controls.OfType<Field>().SelectMany(f=>new[]{f.Hinted,f.Edit.Text}));
                string missed=string.Join(", ",texts.Where(t=>t!=null&&t.Any(c=>c>='А'&&c<='я')));
                if(missed!="")throw new Exception("Not translated: "+missed);
            }
            foreach(var button in Controls.OfType<ActionKey>())button.CheckEdges();
            image.Save(file);
        }
    }
    [STAThread] static void Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        // After an update the previous version closes itself, then its file can be removed.
        int after=Array.IndexOf(args,"--after");
        if(after>=0)try{using(var previous=Process.GetProcessById(int.Parse(args[after+1])))previous.WaitForExit(60000);}catch(ArgumentException){}
        try{File.Delete(Application.ExecutablePath+".old");}catch(IOException){}catch(UnauthorizedAccessException){}
        int demo=Array.IndexOf(args,"--ui-test");bool test=demo>=0;string role=test?args[demo+1]:"";
        string root=Path.Combine(dir,test?"Preview-"+role:"Storage"),team=Path.Combine(dir,"team.txt");
        // The signing key exists only on the owner's computer, so it decides who manages the team.
        if(File.Exists(Path.Combine(root,"language.txt")))Russian=File.ReadAllText(Path.Combine(root,"language.txt"))=="ru";
        string language=test&&args.Length>demo+2?args[demo+2]:"";
        if(language!="")Russian=language=="ru";
        bool host=test?role=="owner":File.Exists(Path.Combine(root,"private.xml"));
        using(var mutex=new System.Threading.Mutex(true,"Local\\BigDig-"+root.ToLowerInvariant().GetHashCode().ToString("x"),out bool first)){
            // Version 0.2 had two programs. They must not share the folder with this one.
            if(!test&&(!first||new[]{"BigDigPublisher","BigDigLauncher"}.SelectMany(Process.GetProcessesByName).Any(p=>IsNeighbour(p,dir)))){
                Confirm(L("Лаунчер уже открыт из этой папки. Закрой его окно и запусти этот ещё раз.","A launcher from this folder is already open. Close its window and start this one again."),"BigDig");return;
            }
            try{
                if(args.Contains("--client-archive")&&!host)throw new InvalidOperationException(L("Архив игрока создаёт администратор команды.","Only the administrator creates the player archive."));
                for(bool again=true;again;){
                again=false;
                using(var station=new Station(root,host,Path.Combine(dir,@"Engine\syncthing.exe"))){
                    if(args.Contains("--client-archive")){
                        station.PackClient(dir,Path.Combine(dir,"BigDigLauncher.zip"));
                        return;
                    }
                    if(!test&&!host&&File.Exists(team))station.Connect(File.ReadAllText(team));
                    if(test)station.Preview(role);
                    using(var window=new Window(station,test)){
                        if(test)window.Rehearse(role,language==""?"":language+"-",dir);
                        else Application.Run(window);
                        // A new team needs its own keys, so everything starts once more with another role.
                        if(window.Founding)again=host=true;
                    }
                }
                }
            }catch(Exception ex){if(test||args.Contains("--client-archive")){Environment.ExitCode=1;File.WriteAllText(Path.Combine(dir,"error.txt"),ex.ToString());}else Confirm(ex.Message,"BigDig");}
        }
    }
    static bool IsNeighbour(Process process,string dir){
        try{return process.Id!=Process.GetCurrentProcess().Id&&Path.GetDirectoryName(process.MainModule.FileName).Equals(dir.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);}
        catch(Exception e) when(e is System.ComponentModel.Win32Exception||e is InvalidOperationException){return false;}
    }
    // Opens every page this role can see and saves its picture.
    void Rehearse(string role,string language,string dir){
        Art.Drawn=new HashSet<string>();
        Action<string> shot=page=>Snapshot(Path.Combine(dir,role+"-"+language+page+".png"));
        Action<string,string> title=(want,what)=>{Go(Page.Home);if(MainTitle!=want)throw new Exception(what+": "+MainTitle);};
        StartPosition=FormStartPosition.Manual;Location=new Point(-16000,-16000);ShowInTaskbar=false;Show();
        title(L("Установить","Install"),"Install action");shot("install");
        s.Master.Installed=new XElement("release",new XAttribute("revision",1),new XAttribute("version","2026.12.22-1910"));
        title(L("Обновить","Update"),"Update action");shot("update");
        if(role=="player"){
            var branch=s.Master;
            branch.Delta=new DeltaState{Revision=Station.Revision(branch.Offer),Plan=new Patch{Bytes=5851881836}};
            shot("delta");
            branch.Download=branch.UsePatch=true;branch.ProgressRevision=Station.Revision(branch.Offer);
            branch.Total=5851881836;branch.Rate=8257536;
            branch.Tick=Stopwatch.GetTimestamp()-Stopwatch.Frequency;branch.Last=5851881836-3452618283-8257536;
            branch.Hint=Station.ProgressText(branch,5851881836,3452618283);
            postponed=s.Update;Go(Page.Home);shot("downloading");
            branch.Paused=true;shot("paused");
            Go(Page.Branches);shot("branch-pause");
            branch.Paused=false;postponed="";
            branch.Download=branch.UsePatch=false;branch.Delta=null;
        }
        s.Master.Installed=new XElement("release",new XAttribute("revision",2),new XAttribute("version","2026.12.24-1304"));
        title(L("Играть","Play"),"Play action");shot("play");
        Controls.OfType<ActionKey>().Single(b=>b.Text==L("Позже","Later")).PerformClick();if(offered)throw new Exception("Postponed update");
        Controls.OfType<ActionKey>().Single(b=>b.Text.StartsWith(L("Ветка:","Branch:"))).PerformClick();shot("branches");
        int drops=Controls.OfType<ActionKey>().Count(b=>b.Text==(role=="owner"?L("Закрыть","Close"):L("Удалить","Remove"))),picks=Controls.OfType<ActionKey>().Count(b=>b.Text==L("Выбрать","Choose"));
        if(page!=Page.Branches||drops!=(role=="owner"?2:3)||picks!=s.Branches.Length-1)throw new Exception("Branch page of "+role+": "+drops+", "+picks);
        profile.PerformClick();if(page!=Page.Profile)throw new Exception("Profile menu");shot("profile");
        var tabs=Controls.OfType<ActionKey>().Where(b=>b.Plain).Select(b=>b.Text).ToArray();
        if(string.Join(",",tabs)!=(role=="player"?"":L("Игра,Команда,Публикация","Game,Team,Publishing")))throw new Exception("Tabs of "+role+": "+string.Join(",",tabs));
        Go(Page.Member);if((page==Page.Member)!=(role=="owner"))throw new Exception("Member page of "+role);
        if(role!="player")foreach(var step in Enum.GetValues(typeof(Step)).Cast<Step>()){
            // Every state of a transfer in both languages, with the news about the launcher above it and without.
            var d=s.Deliveries[0];d.Request="preview";d.Managed=true;d.Step=step;d.Reason=step!=Step.Refused?"":role=="owner"?L("Файл BigDig.exe повреждён","File BigDig.exe is damaged"):"damaged";
            postponed=step>=Step.Lost?"":s.Update;Go(Page.Home);shot("send-"+step.ToString().ToLowerInvariant());
            if(again.Visible!=d.Broken||hide.Visible!=d.Broken)throw new Exception("Buttons of "+step);
            if(d.Broken){hide.PerformClick();if(Parcel!=null||again.Visible)throw new Exception("Hidden "+step);}
            hidden="";
        }
        if(role!="player"){s.Deliveries[0].Step=role=="owner"?Step.Lost:Step.Moving;postponed=s.Update;}
        if(role=="player"){
            foreach(var closed in new[]{Page.Team,Page.Member,Page.Group,Page.Keys,Page.Issue}){Go(closed);if(page!=Page.Home)throw new Exception(closed+" page of player");}
            profile.PerformClick();Controls.OfType<ActionKey>().Single(b=>b.Text==L("Ввести ключ","Enter a key")).PerformClick();
            if(page!=Page.Join)throw new Exception("Join page");shot("join");
            Go(Page.Home);shot("access");var now=s.Clock;s.Clock=()=>new DateTime(2027,2,3,0,0,0,DateTimeKind.Utc);Go(Page.Home);shot("ended");
            if(cta.Enabled)throw new Exception("The game starts after the end of the access");
            profile.PerformClick();shot("profile-ended");s.Clock=now;return;
        }
        Controls.OfType<ActionKey>().Single(b=>b.Text==L("Команда","Team")).PerformClick();shot("team");
        int edits=Controls.OfType<ActionKey>().Count(b=>b.Text==L("Изменить","Edit"));
        if(edits!=(role=="owner"?Rows-1:0))throw new Exception("Edit buttons of "+role+": "+edits);
        if(role=="owner"){Controls.OfType<ActionKey>().First(b=>b.Text==L("Изменить","Edit")).PerformClick();if(page!=Page.Member)throw new Exception("Member page");shot("member");}
        if(role=="owner"){
            s.Vpn="VPN";Go(Page.Profile);shot("vpn");
            if(!Controls.OfType<ActionKey>().Any(b=>b.Text==L("Мимо VPN: да","Past the VPN: on")))throw new Exception("VPN button");
        }
        s.Deliveries=new Delivery[0];Go(Page.Team);shot("list");s.Vpn="";
        place=s.Roster.Last().Place;Go(Page.Team);shot("testers");
        if(People.Length!=2)throw new Exception("People in a group: "+People.Length);
        if(role=="owner"){
            Controls.OfType<ActionKey>().Last(b=>b.Text==L("Изменить","Edit")).PerformClick();shot("tester");
            Controls.OfType<ActionKey>().Single(b=>b.Text==L("Назад","Back")).PerformClick();
            Controls.OfType<ActionKey>().Single(b=>b.Text==L("Настроить","Settings")).PerformClick();shot("group");Go(Page.Team);
            Controls.OfType<ActionKey>().Single(b=>b.Text==L("Ключи","Keys")).PerformClick();shot("keys");
            if(Controls.OfType<ActionKey>().Count(b=>b.Text==L("Копировать","Copy"))!=5)throw new Exception("Buttons of the keys");
            Turn(1);if(Controls.OfType<ActionKey>().Count(b=>b.Text==L("Игрок","Player"))!=2)throw new Exception("Second page of the keys");
            Controls.OfType<ActionKey>().Single(b=>b.Text==L("+ Создать","+ Create")).PerformClick();shot("issue");
        }
        place="";
        Controls.OfType<ActionKey>().Single(b=>b.Text==L("Публикация","Publishing")).PerformClick();((Field)notes.Parent).TestScroll();shot("publish");
    }
}
}
