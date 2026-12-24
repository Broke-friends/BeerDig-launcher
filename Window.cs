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
    readonly Bitmap cover,shade,logo;
    readonly Timer timer=new Timer{Interval=2200};
    readonly bool preview;
    bool working,polling,closing,editor;
    string notice="",selection="",pending="",postponed="";
    bool offered;
    int offset,failures;
    string drawn="",space="";
    Page page;
    Point drag;
    ActionKey profile,cta;
    string folder="",version="",changelog="",line=Station.MainName;
    TextBox inputId,inputName,source,release,notes,target;
    public Window(Station station,bool demo){
        s=station;preview=demo;
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
        ClientSize=new Size(W,H);BackColor=Art.Bg;DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;
        KeyPreview=true;Text="BigDig";
        using(var path=Art.Round(ClientRectangle,18))Region=new Region(path);
        cover=Art.Landscape(W,H,false);shade=Art.Landscape(W,H,true);logo=Art.Resource("Logo.png");
        if(File.Exists(Path.Combine(s.Root,"source.txt")))folder=File.ReadAllText(Path.Combine(s.Root,"source.txt"));
        version=DateTime.Now.ToString("yyyy.MM.dd-HHmm");
        if(!s.Host)pending=s.Pending;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        s.Report=msg=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>Say(msg)));};
        MouseDown+=(o,e)=>{if(e.Button==MouseButtons.Left&&e.Y<82){drag=e.Location;Capture=true;}};
        MouseMove+=(o,e)=>{if(Capture&&e.Button==MouseButtons.Left)Location=new Point(Cursor.Position.X-drag.X,Cursor.Position.Y-drag.Y);};
        MouseUp+=(o,e)=>Capture=false;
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
            if(working){Say("Дождись завершения операции");return;}
            timer.Stop();working=true;Say("Завершаем передачу…");
            while(polling)await Task.Delay(60);
            try{await Task.Run(()=>s.Stop());closing=true;BeginInvoke((Action)Close);}
            catch(Exception ex){working=false;timer.Start();Say(ex.Message);}
        };
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();cover.Dispose();shade.Dispose();logo.Dispose();}
        base.Dispose(disposing);
    }
    void Say(string text){notice=text;Invalidate();}
    string UserName=>s.Host?"Администратор":s.Name??"Профиль";
    string UserRole=>s.Host?"Управление командой":s.Name==null?"Скопировать ID":Station.Role(s.CanPublish);
    bool Has(Branch b)=>b.Installed!=null&&(preview||b.Playable);
    bool NeedsUpdate=>s.Current.Outdated;
    bool Installed=>Has(s.Current);
    string MainTitle=>s.Download?"Загрузка…":!Installed?"Установить":NeedsUpdate?"Обновить":"Играть";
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
        profile.Profile=true;profile.Subtitle=UserRole;profile.AccessibleName="Профиль и ID";
        if(s.CanPublish){
            ButtonAt("Игра",306,20,104,40,()=>Navigate(Page.Home),page==Page.Home,true).Plain=true;
            ButtonAt("Команда",418,20,126,40,()=>Navigate(Page.Team),page==Page.Team||page==Page.Member,true).Plain=true;
            ButtonAt("Публикация",552,20,151,40,()=>Navigate(Page.Build),page==Page.Build,true).Plain=true;
        }
        ButtonAt("–",W-107,21,39,37,()=>WindowState=FormWindowState.Minimized,false,true).Chrome=true;
        ButtonAt("×",W-62,21,39,37,Close,false,true).Chrome=true;
        switch(page){
            case Page.Home:
                cta=ButtonAt(MainTitle,48,H-109,276,65,MainAction,true,true);cta.Hero=true;
                if(s.Branches.Length>1)ButtonAt("Ветка:  "+s.Current.Name+"   ▾",340,H-101,268,49,()=>Navigate(Page.Branches),false,true);
                offered=HasUpdate;
                if(offered){
                    ButtonAt("Обновить",612,88,122,36,UpdateLauncher,true);
                    ButtonAt("Позже",742,88,86,36,()=>{postponed=s.Update;Go(Page.Home);});
                }
                break;
            case Page.Profile:
                ButtonAt("Копировать ID",231,334,250,47,()=>{Clipboard.SetText(s.Id);Say("ID скопирован");},true);
                ButtonAt("Назад",492,334,132,47,()=>Navigate(Page.Home));
                if(Installed)ButtonAt("Восстановить",634,334,157,47,()=>Download(true));
                if(s.Host)ButtonAt("Архив игрока",632,391,159,44,Pack);
                else if(!string.IsNullOrWhiteSpace(Station.Notes(s.Offer)))
                    ButtonAt("Что нового",632,391,159,44,()=>Navigate(Page.News));
                break;
            case Page.News:
                FieldAt(Station.Notes(s.Offer).Replace("\r\n","\n").Replace("\n",Environment.NewLine),230,218,564,157,"",true).ReadOnly=true;
                ButtonAt("Назад",230,391,180,42,()=>Navigate(Page.Home),true);
                break;
            case Page.Team:
                TeamControls();break;
            case Page.Branches:
                BranchControls();break;
            case Page.Member:
                MemberControls();break;
            case Page.Build:
                source=FieldAt(folder,68,227,721,43,"Выбери папку с BigDig.exe");
                ButtonAt("Выбрать",800,227,156,43,Pick);
                release=FieldAt(version,68,320,228,45,"Номер сборки");
                notes=FieldAt(changelog,316,320,640,120,"",true);notes.MaxLength=4096;
                target=FieldAt(line,68,397,180,43,Station.MainName);target.MaxLength=40;
                ButtonAt("▾",256,399,40,39,PickBranch);
                ButtonAt("Опубликовать",68,460,238,53,Publish,true);
                ButtonAt("Папка игры",320,460,158,53,()=>Process.Start("explorer.exe","\""+(s.Host?s.Cache:s.Root)+"\""));
                break;
        }
        ResumeLayout();RefreshHome();
    }
    void Pack(){
        using(var d=new SaveFileDialog{FileName="BigDigLauncher.zip",Filter="ZIP|*.zip",OverwritePrompt=true}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            string dest=d.FileName,program=AppDomain.CurrentDomain.BaseDirectory;
            if(dest.StartsWith(s.Root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Выбери другую папку");
            _=Work(()=>s.PackClient(program,dest),"Архив игрока готов");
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
        if(s.Host&&s.Roster.Any(p=>p.Online&&p.Loading)&&!Confirm("Кто-то сейчас скачивает сборку. Закачка прервётся и продолжится после перезапуска.","Обновить лаунчер?","Обновить"))return;
        if(!await Work(()=>s.InstallUpdate(),"Перезапускаем лаунчер…"))return;
        try{Process.Start(new ProcessStartInfo(s.Program,"--after "+Process.GetCurrentProcess().Id+LaunchArguments){WorkingDirectory=Path.GetDirectoryName(s.Program),UseShellExecute=false});}
        catch(Exception ex){s.UndoUpdate();Say("Не удалось запустить новую версию: "+ex.Message);return;}
        Close();
    }
    void TeamControls(){
        var list=s.Roster;
        offset=Math.Max(0,Math.Min(offset,(list.Length-1)/Rows*Rows));
        if(s.Host){
            ButtonAt("+ Добавить",816,129,144,40,()=>OpenMember(""),true);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var p=list[offset+i];
                if(!p.Owner)ButtonAt("Изменить",850,227+52*i,110,36,()=>OpenMember(p.Id));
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
        space=s.FreeSpace<0?"":"Свободно на диске  "+(s.FreeSpace/1073741824d).ToString("0")+" ГиБ";
        ButtonAt("Назад",816,129,144,40,()=>Navigate(Page.Home));
        for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
            var b=list[offset+i];int y=227+52*i;
            if(b!=s.Current)ButtonAt("Выбрать",706,y,110,36,()=>SelectBranch(b),true);
            if(s.Host?!b.Main:b.Stored)ButtonAt(s.Host?"Закрыть":"Удалить",826,y,134,36,()=>DropBranch(b));
        }
        Pager(list.Length);
    }
    // Only the choice changes. The files of the other branches stay in their own folders.
    async void SelectBranch(Branch b){if(await Work(()=>s.Select(b),""))Navigate(Page.Home);}
    async void DropBranch(Branch b){
        if(s.Host){
            if(!Confirm("Ветка "+b.Name+" пропадёт из раздачи, а её файлы удалятся с этого компьютера. У игроков останется только то, что уже установлено.","Закрыть ветку?","Закрыть ветку"))return;
        }else if(!Confirm(b.Closed?"Администратор закрыл ветку "+b.Name+". Скачать её снова не получится.":"Файлы ветки "+b.Name+" удалятся с этого компьютера. Позже её можно скачать снова.","Удалить с компьютера?","Удалить"))return;
        if(await Work(()=>{if(s.Host)s.CloseBranch(b);else s.Remove(b);},s.Host?"Ветка "+b.Name+" закрыта":"Ветка "+b.Name+" удалена с компьютера"))Go(Page.Branches);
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
        inputId=FieldAt(selection,231,217,562,40,"ID из профиля игрока");inputId.ReadOnly=known;
        inputName=FieldAt(known?s.Peers[selection]:"",231,292,562,40,"Имя в игре");inputName.MaxLength=32;
        ActionKey t=null,pub=null;
        Action<bool> setRole=flag=>{editor=flag;t.Primary=!editor;pub.Primary=editor;Invalidate();};
        t=ButtonAt("Тестер",231,367,276,41,()=>setRole(false),!editor);
        pub=ButtonAt("Паблишер",517,367,276,41,()=>setRole(true),editor);
        ButtonAt(known?"Сохранить":"Добавить",231,452,230,47,()=>SaveMember(false),true);
        ButtonAt("Назад",472,452,132,47,()=>Navigate(Page.Team));
        if(known)ButtonAt("Удалить",636,452,157,47,()=>SaveMember(true));
    }
    async void SaveMember(bool remove){
        var id=inputId.Text.Trim().ToUpperInvariant();var name=inputName.Text.Trim();bool role=editor;
        if(selection==""&&s.Peers.ContainsKey(id)){Say("Этот игрок уже есть. Нажми «Изменить» в списке.");return;}
        if(remove&&!Confirm("Отключить "+name+" от будущих обновлений?","Удалить участника","Удалить"))return;
        if(!remove&&role&&!s.IsEditor(id)&&!Confirm(name+" сможет публиковать исполняемые сборки для всей команды.","Дать права паблишера?","Подтвердить"))return;
        // The other players stay connected while the list changes.
        bool ok=await Work(()=>{s.Member(id,name,role,remove);s.Start();},remove?"Участник удалён":"Изменения сохранены");
        if(ok){selection="";editor=false;Go(Page.Team);}
    }
    void Pick(){
        using(var d=new FolderBrowserDialog{Description="Папка сборки BigDig",ShowNewFolderButton=false}){
            if(d.ShowDialog(this)==DialogResult.OK)source.Text=d.SelectedPath;
        }
    }
    async void Publish(){
        var src=source.Text.Trim().Trim('"');var ver=release.Text.Trim();var description=notes.Text;var name=Station.BranchName(target.Text);
        if(!File.Exists(Path.Combine(src,"BigDig.exe"))||string.IsNullOrWhiteSpace(ver)){Say("Укажи папку с BigDig.exe и номер версии");return;}
        if(!Confirm(s.Find(name)?.Closed==false?"Версия "+ver+" станет последней в ветке "+name+" у всей команды.":"Появится новая ветка "+name+" с версией "+ver+". Игроки смогут скачать её отдельно и переключаться, "+Station.MainName+" не изменится.","Опубликовать сборку?","Опубликовать"))return;
        await Work(()=>{s.Publish(src,ver,description,name);File.WriteAllText(Path.Combine(s.Root,"source.txt"),src);},
            s.Host?"Опубликована версия "+ver+"   ·   "+name:"Сборка отправляется администратору");
        if(!s.Host)pending=s.Pending;
    }
    void MainAction(){
        if(!Installed||NeedsUpdate){Download(false);return;}
        Process.Start(new ProcessStartInfo(Path.Combine(s.Game,"BigDig.exe")){WorkingDirectory=s.Game,UseShellExecute=false});
    }
    async void Download(bool repair){
        if(repair&&!Confirm("Проверить и заново установить последнюю сборку?","Проверка игры","Восстановить"))return;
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
        working=true;Say("Подготовка…");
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
        else if(s.Host&&command!=null)await Work(()=>s.AcceptUpload(command),"Сборка принята и опубликована");
        else if(command=="access"&&tabs!=s.CanPublish||(page==Page.Home||page==Page.Team||page==Page.Branches)&&drawn!=Look())Go(page);
        if(!string.IsNullOrEmpty(pending)&&pending==s.Receipt){pending=null;Say("Сборка опубликована");}
        RefreshHome();
    }
    // Everything that decides which buttons a page has.
    string Look()=>s.Roster.Length+"|"+s.Current.Key+"|"+string.Join("|",s.Branches.Select(b=>b.Key+","+Station.Revision(b.Offer)+","+b.Stored+","+b.Closed));
    string SearchHint(){
        double wait=s.Waiting.TotalSeconds;
        return wait<25?"Подключаемся к администратору…":wait<100?"Ищем администратора. Обычно хватает минуты, ничего нажимать не нужно":
            "Администратор не отвечает. Проверь, что у него открыт лаунчер. Поиск продолжается";
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.DrawImageUnscaled(page==Page.Home?cover:shade,0,0);
        void TextAt(string text,int x,int y,int w,int h,int size,bool bold=false,Color? color=null){
            Art.Type(g,text,x,y,w,h,size,color??Art.Light,bold);
        }
        void Note(string txt,int x,int y,int width=410)=>TextAt(txt,x,y,width,23,14,false,Art.Dim);
        void Card(int x,int y,int width,int h)=>Art.Tile(g,new Rectangle(x,y,width,h),Art.Card,Art.Edge,17);
        if(page==Page.Home){
            g.DrawImage(logo,new Rectangle(59,121,238,270));
            string versionText=Installed?"Версия "+Station.Version(s.Current.Installed):"Закрытое тестирование";
            if(NeedsUpdate&&Installed)versionText="Доступна версия "+Station.Version(s.Offer);
            else if(!Installed&&s.Offer!=null)versionText="Версия "+Station.Version(s.Offer);
            TextAt(versionText,48,396,490,30,17,true);
            string prompt=s.Current.Closed?"Администратор закрыл эту ветку, обновлений больше не будет":s.Host&&s.Offer==null?"Опубликуй первую сборку на вкладке «Публикация»":Installed&&s.Offer==null?"Автономный режим":s.Offer==null?(s.Name==null?"Передай свой ID администратору через профиль":"Ожидаем первую сборку"):
                (NeedsUpdate||!Installed)?("Размер сборки  ·  "+(Station.Size(s.Offer)/1073741824d).ToString("0.00")+" ГиБ"):
                (s.Linked||s.Host?"Установлена последняя версия":"Автономный режим");
            if(s.Download){
                prompt=s.Linked?s.Current.Hint:SearchHint();
                using(var b=new SolidBrush(Art.Edge))g.FillRectangle(b,50,468,270,5);
                using(var b=new SolidBrush(Art.Amber))g.FillRectangle(b,50,468,(int)Math.Min(270,2.7*s.Current.Progress),5);
            }
            Note(notice.Length>0?notice:prompt,48,432,620);
            if(offered){
                Card(312,80,528,52);
                TextAt("Вышел лаунчер "+s.Update,332,93,274,28,16,true,Art.Amber);
            }
            return;
        }
        if(page==Page.Profile){
            Card(195,135,634,322);
            TextAt("Мой профиль",229,159,552,39,26,true);
            TextAt(!s.Host&&s.Name==null?"Отправь ID администратору, чтобы получить доступ":UserName+"    /    "+UserRole,229,206,545,29,16,true,Art.Amber);
            Note("ID устройства",229,254);
            TextAt(s.Id,229,278,563,36,13,true);
            Note(notice.Length>0?notice:"Лаунчер "+Station.AppVersion,229,400,385);return;
        }
        if(page==Page.News){
            Card(195,126,634,343);
            TextAt((s.Current.Main?"":s.Current.Name+"   ·   ")+"Версия "+Station.Version(s.Offer),228,155,550,40,25,true);
            return;
        }
        if(page==Page.Team){
            var list=s.Roster;var branches=s.Branches;
            bool fresh(Player p)=>p.Known&&p.Revision>0&&branches.FirstOrDefault(b=>b.Key==p.Key) is Branch b&&!b.Closed&&p.Revision>=Station.Revision(b.Offer);
            Card(38,110,949,432);
            TextAt("Команда",66,129,200,40,26,true);
            if(s.Master.Offer!=null)TextAt(Station.MainName+"  "+Station.Version(s.Master.Offer)+"   ·   последняя сборка у "+list.Count(fresh)+" из "+list.Length,270,133,530,34,14,true,Art.Amber);
            Note("Игрок",68,186,200);Note("Связь",366,186,200);Note("Сборка",566,186,200);
            using(var line=new Pen(Art.Edge))g.DrawLine(line,66,215,960,215);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var p=list[offset+i];int y=219+52*i;
                using(var b=new SolidBrush(Art.Edge))g.FillEllipse(b,68,y+8,37,37);
                Art.Person(g,69,y+9,35,Art.Amber);
                TextAt(p.Name,114,y+3,240,25,16,true);
                Note(p.Owner?"Управляет командой":Station.Role(p.Editor)+(string.IsNullOrEmpty(p.App)||p.App==s.App?"":"  ·  лаунчер "+p.App),114,y+25,250);
                using(var b=new SolidBrush(p.Online?Art.Green:Art.Edge))g.FillEllipse(b,369,y+11,9,9);
                TextAt(p.Online?"В сети":"Не в сети",384,y+3,170,25,15,false,p.Online?Art.Light:Art.Dim);
                Note(p.Owner&&s.Host?"этот компьютер":p.Online?p.Link:p.Seen.Year>2000?"видели "+p.Seen.ToLocalTime().ToString("dd.MM HH:mm"):"подключений не было",384,y+25,176);
                string build,state;Color mark=Art.Dim;var own=branches.FirstOrDefault(b=>b.Key==p.Key);
                if(!p.Known){build="Нет данных";state=p.Online?"старая версия лаунчера":"";}
                else if(p.Loading){build=p.Percent>=0&&p.Online?"Скачивает  "+p.Percent.ToString("0")+"%":"Скачивает";state=p.Revision>0?"сейчас "+p.Version:"первая установка";mark=Art.Amber;}
                else if(p.Revision==0){build="Не скачана";state="игра не установлена";}
                else if(own==null||own.Closed){build=p.Version;state="ветка закрыта";}
                else if(fresh(p)){build=p.Version;state="последняя";mark=Art.Green;}
                else{build=p.Version;state="устарела";mark=Art.Amber;}
                if(p.Known&&branches.Length>1&&own!=null)state=own.Name+(state==""?"":"  ·  "+state);
                TextAt(build,566,y+3,276,25,15,true,p.Known&&(p.Revision>0||p.Loading)?Art.Light:Art.Dim);
                TextAt(state,566,y+25,276,23,14,false,mark);
            }
            if(list.Length>Rows)Note("Страница "+(offset/Rows+1)+" из "+((list.Length+Rows-1)/Rows),68,496);
            else if(list.Length<2)Note(s.Host?"Добавь первого игрока: попроси у него ID из профиля лаунчера.":"Список придёт от администратора.",68,300,600);
        }else if(page==Page.Branches){
            var list=s.Branches;
            Card(38,110,949,432);
            TextAt("Ветки",66,129,200,40,26,true);
            TextAt(space,270,133,530,34,14,true,Art.Amber);
            Note("Сборка",68,186,200);Note("На этом компьютере",430,186,240);
            using(var pen=new Pen(Art.Edge))g.DrawLine(pen,66,215,960,215);
            for(int i=0;i<Math.Min(Rows,list.Length-offset);i++){
                var b=list[offset+i];int y=219+52*i;var shown=b.Offer??b.Installed;
                TextAt(b.Name,68,y+3,350,25,16,true,b==s.Current?Art.Amber:Art.Light);
                Note(shown==null?"сборок пока нет":Station.Version(shown)+"   ·   "+(Station.Size(shown)/1073741824d).ToString("0.0")+" ГиБ",68,y+25,350);
                string state,more="";Color mark=Art.Dim;
                if(b.Download){state="Скачивает  "+b.Progress.ToString("0")+"%";more=Has(b)?"сейчас "+Station.Version(b.Installed):"первая установка";mark=Art.Amber;}
                else if(!Has(b)){state="Не установлена";more=s.Host?"игроки могут её скачать":"";}
                else if(b.Closed){state="Установлена";more="закрыта, обновлений не будет";}
                else if(b.Outdated){state="Есть обновление";more="сейчас "+Station.Version(b.Installed);mark=Art.Amber;}
                else{state="Установлена";more="последняя версия";mark=Art.Green;}
                TextAt(state,430,y+3,266,25,15,true,mark==Art.Dim?Art.Dim:Art.Light);
                TextAt(more,430,y+25,266,23,14,false,mark);
                if(b==s.Current)TextAt("Выбрана",724,y+8,100,36,14,true,Art.Amber);
            }
            if(list.Length>Rows)Note("Страница "+(offset/Rows+1)+" из "+((list.Length+Rows-1)/Rows),68,496);
            else Note("У каждой ветки своя папка, поэтому переключение ничего не перекачивает",68,496,700);
        }else if(page==Page.Member){
            Card(195,110,634,424);
            TextAt(selection!=""?"Участник":"Новый участник",229,133,552,40,26,true);
            Note("ID устройства",231,190);Note("Имя",231,265);Note("Роль",231,340);
            Note(editor?"Выпускает сборки для всех и видит, у кого какая сборка":"Получает обновления и запускает игру",231,413,560);
        }else if(page==Page.Build){
            Card(38,110,949,432);
            TextAt("Публикация",66,133,383,43,26,true);
            TextAt(s.Master.Offer==null?"Нет опубликованных сборок":"В раздаче   ·   "+Station.MainName+" "+Station.Version(s.Master.Offer)+(s.Branches.Any(b=>!b.Main&&!b.Closed)?"   ·   ещё веток: "+s.Branches.Count(b=>!b.Main&&!b.Closed):""),420,141,536,29,16,true,Art.Amber);
            Note("Папка с BigDig.exe",66,197);
            Note("Версия",66,292,200);Note("Ветка",66,371,200);Note("Что изменилось",315,292);
            Note(s.Host?"Подписывает и раздаёт этот ПК":!string.IsNullOrEmpty(pending)?"Ожидаем подтверждения администратора":"Публикация через ПК администратора",540,463,407);
            Note("Новое название в поле «Ветка» создаст ещё одну ветку",540,487,420);
        }
        TextAt(notice,48,548,918,34,14,false,Art.Amber);
    }
    internal static Func<string,bool> Answer; // replaces the dialogs in the window test
    static bool Confirm(string message,string title,string action=null){
        if(Answer!=null)return Answer(title);
        using(var dialog=new Form{Text=title,FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,BackColor=Art.Card,
            StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(500,233)}){
            using(var border=Art.Round(dialog.ClientRectangle,14))dialog.Region=new Region(border);
            dialog.Controls.Add(new Label{Text=title,Left=24,Top=21,Width=452,Height=34,ForeColor=Art.Amber,Font=new Font("Segoe UI",18,FontStyle.Bold,GraphicsUnit.Pixel)});
            var details=new Field(456,98,message,true,""){Left=22,Top=57};details.Edit.ReadOnly=true;
            dialog.Controls.Add(details);
            var ok=new ActionKey{Left=283,Top=170,Width=195,Height=40,Text=action??"Закрыть",Primary=true,DialogResult=DialogResult.OK,Font=new Font("Segoe UI",14,FontStyle.Bold,GraphicsUnit.Pixel)};
            dialog.Controls.Add(ok);dialog.AcceptButton=ok;
            if(action!=null){
                var cancel=new ActionKey{Text="Отмена",Left=22,Top=170,Width=130,Height=40,DialogResult=DialogResult.Cancel,Font=ok.Font};
                dialog.Controls.Add(cancel);dialog.CancelButton=cancel;dialog.ActiveControl=cancel;
            }else{dialog.CancelButton=ok;dialog.ActiveControl=ok;}
            return dialog.ShowDialog(Form.ActiveForm)==DialogResult.OK;
        }
    }
    internal void Snapshot(string file){
        RefreshHome();Application.DoEvents();
        using(var image=new Bitmap(W,H)){
            DrawToBitmap(image,new Rectangle(0,0,W,H));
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
        bool host=test?role=="owner":File.Exists(Path.Combine(root,"private.xml"));
        using(var mutex=new System.Threading.Mutex(true,"Local\\BigDig-"+root.ToLowerInvariant().GetHashCode().ToString("x"),out bool first)){
            // Version 0.2 had two programs. They must not share the folder with this one.
            if(!test&&(!first||new[]{"BigDigPublisher","BigDigLauncher"}.SelectMany(Process.GetProcessesByName).Any(p=>IsNeighbour(p,dir)))){
                Confirm("Лаунчер уже открыт из этой папки. Закрой его окно и запусти этот ещё раз.","BigDig");return;
            }
            try{
                if(args.Contains("--client-archive")&&!host)throw new InvalidOperationException("Архив игрока создаёт администратор команды.");
                if(!test&&!host&&!File.Exists(team)&&!File.Exists(Path.Combine(root,"settings.xml"))){
                    if(!Confirm("Рядом с программой нет файла team.txt от администратора. Если тебя пригласили в команду, попроси прислать архив ещё раз.\r\n\r\nНовая команда получит свой список игроков и свои сборки.","Создать новую команду?","Создать команду"))return;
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
                        if(test)window.Rehearse(role,dir);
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
    void Rehearse(string role,string dir){
        Action<string> shot=page=>Snapshot(Path.Combine(dir,role+"-"+page+".png"));
        Action<string,string> title=(want,what)=>{Go(Page.Home);if(MainTitle!=want)throw new Exception(what+": "+MainTitle);};
        StartPosition=FormStartPosition.Manual;Location=new Point(-16000,-16000);ShowInTaskbar=false;Show();
        title("Установить","Install action");shot("install");
        s.Master.Installed=new XElement("release",new XAttribute("revision",1),new XAttribute("version","2026.12.22-1910"));
        title("Обновить","Update action");shot("update");
        s.Master.Installed=new XElement("release",new XAttribute("revision",2),new XAttribute("version","2026.12.24-1304"));
        title("Играть","Play action");shot("play");
        Controls.OfType<ActionKey>().Single(b=>b.Text=="Позже").PerformClick();if(offered)throw new Exception("Postponed update");
        Controls.OfType<ActionKey>().Single(b=>b.Text.StartsWith("Ветка:")).PerformClick();shot("branches");
        int drops=Controls.OfType<ActionKey>().Count(b=>b.Text==(role=="owner"?"Закрыть":"Удалить")),picks=Controls.OfType<ActionKey>().Count(b=>b.Text=="Выбрать");
        if(page!=Page.Branches||drops!=(role=="owner"?2:3)||picks!=s.Branches.Length-1)throw new Exception("Branch page of "+role+": "+drops+", "+picks);
        profile.PerformClick();if(page!=Page.Profile)throw new Exception("Profile menu");shot("profile");
        var tabs=Controls.OfType<ActionKey>().Where(b=>b.Plain).Select(b=>b.Text).ToArray();
        if(string.Join(",",tabs)!=(role=="player"?"":"Игра,Команда,Публикация"))throw new Exception("Tabs of "+role+": "+string.Join(",",tabs));
        Go(Page.Member);if((page==Page.Member)!=(role=="owner"))throw new Exception("Member page of "+role);
        if(role=="player"){Go(Page.Team);if(page!=Page.Home)throw new Exception("Team page of player");return;}
        Controls.OfType<ActionKey>().Single(b=>b.Text=="Команда").PerformClick();shot("team");
        int edits=Controls.OfType<ActionKey>().Count(b=>b.Text=="Изменить");
        if(edits!=(role=="owner"?Rows-1:0))throw new Exception("Edit buttons of "+role+": "+edits);
        if(role=="owner"){Controls.OfType<ActionKey>().First(b=>b.Text=="Изменить").PerformClick();if(page!=Page.Member)throw new Exception("Member page");shot("member");}
        Controls.OfType<ActionKey>().Single(b=>b.Text=="Публикация").PerformClick();((Field)notes.Parent).TestScroll();shot("publish");
    }
}
}
