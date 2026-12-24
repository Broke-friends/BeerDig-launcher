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
    enum Page { Home, Team, Build, Profile, News }
    const int W=1024,H=598;
    readonly Station s;
    readonly Bitmap cover,shade,logo;
    readonly Timer timer=new Timer{Interval=2200};
    readonly bool preview;
    bool working,polling,closing,editing,editor;
    string notice="",selection="",pending="",errorUpload;
    readonly HashSet<string> rowRoles=new HashSet<string>();
    int offset;
    KeyValuePair<string,string>[] rows=Array.Empty<KeyValuePair<string,string>>();
    Page page;
    Point drag;
    XElement installed;
    ActionKey profile,cta;
    string folder="",version="",changelog="";
    TextBox inputId,inputName,source,release,notes;
    public Window(Station station,bool demo){
        s=station;preview=demo;
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
        ClientSize=new Size(W,H);BackColor=Art.Bg;DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;
        KeyPreview=true;Text=s.Host?"BigDig Studio":"BigDig";
        using(var path=Art.Round(ClientRectangle,18))Region=new Region(path);
        cover=Art.Landscape(W,H,false);shade=Art.Landscape(W,H,true);logo=Art.Resource("Logo.png");
        if(File.Exists(Path.Combine(s.Root,"source.txt")))folder=File.ReadAllText(Path.Combine(s.Root,"source.txt"));
        version=DateTime.Now.ToString("yyyy.MM.dd-HHmm");
        if(!s.Host){installed=s.Read(s.Game);pending=s.Pending;}
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        s.Report=msg=>{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>Say(msg)));};
        MouseDown+=(o,e)=>{if(e.Button==MouseButtons.Left&&e.Y<82){drag=e.Location;Capture=true;}};
        MouseMove+=(o,e)=>{if(Capture&&e.Button==MouseButtons.Left)Location=new Point(Cursor.Position.X-drag.X,Cursor.Position.Y-drag.Y);};
        MouseUp+=(o,e)=>Capture=false;
        KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape&&!working)Go(s.Host?Page.Team:Page.Home);};
        timer.Tick+=async(o,e)=>await Poll();
        Shown+=async(o,e)=>{
            Go(s.Host?Page.Team:Page.Home);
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
    string UserRole=>s.Host?"BigDig Studio":s.Name==null?"Скопировать ID":Station.Role(s.CanPublish);
    bool NeedsUpdate=>Station.Revision(s.Offer)>Station.Revision(installed);
    bool Installed=>installed!=null&&(preview||File.Exists(Path.Combine(s.Game,"BigDig.exe")));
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
        selection="";editor=false;editing=false;notice="";
        Go(next);
    }
    void Go(Page next){
        if(page==Page.Build&&source!=null&&!source.IsDisposed){folder=source.Text;version=release.Text;changelog=notes.Text;}
        if(next==Page.Build&&!s.CanPublish)next=Page.Home;
        if(next==Page.Team&&!s.Host)next=Page.Home;
        page=next;SuspendLayout();
        foreach(Control c in Controls.Cast<Control>().ToArray())c.Dispose();
        cta=null;
        profile=ButtonAt(UserName,27,15,233,52,()=>Navigate(page==Page.Profile?(s.Host?Page.Team:Page.Home):Page.Profile),false,true);
        profile.Profile=true;profile.Subtitle=UserRole;profile.AccessibleName="Профиль и ID";
        if(s.CanPublish){
            ButtonAt(s.Host?"Команда":"Игра",368,20,126,40,()=>Navigate(s.Host?Page.Team:Page.Home),page==Page.Team||page==Page.Home,true).Plain=true;
            ButtonAt("Публикация",503,20,151,40,()=>Navigate(Page.Build),page==Page.Build,true).Plain=true;
        }
        ButtonAt("–",W-107,21,39,37,()=>WindowState=FormWindowState.Minimized,false,true).Chrome=true;
        ButtonAt("×",W-62,21,39,37,Close,false,true).Chrome=true;
        switch(page){
            case Page.Home:
                cta=ButtonAt(MainTitle,48,H-109,276,65,MainAction,true,true);cta.Hero=true;

                break;
            case Page.Profile:
                ButtonAt("Копировать ID",231,334,250,47,()=>{Clipboard.SetText(s.Id);Say("ID скопирован");},true);
                ButtonAt("Назад",492,334,132,47,()=>Navigate(s.Host?Page.Team:Page.Home));
                if(s.Host)ButtonAt("Архив игрока",634,334,157,47,Pack);
                else if(Installed)ButtonAt("Восстановить",634,334,157,47,()=>Download(true));
                if(!s.Host&&!string.IsNullOrWhiteSpace(Station.Notes(s.Offer)))
                    ButtonAt("Что нового",632,391,159,44,()=>Navigate(Page.News));
                break;
            case Page.News:
                FieldAt(Station.Notes(s.Offer).Replace("\r\n","\n").Replace("\n",Environment.NewLine),230,218,564,157,"",true).ReadOnly=true;
                ButtonAt("Назад",230,391,180,42,()=>Navigate(Page.Home),true);
                break;
            case Page.Team:
                TeamControls();break;
            case Page.Build:
                source=FieldAt(folder,68,227,721,43,"Выбери папку с BigDig.exe");
                ButtonAt("Выбрать",800,227,156,43,Pick);
                release=FieldAt(version,68,320,228,45,"Номер сборки");
                notes=FieldAt(changelog,316,320,640,102,"",true);notes.MaxLength=4096;
                ButtonAt("Опубликовать",68,460,238,53,Publish,true);
                ButtonAt("Папка игры",320,460,158,53,()=>Process.Start("explorer.exe","\""+(s.Host?s.Cache:s.Root)+"\""));
                break;
        }
        ResumeLayout();RefreshHome();
    }
    void Pack(){
        using(var d=new SaveFileDialog{FileName="BigDigTester.zip",Filter="ZIP|*.zip",OverwritePrompt=true}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            string dest=d.FileName,template=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Client.zip");
            if(dest.Equals(template,StringComparison.OrdinalIgnoreCase)||dest.StartsWith(s.Root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Выбери другую папку");
            _=Work(()=>s.PackClient(template,dest),"Архив игрока готов");
        }
    }
    void TeamControls(){
        offset=Math.Max(0,Math.Min(offset,Math.Max(0,(s.Peers.Count-1)/5*5)));
        int i=0;
        rows=s.Peers.Skip(offset).Take(5).ToArray();rowRoles.Clear();foreach(var pair in rows)if(s.IsEditor(pair.Key))rowRoles.Add(pair.Key);
        foreach(var p in rows){
            string id=p.Key;int y=206+54*i++;
            ButtonAt(id==selection?"Выбран":"Изменить",391,y,109,38,()=>{selection=id;editing=true;editor=s.IsEditor(id);Go(Page.Team);},id==selection);
        }
        if(offset>0)ButtonAt("‹",408,488,40,34,()=>{offset-=5;Go(Page.Team);});
        if(offset+5<s.Peers.Count)ButtonAt("›",458,488,40,34,()=>{offset+=5;Go(Page.Team);});
        if(editing)ButtonAt("+ Добавить",826,137,129,36,()=>Navigate(Page.Team));
        inputId=FieldAt(selection,568,205,387,40,"ID из профиля игрока");inputId.ReadOnly=editing;
        inputName=FieldAt(editing?s.Peers[selection]:"",568,281,387,40,"Имя в игре");inputName.MaxLength=32;
        ActionKey t=null,pub=null;
        Action<bool> setRole=flag=>{editor=flag;t.Primary=!editor;pub.Primary=editor;};
        t=ButtonAt("Тестер",568,359,187,41,()=>setRole(false),!editor);
        pub=ButtonAt("Паблишер",765,359,190,41,()=>setRole(true),editor);
        ButtonAt(editing?"Сохранить":"Добавить",568,467,210,47,()=>SaveMember(false),true);
        if(editing)ButtonAt("Удалить",789,467,166,47,()=>SaveMember(true));
    }
    async void SaveMember(bool remove){
        var id=inputId.Text.Trim().ToUpperInvariant();var name=inputName.Text.Trim();bool role=editor;
        if(!editing&&s.Peers.ContainsKey(id)){Say("Этот игрок уже есть. Нажми «Изменить» в списке.");return;}
        if(remove&&!Confirm("Отключить "+name+" от будущих обновлений?","Удалить участника","Удалить"))return;
        if(!remove&&role&&!s.IsEditor(id)&&!Confirm(name+" сможет публиковать исполняемые сборки для всей команды.","Дать права паблишера?","Подтвердить"))return;
        bool ok=await Work(()=>{
            s.Stop();try{s.Member(id,name,role,remove);}finally{s.Start();}
        },remove?"Участник удалён":"Изменения сохранены");
        if(ok){editing=false;selection="";editor=false;Go(Page.Team);}
    }
    void Pick(){
        using(var d=new FolderBrowserDialog{Description="Папка сборки BigDig",ShowNewFolderButton=false}){
            if(d.ShowDialog(this)==DialogResult.OK)source.Text=d.SelectedPath;
        }
    }
    async void Publish(){
        var src=source.Text.Trim().Trim('"');var ver=release.Text.Trim();var description=notes.Text;
        if(!File.Exists(Path.Combine(src,"BigDig.exe"))||string.IsNullOrWhiteSpace(ver)){Say("Укажи папку с BigDig.exe и номер версии");return;}
        if(!Confirm("Версия "+ver+" станет доступна всем участникам команды.","Опубликовать сборку?","Опубликовать"))return;
        await Work(()=>{s.Stop();try{s.Publish(src,ver,description);File.WriteAllText(Path.Combine(s.Root,"source.txt"),src);}finally{s.Start();}},
            s.Host?"Опубликована версия "+ver:"Сборка отправляется администратору");
        if(!s.Host)pending=s.Pending;
    }
    void MainAction(){
        if(!Installed||NeedsUpdate){Download(false);return;}
        if(s.Read(s.Game)==null){Say("Открой профиль и восстанови файлы");return;}
        Process.Start(new ProcessStartInfo(Path.Combine(s.Game,"BigDig.exe")){WorkingDirectory=s.Game,UseShellExecute=false});
    }
    async void Download(bool repair){
        if(repair&&!Confirm("Проверить и заново установить последнюю сборку?","Проверка игры","Восстановить"))return;
        if(page!=Page.Home)Navigate(Page.Home);
        await Work(()=>{s.Stop();s.SetDownload(true);s.Start();if(repair)s.Repair();},"");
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
        string command=null;long before=Station.Revision(s.Offer);
        polling=true;
        try{command=await Task.Run(()=>s.Poll());}
        catch(Exception ex){if(!working)Say(ex.Message);}
        finally{polling=false;}
        if(working||closing)return;
        if(command=="reload"){
            await Work(()=>{s.Stop();s.Start();},"");
            Go(page);
        }else if(command=="apply"){
            bool ok=await Work(()=>{
                s.Stop();
                try{s.Apply();installed=s.Read(s.Game);}
                finally{s.SetDownload(false);s.Start();}
            },"");
            if(ok)Navigate(Page.Home);
        }else if(s.Host&&command!=null&&command!=errorUpload){
            if(!await Work(()=>{s.Stop();try{s.AcceptUpload(command);}finally{s.Start();}},"Сборка принята и опубликована"))errorUpload=command;
        }else if(before!=Station.Revision(s.Offer)&&page==Page.Home)Go(page);
        if(!string.IsNullOrEmpty(pending)&&pending==s.Receipt){pending=null;Say("Сборка опубликована");}
        RefreshHome();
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
            string versionText=Installed?"Версия "+Station.Version(installed):"Закрытое тестирование";
            if(NeedsUpdate&&Installed)versionText="Доступна версия "+Station.Version(s.Offer);
            else if(!Installed&&s.Offer!=null)versionText="Версия "+Station.Version(s.Offer);
            TextAt(versionText,48,396,490,30,17,true);
            string prompt=Installed&&s.Offer==null?"Автономный режим":s.Offer==null?(s.Name==null?"Передай свой ID администратору через профиль":"Ожидаем первую сборку"):
                (NeedsUpdate||!Installed)?("Размер сборки  ·  "+(((long?)s.Offer.Attribute("size")??0)/1073741824d).ToString("0.00")+" ГиБ"):
                (s.Linked?"Установлена последняя версия":"Автономный режим");
            if(s.Download){
                prompt=s.Linked?s.Hint:"Ожидаем подключения к администратору";
                using(var b=new SolidBrush(Art.Edge))g.FillRectangle(b,50,468,270,5);
                using(var b=new SolidBrush(Art.Amber))g.FillRectangle(b,50,468,(int)Math.Min(270,2.7*s.Progress),5);
            }
            Note(notice.Length>0?notice:prompt,48,432,545);
            return;
        }
        if(page==Page.Profile){
            Card(195,135,634,322);
            TextAt("Мой профиль",229,159,552,39,26,true);
            TextAt(!s.Host&&s.Name==null?"Отправь ID администратору, чтобы получить доступ":UserName+"    /    "+UserRole,229,206,545,29,16,true,Art.Amber);
            Note("ID устройства",229,254);
            TextAt(s.Id,229,278,563,36,13,true);
            Note(notice,229,400,385);return;
        }
        if(page==Page.News){
            Card(195,126,634,343);
            TextAt("Версия "+Station.Version(s.Offer),228,155,550,40,25,true);
            return;
        }
        if(page==Page.Team){
            Card(38,110,487,432);Card(542,110,445,432);
            TextAt("Команда",62,133,224,43,26,true);
            TextAt("Всего  "+s.Peers.Count,387,140,110,32,15,true,Art.Amber);
            int i=0;
            foreach(var p in rows){
                int y=201+54*i++;
                using(var b=new SolidBrush(Art.Edge))g.FillEllipse(b,68,y+6,37,37);
                Art.Person(g,69,y+7,35,Art.Amber);
                TextAt(p.Value,114,y,260,25,16,true);
                string status=s.Presence.TryGetValue(p.Key,out var value)?value:"Не в сети";
                Note(Station.Role(rowRoles.Contains(p.Key))+"   ·   "+status+"   ·   "+p.Key.Substring(0,7),114,y+22,271);
            }
            if(i==0){Note("Здесь появятся тестеры и паблишеры.",64,207);Note("Добавь первого игрока по ID справа.",64,233);}
            else Note("Страница "+(offset/5+1)+" из "+((s.Peers.Count+4)/5),63,495);
            TextAt(editing?"Редактирование":"Новый участник",565,133,287,42,24,true);
            Note("ID устройства",566,178);Note("Имя",566,255);Note("Роль",566,332);
            Note(editor?"Может выпускать обновления для всех":"Получает обновления и запускает игру",566,408);
        }else if(page==Page.Build){
            Card(38,110,949,432);
            TextAt("Публикация",66,133,383,43,26,true);
            TextAt(s.Offer==null?"Нет опубликованных сборок":"В раздаче   ·   "+Station.Version(s.Offer),547,141,400,29,16,true,Art.Amber);
            Note("Папка с BigDig.exe",66,197);
            Note("Версия",66,292);Note("Что изменилось",315,292);
            Note(s.Host?"Подписывает и раздаёт этот ПК":!string.IsNullOrEmpty(pending)?"Ожидаем подтверждения администратора":"Публикация через ПК администратора",540,472,407);
        }
        TextAt(notice,48,548,918,34,14,false,Art.Amber);
    }
    static bool Confirm(string message,string title,string action=null){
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
    void Snapshot(string file){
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
        bool host=Path.GetFileNameWithoutExtension(Application.ExecutablePath).EndsWith("Publisher",StringComparison.OrdinalIgnoreCase);
        bool test=args.Contains("--ui-test");
        using(var mutex=new System.Threading.Mutex(true,"Local\\BigDigDesktop"+(host?"Publisher":"Launcher")+(test?"UITest":""),out bool first)){
            if(!first){Confirm("BigDig уже открыт","BigDig");return;}
            try{
                string root=Path.Combine(dir,test?"Preview":"Storage");
                using(var station=new Station(root,host,Path.Combine(dir,@"Engine\syncthing.exe"))){
                    if(host&&!test&&args.Contains("--client-archive")){
                        station.PackClient(Path.Combine(dir,"Client.zip"),Path.Combine(dir,"BigDigTester.zip"));
                        return;
                    }
                    if(!test&&!host){
                        string team=Path.Combine(dir,"team.txt");
                        if(File.Exists(team))station.Connect(File.ReadAllText(team));
                        else if(string.IsNullOrEmpty(station.Publisher))throw new IOException("Попроси администратора прислать архив игрока с файлом team.txt.");
                    }
                    using(var window=new Window(station,test)){
                        if(test){
                            window.StartPosition=FormStartPosition.Manual;window.Location=new Point(-16000,-16000);window.ShowInTaskbar=false;window.Show();
                            if(!host){
                                station.PreviewOffer();
                                window.Go(Page.Home);
                                if(window.MainTitle!="Установить")throw new Exception("Install action");
                                window.installed=new XElement("release",new XAttribute("revision",1),new XAttribute("version","2026.12.22"));
                                window.Go(Page.Home);
                                if(window.MainTitle!="Обновить")throw new Exception("Update action");
                                window.Snapshot(Path.Combine(dir,"update.png"));
                                window.installed=new XElement("release",new XAttribute("revision",2),new XAttribute("version","2026.12.24"));
                                window.Go(Page.Home);
                            }
                            window.Snapshot(Path.Combine(dir,"preview.png"));
                            window.profile.PerformClick();
                            if(window.page!=Page.Profile)throw new Exception("Profile menu");
                            window.Snapshot(Path.Combine(dir,"profile.png"));
                            if(host){window.Controls.OfType<ActionKey>().Single(b=>b.Text=="Публикация").PerformClick();((Field)window.notes.Parent).TestScroll();window.Snapshot(Path.Combine(dir,"build.png"));}
                        }else Application.Run(window);
                    }
                }
            }catch(Exception ex){if(test||args.Contains("--client-archive")){Environment.ExitCode=1;File.WriteAllText(Path.Combine(dir,"error.txt"),ex.ToString());}else Confirm(ex.Message,"BigDig");}
        }
    }
}
}