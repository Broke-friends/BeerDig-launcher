using System;
using System.IO;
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
    enum Page { Home, Team, Member, Build, Profile, News, Branches }
    const int W=1024,H=598,Rows=5;
    readonly Station s;
    readonly Bitmap cover=new Bitmap(W,H),shade=new Bitmap(W,H),logo;
    static readonly string[] Scenes={"Valley.png","River.png","Night.png"};
    int scene;
    string SceneFile=>Path.Combine(s.Root,"scene.txt");
    string SceneLabel=>L("Фон  ","Scene  ")+(scene+1)+"/"+Scenes.Length;
    readonly Timer timer=new Timer{Interval=2200};
    readonly bool preview;
    bool working,polling,closing,editor;
    string notice="",selection="",pending="",postponed="";
    bool offered;
    int offset,failures;
    string drawn="",space="";
    Page page;
    Point? drag; // where the header was taken, empty while the window is not being moved
    ActionKey profile,cta;
    string folder="",version="",changelog="",line=Station.MainName;
    TextBox inputId,inputName,source,release,notes,target;
    public Window(Station station,bool demo){
        s=station;preview=demo;
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
        ClientSize=new Size(W,H);BackColor=Art.Bg;DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;
        KeyPreview=true;Text="BigDig";
        scene=preview?0:ReadScene();
        Art.Landscape(Scenes[scene],cover,shade);
        logo=Art.Resource("Logo.png");
        if(File.Exists(Path.Combine(s.Root,"source.txt")))folder=File.ReadAllText(Path.Combine(s.Root,"source.txt"));
        version=DateTime.Now.ToString("yyyy.MM.dd-HHmm");
        if(!s.Host)pending=s.Pending;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        s.Report=msg=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>Say(msg)));};
        MouseDown+=(o,e)=>drag=e.Button==MouseButtons.Left&&e.Y<82?e.Location:(Point?)null;
        MouseMove+=(o,e)=>{if(drag is Point start&&e.Button==MouseButtons.Left)Location=new Point(Cursor.Position.X-start.X,Cursor.Position.Y-start.Y);};
        MouseUp+=(o,e)=>drag=null;MouseCaptureChanged+=(o,e)=>{if(!Capture)drag=null;};
        KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape&&!working)Go(page==Page.Member?Page.Team:Page.Home);};
        timer.Tick+=async(o,e)=>{var look=LookForUpdate();await Poll();await look;};
        Shown+=async(o,e)=>{
            Go(Page.Home);
            if(preview)return;
            await Work(()=>s.Start(),"");
            timer.Start();
        };
        FormClosing+=async(o,e)=>{
            if(closing)return;
            e.Cancel=true;
            if(working){Say(L("Дождись завершения операции","Wait until the operation is finished"));return;}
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
    int ReadScene(){
        try{
            var file=new FileInfo(SceneFile);
            if(file.Exists&&file.Length<=64)
                return Math.Max(0,Array.IndexOf(Scenes,File.ReadAllText(file.FullName).Trim()));
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){}
        return 0;
    }
    void NextScene(){
        int next=(scene+1)%Scenes.Length;
        Art.Landscape(Scenes[next],cover,shade);
        scene=next;
        // Don't rebuild the page or interrupt a transfer when cycling backgrounds.
        Controls.OfType<ActionKey>().Single(b=>b.Scene).Text=SceneLabel;
        Invalidate(true);
        if(preview)return;
        try{
            File.WriteAllText(SceneFile,Scenes[scene]);
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){
            Say(L("Не удалось сохранить выбор фона","Could not save your background preference"));
        }
    }
    void Say(string text){notice=text;Invalidate();}
    string UserName=>s.Host?L("Администратор","Administrator"):s.Name??L("Профиль","Profile");
    string UserRole=>s.Host?L("Управление командой","Manages the team"):s.Name==null?L("Скопировать ID","Copy ID"):Station.Role(s.CanPublish);
    bool Has(Branch b)=>b.Installed!=null&&(preview||b.Playable);
    bool NeedsUpdate=>s.Current.Outdated;
    bool Installed=>Has(s.Current);
    string MainTitle=>s.Download?L("Загрузка…","Downloading…"):!Installed?L("Установить","Install"):NeedsUpdate?L("Обновить","Update"):L("Играть","Play");
    void RefreshHome(){
        if(profile!=null&&!profile.IsDisposed){profile.Text=UserName;profile.Subtitle=UserRole;profile.Invalidate();}
        if(cta!=null&&!cta.IsDisposed){
            cta.Text=MainTitle;
            cta.Enabled=!working&&!s.Download&&(Installed||s.Offer!=null);
        }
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
        if(page==Page.Branches||next==Page.Branches)offset=0;
        Go(next);
    }
    void Go(Page next){
        if(page==Page.Build&&source!=null&&!source.IsDisposed){folder=source.Text;version=release.Text;changelog=notes.Text;line=target.Text;}
        // One program for everybody. The rights decide which tabs are visible.
        if((next==Page.Build||next==Page.Team)&&!s.CanPublish||next==Page.Member&&!s.Host)next=Page.Home;
        page=next;drawn=Look();SuspendLayout();
        foreach(Control c in Controls.Cast<Control>().ToArray())c.Dispose();
        cta=null;
        profile=ButtonAt(UserName,27,15,233,52,()=>Navigate(page==Page.Profile?Page.Home:Page.Profile),false,true);
        profile.Profile=true;profile.Subtitle=UserRole;profile.AccessibleName=L("Профиль и ID","Profile and ID");
        if(s.CanPublish){
            ButtonAt(L("Игра","Game"),306,20,104,40,()=>Navigate(Page.Home),page==Page.Home,true).Plain=true;
            ButtonAt(L("Команда","Team"),418,20,126,40,()=>Navigate(Page.Team),page==Page.Team||page==Page.Member,true).Plain=true;
            ButtonAt(L("Публикация","Publishing"),552,20,151,40,()=>Navigate(Page.Build),page==Page.Build,true).Plain=true;
        }
        // The language is taken from Windows until the player chooses another one.
        if(page!=Page.Member)ButtonAt(Russian?"RU":"EN",W-157,21,44,37,()=>{if(working)return;Russian=!Russian;if(!preview)File.WriteAllText(Path.Combine(s.Root,"language.txt"),Russian?"ru":"en");notice="";Go(page);},false,true).Chrome=true;
        ButtonAt("–",W-107,21,39,37,()=>WindowState=FormWindowState.Minimized,false,true).Chrome=true;
        ButtonAt("×",W-62,21,39,37,Close,false,true).Chrome=true;
        switch(page){
            case Page.Home:
                cta=ButtonAt(MainTitle,48,H-109,276,65,MainAction,true,true);cta.Hero=true;
                if(s.Branches.Length>1)ButtonAt(L("Ветка:  ","Branch:  ")+s.Current.Name+"   ▾",340,H-101,268,49,()=>Navigate(Page.Branches),false,true);
                var background=ButtonAt(SceneLabel,W-139,H-61,116,38,NextScene,false,true);
                background.Chrome=background.Scene=true;
                background.AccessibleName=L("Сменить фон","Change background");
                offered=HasUpdate;
                if(offered){
                    ButtonAt(L("Обновить","Update"),612,88,122,36,UpdateLauncher,true);
                    ButtonAt(L("Позже","Later"),742,88,86,36,()=>{postponed=s.Update;Go(Page.Home);});
                }
                break;
            case Page.Profile:
                ButtonAt(L("Копировать ID","Copy ID"),231,334,250,47,()=>{Clipboard.SetText(s.Id);Say(L("ID скопирован","ID copied"));},true);
                ButtonAt(L("Назад","Back"),492,334,132,47,()=>Navigate(Page.Home));
                if(Installed)ButtonAt(L("Восстановить","Repair"),634,334,157,47,()=>Download(true));
                if(s.Host)ButtonAt(L("Архив игрока","Player archive"),632,391,159,44,Pack);
                else if(!string.IsNullOrWhiteSpace(Station.Notes(s.Offer)))
                    ButtonAt(L("Что нового","What's new"),632,391,159,44,()=>Navigate(Page.News));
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
            case Page.Build:
                source=FieldAt(folder,68,227,721,43,L("Выбери папку с BigDig.exe","Choose the folder with BigDig.exe"));
                ButtonAt(L("Выбрать","Choose"),800,227,156,43,Pick);
                release=FieldAt(version,68,320,228,45,L("Номер сборки","Build number"));
                notes=FieldAt(changelog,316,320,640,120,"",true);notes.MaxLength=4096;
                target=FieldAt(line,68,397,180,43,Station.MainName);target.MaxLength=40;
                ButtonAt("▾",256,399,40,39,PickBranch);
                ButtonAt(L("Опубликовать","Publish"),68,460,238,53,Publish,true);
                ButtonAt(L("Папка игры","Game folder"),320,460,158,53,()=>Process.Start("explorer.exe","\""+(s.Host?s.Cache:s.Root)+"\""));
                break;
        }
        ResumeLayout();RefreshHome();
    }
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
        if(!working&&!closing&&page==Page.Home&&offered!=HasUpdate)Go(page);
    }
    // The new program waits until this one is closed. An unfinished download continues after the restart.
    async void UpdateLauncher(){
        if(s.Host&&s.Roster.Any(p=>p.Online&&p.Loading)&&!Confirm(L("Кто-то сейчас скачивает сборку. Закачка прервётся и продолжится после перезапуска.","Someone is downloading a build. The download will pause and continue after the restart."),L("Обновить лаунчер?","Update the launcher?"),L("Обновить","Update")))return;
        if(!await Work(()=>s.InstallUpdate(),L("Перезапускаем лаунчер…","Restarting the launcher…")))return;
        try{Process.Start(new ProcessStartInfo(s.Program,"--after "+Process.GetCurrentProcess().Id+LaunchArguments){WorkingDirectory=Path.GetDirectoryName(s.Program),UseShellExecute=false});}
        catch(Exception ex){s.UndoUpdate();Say(L("Не удалось запустить новую версию: ","Could not start the new version: ")+ex.Message);return;}
        Close();
    }
    void TeamControls(){
        var list=s.Roster;
        offset=Math.Max(0,Math.Min(offset,(list.Length-1)/Rows*Rows));
        if(s.Host){
            ButtonAt(L("+ Добавить","+ Add"),816,129,144,40,()=>OpenMember(""),true);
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
    void BranchControls(){
        var list=s.Branches;
        offset=Math.Max(0,Math.Min(offset,(list.Length-1)/Rows*Rows));
        space=s.FreeSpace<0?"":L("Свободно на диске  ","Free disk space  ")+(s.FreeSpace/1073741824d).ToString("0")+L(" ГиБ"," GiB");
        ButtonAt(L("Назад","Back"),816,129,144,40,()=>Navigate(Page.Home));
        for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
            var b=list[offset+i];int y=227+52*i;
            if(b!=s.Current)ButtonAt(L("Выбрать","Choose"),706,y,110,36,()=>SelectBranch(b),true);
            if(s.Host?!b.Main:b.Stored)ButtonAt(s.Host?L("Закрыть","Close"):L("Удалить","Remove"),826,y,134,36,()=>DropBranch(b));
        }
        Pager(list.Length);
    }
    // Only the choice changes. The files of the other branches stay in their own folders.
    async void SelectBranch(Branch b){if(await Work(()=>s.Select(b),""))Navigate(Page.Home);}
    async void DropBranch(Branch b){
        if(s.Host){
            if(!Confirm(L("Ветка ","Branch ")+b.Name+L(" пропадёт из раздачи, а её файлы удалятся с этого компьютера. У игроков останется только то, что уже установлено."," will no longer be shared, and its files will be deleted from this computer. Players keep only what they have installed."),L("Закрыть ветку?","Close the branch?"),L("Закрыть ветку","Close branch")))return;
        }else if(!Confirm(b.Closed?L("Администратор закрыл ветку ","The administrator closed branch ")+b.Name+L(". Скачать её снова не получится.",". You will not be able to download it again."):L("Файлы ветки ","The files of branch ")+b.Name+L(" удалятся с этого компьютера. Позже её можно скачать снова."," will be deleted from this computer. You can download it again later."),L("Удалить с компьютера?","Remove from this computer?"),L("Удалить","Remove")))return;
        if(await Work(()=>{if(s.Host)s.CloseBranch(b);else s.Remove(b);},s.Host?L("Ветка ","Branch ")+b.Name+L(" закрыта"," is closed"):L("Ветка ","Branch ")+b.Name+L(" удалена с компьютера"," was removed from this computer")))Go(Page.Branches);
    }
    void PickBranch(){
        var menu=new ContextMenuStrip{BackColor=Art.Card,ForeColor=Art.Light,ShowImageMargin=false,Font=target.Font};
        foreach(var b in s.Branches.Where(b=>!b.Closed))menu.Items.Add(b.Name,null,(o,e)=>target.Text=b.Name);
        menu.Closed+=(o,e)=>BeginInvoke((Action)menu.Dispose);
        menu.Show(target.Parent,new Point(0,target.Parent.Height+2));
    }
    void OpenMember(string id){
        if(working)return;
        selection=id;editor=id!=""&&s.IsEditor(id);notice="";Go(Page.Member);
    }
    void MemberControls(){
        bool known=selection!="";
        inputId=FieldAt(selection,231,217,562,40,L("ID из профиля игрока","ID from the player's profile"));inputId.ReadOnly=known;
        inputName=FieldAt(known?s.Peers[selection]:"",231,292,562,40,L("Имя в игре","Player name"));inputName.MaxLength=32;
        ActionKey t=null,pub=null;
        Action<bool> setRole=flag=>{editor=flag;t.Primary=!editor;pub.Primary=editor;Invalidate();};
        t=ButtonAt(L("Тестер","Tester"),231,367,276,41,()=>setRole(false),!editor);
        pub=ButtonAt(L("Паблишер","Publisher"),517,367,276,41,()=>setRole(true),editor);
        ButtonAt(known?L("Сохранить","Save"):L("Добавить","Add"),231,452,230,47,()=>SaveMember(false),true);
        ButtonAt(L("Назад","Back"),472,452,132,47,()=>Navigate(Page.Team));
        if(known)ButtonAt(L("Удалить","Remove"),636,452,157,47,()=>SaveMember(true));
    }
    async void SaveMember(bool remove){
        var id=inputId.Text.Trim().ToUpperInvariant();var name=inputName.Text.Trim();bool role=editor;
        if(selection==""&&s.Peers.ContainsKey(id)){Say(L("Этот игрок уже есть. Нажми «Изменить» в списке.","This player is already in the team. Press \"Edit\" in the list."));return;}
        if(remove&&!Confirm(L("Отключить ","Disconnect ")+name+L(" от будущих обновлений?"," from future updates?"),L("Удалить участника","Remove the member"),L("Удалить","Remove")))return;
        if(!remove&&role&&!s.IsEditor(id)&&!Confirm(name+L(" сможет публиковать исполняемые сборки для всей команды."," will be able to publish builds that run on every computer of the team."),L("Дать права паблишера?","Make this member a publisher?"),L("Подтвердить","Confirm")))return;
        // The other players stay connected while the list changes.
        bool ok=await Work(()=>{s.Member(id,name,role,remove);s.Start();},remove?L("Участник удалён","The member was removed"):L("Изменения сохранены","Changes saved"));
        if(ok){selection="";editor=false;Go(Page.Team);}
    }
    void Pick(){
        using(var d=new FolderBrowserDialog{Description=L("Папка сборки BigDig","Folder with the BigDig build"),ShowNewFolderButton=false}){
            if(d.ShowDialog(this)==DialogResult.OK)source.Text=d.SelectedPath;
        }
    }
    async void Publish(){
        var src=source.Text.Trim().Trim('"');var ver=release.Text.Trim();var description=notes.Text;var name=Station.BranchName(target.Text);
        if(!File.Exists(Path.Combine(src,"BigDig.exe"))||string.IsNullOrWhiteSpace(ver)){Say(L("Укажи папку с BigDig.exe и номер версии","Choose the folder with BigDig.exe and enter a version"));return;}
        if(!Confirm(s.Find(name)?.Closed==false?L("Версия ","Version ")+ver+L(" станет последней в ветке "," will become the latest one in branch ")+name+L(" у всей команды."," for the whole team."):L("Появится новая ветка ","A new branch ")+name+L(" с версией "," with version ")+ver+L(". Игроки смогут скачать её отдельно и переключаться, "," will appear. Players can download it separately and switch, ")+Station.MainName+L(" не изменится."," stays the same."),L("Опубликовать сборку?","Publish the build?"),L("Опубликовать","Publish")))return;
        await Work(()=>{s.Publish(src,ver,description,name);File.WriteAllText(Path.Combine(s.Root,"source.txt"),src);},
            s.Host?L("Опубликована версия ","Published version ")+ver+"   ·   "+name:L("Сборка отправляется администратору","Sending the build to the administrator"));
        if(!s.Host)pending=s.Pending;
    }
    void MainAction(){
        if(!Installed||NeedsUpdate){Download(false);return;}
        Process.Start(new ProcessStartInfo(Path.Combine(s.Game,"BigDig.exe")){WorkingDirectory=s.Game,UseShellExecute=false});
    }
    async void Download(bool repair){
        if(repair&&!Confirm(L("Проверить и заново установить последнюю сборку?","Check the files and install the latest build again?"),L("Проверка игры","Repair the game"),L("Восстановить","Repair")))return;
        if(page!=Page.Home)Navigate(Page.Home);
        // The owner already has the files on this computer, a player receives them from the owner.
        var b=s.Current;
        if(s.Host)await Install(b);
        else await Work(()=>{s.SetDownload(b,true);s.Start();if(repair)s.Repair(b);},"");
    }
    async Task Install(Branch b){
        // A branch may finish downloading while another page is open.
        if(await Work(()=>s.Apply(b),"")&&(page==Page.Home||page==Page.Branches))Go(page);
    }
    async Task<bool> Work(Action operation,string ok){
        if(working)return false;
        working=true;Say(L("Подготовка…","Preparing…"));
        foreach(Control c in Controls)if((c is ActionKey b&&!b.Chrome)||c is Field)c.Enabled=false;
        try{
            while(polling)await Task.Delay(50);
            await Task.Run(operation);
            Say(ok);return true;
        }catch(Exception e){Say(e.Message);return false;}
        finally{
            working=false;
            foreach(Control c in Controls)if(c is ActionKey||c is Field)c.Enabled=true;
            RefreshHome();
        }
    }
    async Task Poll(){
        if(working||polling||closing)return;
        if(!s.Running){
            if(s.Peers.Count>0)await Work(()=>s.Start(),"");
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
        if(working||closing)return;
        if(command=="apply")await Install(s.Ready);
        else if(s.Host&&command!=null)await Work(()=>s.AcceptUpload(command),L("Сборка принята и опубликована","The build was received and published"));
        else if(command=="access"&&tabs!=s.CanPublish||(page==Page.Home||page==Page.Team||page==Page.Branches)&&drawn!=Look())Go(page);
        if(!string.IsNullOrEmpty(pending)&&pending==s.Receipt){pending=null;Say(L("Сборка опубликована","The build is published"));}
        RefreshHome();
    }
    // Everything that decides which buttons a page has.
    string Look()=>s.Roster.Length+"|"+s.Current.Key+"|"+string.Join("|",s.Branches.Select(b=>b.Key+","+Station.Revision(b.Offer)+","+b.Stored+","+b.Closed));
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
            string prompt=s.Current.Closed?L("Администратор закрыл эту ветку, обновлений больше не будет","The administrator closed this branch, there will be no more updates"):s.Host&&s.Offer==null?L("Опубликуй первую сборку на вкладке «Публикация»","Publish the first build on the \"Publishing\" tab"):Installed&&s.Offer==null?L("Автономный режим","Offline"):s.Offer==null?(s.Name==null?L("Передай свой ID администратору через профиль","Open the profile and send your ID to the administrator"):L("Ожидаем первую сборку","Waiting for the first build")):
                (NeedsUpdate||!Installed)?(L("Размер сборки  ·  ","Build size  ·  ")+(Station.Size(s.Offer)/1073741824d).ToString("0.00")+L(" ГиБ"," GiB")):
                (s.Linked||s.Host?L("Установлена последняя версия","The latest version is installed"):L("Автономный режим","Offline"));
            if(s.Download){
                prompt=s.Linked?s.Current.Hint:SearchHint();
                using(var b=new SolidBrush(Art.Edge))g.FillRectangle(b,50,468,270,5);
                using(var b=new SolidBrush(Art.Amber))g.FillRectangle(b,50,468,(int)Math.Min(270,2.7*s.Current.Progress),5);
            }
            Note(notice.Length>0?notice:prompt,48,432,620);
            if(offered){
                Card(312,80,528,52);
                TextAt(L("Вышел лаунчер ","New launcher ")+s.Update,332,93,274,28,16,true,Art.Amber);
            }
            return;
        }
        if(page==Page.Profile){
            Card(195,135,634,322);
            TextAt(L("Мой профиль","My profile"),229,159,552,39,26,true);
            TextAt(!s.Host&&s.Name==null?L("Отправь ID администратору, чтобы получить доступ","Send your ID to the administrator to get access"):UserName+"    /    "+UserRole,229,206,545,29,16,true,Art.Amber);
            Note(L("ID устройства","Device ID"),229,254);
            TextAt(s.Id,229,278,563,36,13,true);
            Note(notice,229,400,385);return;
        }
        if(page==Page.News){
            Card(195,126,634,343);
            TextAt((s.Current.Main?"":s.Current.Name+"   ·   ")+L("Версия ","Version ")+Station.Version(s.Offer),228,155,550,40,25,true);
            return;
        }
        if(page==Page.Team){
            var list=s.Roster;var branches=s.Branches;
            bool fresh(Player p)=>p.Known&&p.Revision>0&&branches.FirstOrDefault(b=>b.Key==p.Key) is Branch b&&!b.Closed&&p.Revision>=Station.Revision(b.Offer);
            Card(38,110,949,432);
            TextAt(L("Команда","Team"),66,129,200,40,26,true);
            if(s.Master.Offer!=null)TextAt(Station.MainName+"  "+Station.Version(s.Master.Offer)+L("   ·   последняя сборка у ","   ·   up to date: ")+list.Count(fresh)+L(" из "," of ")+list.Length,270,133,530,34,14,true,Art.Amber);
            Note(L("Игрок","Player"),68,186,200);Note(L("Связь","Connection"),366,186,200);Note(L("Сборка","Build"),566,186,200);
            using(var line=new Pen(Art.Edge))g.DrawLine(line,66,215,960,215);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var p=list[offset+i];int y=219+52*i;
                using(var b=new SolidBrush(Art.Edge))g.FillEllipse(b,68,y+8,37,37);
                Art.Person(g,69,y+9,35,Art.Amber);
                TextAt(p.Owner?L("Администратор","Administrator"):p.Name,114,y+3,240,25,16,true);
                TextAt((p.Owner?L("Управляет","Manages"):Station.Role(p.Editor))+(string.IsNullOrEmpty(p.App)?"":L("  ·  лаунчер ","  ·  launcher ")+p.App),114,y+25,250,23,14,false,Station.Older(p.App,s.App)?Art.Amber:Art.Dim);
                using(var b=new SolidBrush(p.Online?Art.Green:Art.Edge))g.FillEllipse(b,369,y+11,9,9);
                TextAt(p.Online?L("В сети","Online"):L("Не в сети","Offline"),384,y+3,170,25,15,false,p.Online?Art.Light:Art.Dim);
                Note(p.Owner&&s.Host?L("этот компьютер","this computer"):p.Online?p.Link:p.Seen.Year>2000?L("видели ","seen ")+p.Seen.ToLocalTime().ToString("dd.MM HH:mm"):L("подключений не было","never connected"),384,y+25,176);
                string build,state;Color mark=Art.Dim;var own=branches.FirstOrDefault(b=>b.Key==p.Key);
                if(!p.Known){build=L("Нет данных","No data");state=p.Online?L("старая версия лаунчера","old launcher"):"";}
                else if(p.Loading){build=p.Percent>=0&&p.Online?L("Скачивает  ","Downloading  ")+p.Percent.ToString("0")+"%":L("Скачивает","Downloading");state=p.Revision>0?L("сейчас ","now ")+p.Version:L("первая установка","first install");mark=Art.Amber;}
                else if(p.Revision==0){build=L("Не скачана","Not downloaded");state=L("игра не установлена","the game is not installed");}
                else if(own==null||own.Closed){build=p.Version;state=L("ветка закрыта","closed branch");}
                else if(fresh(p)){build=p.Version;state=L("последняя","latest");mark=Art.Green;}
                else{build=p.Version;state=L("устарела","outdated");mark=Art.Amber;}
                if(p.Known&&branches.Length>1&&own!=null)state=own.Name+(state==""?"":"  ·  "+state);
                TextAt(build,566,y+3,276,25,15,true,p.Known&&(p.Revision>0||p.Loading)?Art.Light:Art.Dim);
                TextAt(state,566,y+25,276,23,14,false,mark);
            }
            if(list.Length>Rows)Note(L("Страница ","Page ")+(offset/Rows+1)+L(" из "," of ")+((list.Length+Rows-1)/Rows),68,496);
            else if(list.Length<2)Note(s.Host?L("Добавь первого игрока: попроси у него ID из профиля лаунчера.","Add the first player: ask for the ID from their launcher profile."):L("Список придёт от администратора.","The list comes from the administrator."),68,300,600);
        }else if(page==Page.Branches){
            var list=s.Branches;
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
                if(b.Download){state=L("Скачивает  ","Downloading  ")+b.Progress.ToString("0")+"%";more=Has(b)?L("сейчас ","now ")+Station.Version(b.Installed):L("первая установка","first install");mark=Art.Amber;}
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
            TextAt(selection!=""?L("Участник","Member"):L("Новый участник","New member"),229,133,552,40,26,true);
            Note(L("ID устройства","Device ID"),231,190);Note(L("Имя","Name"),231,265);Note(L("Роль","Role"),231,340);
            Note(editor?L("Выпускает сборки для всех и видит, у кого какая сборка","Publishes builds for everyone and sees who has which build"):L("Получает обновления и запускает игру","Gets updates and plays the game"),231,413,560);
        }else if(page==Page.Build){
            Card(38,110,949,432);
            TextAt(L("Публикация","Publishing"),66,133,383,43,26,true);
            TextAt(s.Master.Offer==null?L("Нет опубликованных сборок","No published builds"):L("В раздаче   ·   ","Shared   ·   ")+Station.MainName+" "+Station.Version(s.Master.Offer)+(s.Branches.Any(b=>!b.Main&&!b.Closed)?L("   ·   ещё веток: ","   ·   other branches: ")+s.Branches.Count(b=>!b.Main&&!b.Closed):""),420,141,536,29,16,true,Art.Amber);
            Note(L("Папка с BigDig.exe","Folder with BigDig.exe"),66,197);
            Note(L("Версия","Version"),66,292,200);Note(L("Ветка","Branch"),66,371,200);Note(L("Что изменилось","What has changed"),315,292);
            Note(s.Host?L("Подписывает и раздаёт этот ПК","Signed and shared by this PC"):!string.IsNullOrEmpty(pending)?L("Ожидаем подтверждения администратора","Waiting for the administrator"):L("Публикация через ПК администратора","Published through the administrator's PC"),540,463,407);
            Note(L("Новое название в поле «Ветка» создаст ещё одну ветку","A new name in the \"Branch\" field creates another branch"),540,487,420);
        }
        TextAt(notice,48,548,918,34,14,false,Art.Amber);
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
                if(!test&&!host&&!File.Exists(team)&&!File.Exists(Path.Combine(root,"settings.xml"))){
                    if(!Confirm(L("Рядом с программой нет файла team.txt от администратора. Если тебя пригласили в команду, попроси прислать архив ещё раз.\r\n\r\nНовая команда получит свой список игроков и свои сборки.","There is no team.txt from an administrator next to the program. If you were invited to a team, ask for the archive again.\r\n\r\nA new team gets its own list of players and its own builds."),L("Создать новую команду?","Create a new team?"),L("Создать команду","Create a team")))return;
                    host=true;
                }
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
        s.Master.Installed=new XElement("release",new XAttribute("revision",2),new XAttribute("version","2026.12.24-1304"));
        title(L("Играть","Play"),"Play action");shot("play");
        Controls.OfType<ActionKey>().Single(b=>b.Text==L("Позже","Later")).PerformClick();if(offered)throw new Exception("Postponed update");
        var background=Controls.OfType<ActionKey>().Single(b=>b.Scene);
        bool showScenes=role=="player"&&language=="ru-";
        if(showScenes)shot("home");
        for(int i=1;i<=Scenes.Length;i++){
            background.PerformClick();
            if(scene!=i%Scenes.Length||background.Text!=SceneLabel||page!=Page.Home||offered)throw new Exception("Background switch "+i);
            if(showScenes&&scene!=0)shot(Path.GetFileNameWithoutExtension(Scenes[scene]).ToLowerInvariant());
        }
        Controls.OfType<ActionKey>().Single(b=>b.Text.StartsWith(L("Ветка:","Branch:"))).PerformClick();shot("branches");
        int drops=Controls.OfType<ActionKey>().Count(b=>b.Text==(role=="owner"?L("Закрыть","Close"):L("Удалить","Remove"))),picks=Controls.OfType<ActionKey>().Count(b=>b.Text==L("Выбрать","Choose"));
        if(page!=Page.Branches||drops!=(role=="owner"?2:3)||picks!=s.Branches.Length-1)throw new Exception("Branch page of "+role+": "+drops+", "+picks);
        profile.PerformClick();if(page!=Page.Profile)throw new Exception("Profile menu");shot("profile");
        var tabs=Controls.OfType<ActionKey>().Where(b=>b.Plain).Select(b=>b.Text).ToArray();
        if(string.Join(",",tabs)!=(role=="player"?"":L("Игра,Команда,Публикация","Game,Team,Publishing")))throw new Exception("Tabs of "+role+": "+string.Join(",",tabs));
        Go(Page.Member);if((page==Page.Member)!=(role=="owner"))throw new Exception("Member page of "+role);
        if(role=="player"){Go(Page.Team);if(page!=Page.Home)throw new Exception("Team page of player");return;}
        Controls.OfType<ActionKey>().Single(b=>b.Text==L("Команда","Team")).PerformClick();shot("team");
        int edits=Controls.OfType<ActionKey>().Count(b=>b.Text==L("Изменить","Edit"));
        if(edits!=(role=="owner"?Rows-1:0))throw new Exception("Edit buttons of "+role+": "+edits);
        if(role=="owner"){Controls.OfType<ActionKey>().First(b=>b.Text==L("Изменить","Edit")).PerformClick();if(page!=Page.Member)throw new Exception("Member page");shot("member");}
        Controls.OfType<ActionKey>().Single(b=>b.Text==L("Публикация","Publishing")).PerformClick();((Field)notes.Parent).TestScroll();shot("publish");
    }
}
}
