using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
using System.Xml.Linq;
using System.Collections.Generic;

namespace BigDig {
class Window:Form {
    readonly Bitmap banner;
    Point dragOrigin;
    int selected=-1;
    readonly bool host;
    readonly Station s;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=2300};
    readonly List<Control> controls=new List<Control>();
    readonly Label state,versions;
    readonly TextBox peers;
    readonly TextBox entry,alias,notes,path,number;
    readonly ActionKey main,play;
    readonly Meter bar;
    readonly ActionKey devices;
    readonly TextBox speed;
    bool working,polling,closing,ready,current;
    string seen;
    public Window(Station st){
        s=st;host=s.Host;
        AutoScaleMode=AutoScaleMode.None; Font=new Font("Segoe UI",14,GraphicsUnit.Pixel);
        ClientSize=new Size(960,692);BackColor=Art.Bg;ForeColor=Art.Light;
        FormBorderStyle=FormBorderStyle.None;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        Text=host?"BigDig Publisher":"BigDig Launcher";
        DoubleBuffered=true;banner=Art.Banner(host);
        using(var shape=Art.Round(ClientRectangle,17))Region=new Region(shape);
        MouseDown+=(o,e)=>{if(e.Button==MouseButtons.Left&&e.Y<150){dragOrigin=e.Location;Capture=true;}};
        MouseMove+=(o,e)=>{if(Capture&&e.Button==MouseButtons.Left)Location=new Point(Cursor.Position.X-dragOrigin.X,Cursor.Position.Y-dragOrigin.Y);};
        MouseUp+=(o,e)=>Capture=false;
        Btn("–",854,16,39,34,false,()=>WindowState=FormWindowState.Minimized,true).AccessibleName="Свернуть";
        Btn("×",899,16,39,34,false,Close,true).AccessibleName="Закрыть";
        LabelAt(host?"Новая сборка":"Что изменилось",44,161,330,32,20,Art.Light,true);
        versions=LabelAt("",404,163,509,26,14,Art.Amber,true);versions.TextAlign=ContentAlignment.MiddleRight;
        if(host){
            path=Box(@"C:\Program Files\KOD\BigDig\Builds\BigDig",44,202,512,38,false,"Папка с BigDig.exe");
            Btn("Выбрать",565,202,119,38,false,()=>{using(var dialog=new FolderBrowserDialog()){if(dialog.ShowDialog()==DialogResult.OK)path.Text=dialog.SelectedPath;}});
            number=Box(DateTime.Now.ToString("yyyy.MM.dd-HHmm"),694,202,222,38,false,"Версия");
            LabelAt("Описание",44,250,104,30,14,Art.Dim);
        }
        notes=Box(host?"":"Описание появится после подключения к издателю.",host?148:44,host?247:200,host?768:872,host?54:101,true);
        notes.ReadOnly=!host;
        state=LabelAt("",44,305,870,24,13,Art.Dim);
        bar=new Meter{Left=45,Top=331,Width=869,Height=6};Controls.Add(bar);
        main=Btn(host?"Опубликовать":"Установить",44,349,222,43,true,()=>Install());
        play=Btn(host?"Начать раздачу":"Играть",274,349,199,43,false,()=>{if(host)Toggle();else Launch();});
        if(!host)Btn("Проверить",481,349,152,43,false,()=>Install(true));
        Btn(host?"Папка публикации":"Папка игры",698,349,218,43,false,()=>Process.Start("explorer.exe","\""+(host?s.Cache:Directory.Exists(s.Game)?s.Game:s.Root)+"\""));
        LabelAt("Устройства",44,431,256,32,20,Art.Light,true);
        Btn(host?"Копировать приглашение":"Копировать мой ID",649,429,267,38,false,()=>{Clipboard.SetText(host?s.Invite:s.Id);state.Text="Скопировано. Передай код лично.";});
        LabelAt(host?"Добавь ID тестировщика и передай ему приглашение.":"Вставь приглашение издателя. Для взаимной раздачи оба участника добавляют ID друг друга.",44,468,878,24,13,Art.Dim);
        entry=Box("",44,499,469,39,false,host?"ID тестировщика":"Код приглашения или ID участника");
        alias=Box("",521,499,200,39,false,"Имя устройства");
        Btn("Подключить",729,499,187,39,false,()=>{string text=entry.Text,name=alias.Text;bool other=!host&&!text.Contains(".");
            if(other&&!Confirm("Участник увидит твой IP и сможет получать игру с твоего ПК. Оба согласны на раздачу?","Взаимная раздача","Подключить"))return;
            Work(()=>{s.Stop();s.Pair(text,name);s.Start();},"Устройство добавлено");});
        devices=Btn("Нет устройств",44,546,285,38,false,()=>SelectDevice(selected+1));
        devices.MouseWheel+=(o,e)=>SelectDevice(selected-Math.Sign(e.Delta));
        Btn("Удалить",337,546,115,38,false,()=>{
            if(selected<0||selected>=s.Peers.Count)return;
            string id=s.Peers.Keys.ElementAt(selected);
            if(id==s.Publisher)throw new IOException("Издатель закреплён за этой установкой.");
            if(Confirm("Отключить устройство "+s.Peers[id]+" от этого ПК?","Удаление устройства","Отключить"))
                Work(()=>{s.Stop();s.Peers.Remove(id);s.Save();s.Start();},"Удалено");});
        LabelAt("Отдача, КиБ/с",518,551,154,26,14,Art.Dim);
        speed=Box(s.Limit.ToString(),679,546,103,38);speed.MaxLength=6;
        Btn("Задать",790,546,126,38,false,()=>{if(!int.TryParse(speed.Text,out int limit)||limit<0||limit>999999)throw new IOException("Введи лимит от 0 до 999999 КиБ/с");
            Work(()=>{s.Stop();s.Limit=limit;s.Save();s.Start();},"Лимит сохранён. 0 — без ограничения");});
        peers=Box("",44,594,872,62,true);peers.ReadOnly=true;peers.ForeColor=Art.Dim;controls.Remove(peers);
        s.Report=m=>BeginInvoke((Action)(()=>state.Text=m));
        if(host&&File.Exists(Path.Combine(s.Root,"source.txt")))path.Text=File.ReadAllText(Path.Combine(s.Root,"source.txt"));
        timer.Tick+=async(o,e)=>await Poll();
        Shown+=(o,e)=>{RefreshInfo();Work(()=>s.Start(),host?"Готово к публикации":"Ожидание сборки");timer.Start();};
        FormClosing+=(o,e)=>{
            if(closing)return;
            e.Cancel=true;
            if(working){state.Text="Дождись завершения текущей операции";return;}
            if(polling){timer.Stop();Task.Delay(300).ContinueWith(t=>BeginInvoke((Action)Close));return;}
            timer.Stop();working=true;Lock(true);state.Text="Завершаю передачу…";
            Task.Run(()=>s.Stop()).ContinueWith(t=>BeginInvoke((Action)(()=>{closing=true;Close();})));
        };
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
    void SelectDevice(int index){
        int count=s.Peers.Count;
        selected=count==0?-1:(index+count)%count;
        if(selected<0){devices.Text="Нет устройств";return;}
        var p=s.Peers.ElementAt(selected);
        devices.Text=(count>1?(selected+1)+" / "+count+"    ":"")+p.Value+"    "+p.Key.Substring(0,7)+(count>1?"    ›":"");
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();banner?.Dispose();}
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        g.DrawImageUnscaled(banner,0,0);
        Art.Tile(g,new Rectangle(24,147,911,259),Art.Card,Art.Edge,15);
        Art.Tile(g,new Rectangle(24,417,911,254),Art.Card,Art.Edge,15);
    }
    Label LabelAt(string text,int x,int y,int w,int h,float size,Color color,bool bold=false){
        var l=new Label{Text=text,Left=x,Top=y,Width=w,Height=h,ForeColor=color,BackColor=Art.Card,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        Controls.Add(l);return l;
    }
    TextBox Box(string text,int x,int y,int w,int h,bool multi=false,string placeholder=""){
        var field=new Field(w,h,text,multi,placeholder){Left=x,Top=y};
        Controls.Add(field);controls.Add(field.Edit);return field.Edit;
    }
    ActionKey Btn(string name,int x,int y,int w,int h,bool primary,Action act,bool chrome=false){
        var b=new ActionKey{Text=name,Left=x,Top=y,Width=w,Height=h,Primary=primary,Chrome=chrome,Header=chrome?banner:null,Font=new Font("Segoe UI",chrome?19:primary?16:14,FontStyle.Bold,GraphicsUnit.Pixel)};
        b.Click+=(o,e)=>{try{act();}catch(Exception ex){state.Text=ex.Message;}};
        Controls.Add(b);if(!chrome)controls.Add(b);return b;
    }
    void Lock(bool value){
        foreach(var c in controls)c.Enabled=!value;
        if(!value){
            play.Primary=!host&&current&&ready;
            main.Primary=!play.Primary;
            main.Enabled=host||ready;
            play.Enabled=host||File.Exists(Path.Combine(s.Game,"BigDig.exe"));
            play.Text=host?(s.Running?"Остановить":"Начать раздачу"):"Играть";
        }
    }
    void RefreshInfo(){
        SelectDevice(Math.Max(0,selected));
        var installed=s.Read(host?s.Cache:s.Game);
        versions.Text=installed==null?(host?"Нет публикаций":"Игра не установлена"):(host?"Опубликовано   ":"Установлено   ")+(string)installed.Attribute("version");
        if(!host)main.Text=installed==null?"Установить":"Обновить";
        peers.Text=s.Peers.Count==0?"Устройства пока не подключены":s.Running?"Соединение…":"Передача выключена";
        Lock(false);
    }
    async void Work(Action op,string ok){
        if(working)return;
        working=true;Lock(true);state.Text="Подготовка…";bar.Style=ProgressBarStyle.Marquee;
        try{
            while(polling)await Task.Delay(60);
            await Task.Run(op);state.Text=ok;entry.Clear();alias.Clear();
        }catch(Exception e){Confirm(e.Message,"BigDig");state.Text="Операция не завершена";}
        finally{
            working=false;bar.Style=ProgressBarStyle.Continuous;ready=false;seen=null;
            try{RefreshInfo();}catch(Exception e){state.Text=e.Message;Lock(false);}
        }
    }
    async Task Poll(){
        if(working||polling||!s.Running)return;
        polling=true;
        try{
            string msg="";double pct=0;
            bool synced=await Task.Run(()=>s.Status(out msg,out pct));
            if(working)return;
            if(peers.Text!=msg)peers.Text=msg;bar.Value=Math.Max(0,Math.Min(1000,(int)(pct*10)));
            if(!host){
                ready=false;
                if(synced){
                    var data=s.Read(s.Cache);
                    if(data!=null){
                        string revision=(string)data.Attribute("revision");
                        if(revision!=seen){
                            notes.Text=((string)data.Element("notes")??"").Replace("\r\n","\n").Replace("\n",Environment.NewLine);
                            current=revision==(string)s.Read(s.Game)?.Attribute("revision");
                            state.Text=(current?"Установлена последняя полученная версия   ":"Готова к установке   ")+(string)data.Attribute("version");
                            seen=revision;
                        }
                        ready=true;
                    }
                }else{seen=null;state.Text="Ожидание файлов от издателя или другого участника";}
                Lock(false);
            }
        }catch(Exception e){if(!working){state.Text=e.Message;ready=false;Lock(false);}}
        finally{polling=false;}
    }
    void Install(bool repair=false){
        string source=path?.Text,ver=number?.Text,text=notes.Text;
        if(host&&!Confirm("Подготовить версию "+ver+" и открыть её для подключённых устройств?","Публикация","Опубликовать"))return;
        Work(()=>{
            if(repair&&!ready){if(s.Peers.Count==0)throw new IOException("Сначала подключи издателя");s.Start();s.Repair();return;}
            s.Stop();
            try{if(host){s.Publish(source,ver,text);File.WriteAllText(Path.Combine(s.Root,"source.txt"),source);}else s.Apply();}
            finally{s.Start();}
        },host?"Сборка опубликована":repair&&!ready?"Запрошено восстановление":"Игра установлена");
    }
    void Toggle(){
        if(s.Peers.Count==0)throw new IOException("Сначала добавь ID тестировщика");
        bool running=s.Running;
        Work(()=>{if(running)s.Stop();else s.Start();},running?"Раздача остановлена":"Раздача началась");
    }
    void Launch(){
        if(s.Read(s.Game)==null)throw new IOException("Сначала установи игру");
        Process.Start(new ProcessStartInfo(Path.Combine(s.Game,"BigDig.exe")){WorkingDirectory=s.Game,UseShellExecute=false});
    }
    [STAThread] static void Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string dir=AppDomain.CurrentDomain.BaseDirectory;bool host=Path.GetFileNameWithoutExtension(Application.ExecutablePath).EndsWith("Publisher",StringComparison.OrdinalIgnoreCase);
        bool test=args.Contains("--ui-test");
        using(var mutex=new Mutex(true,"Local\\BigDigDesktop"+(host?"Publisher":"Launcher")+(test?"UITest":""),out bool first)){
            if(!first){Confirm("BigDig уже открыт","BigDig");return;}
            try{
                string root=Path.Combine(dir,test?"Preview":"Storage");
                using(var station=new Station(root,host,Path.Combine(dir,@"Engine\syncthing.exe")))
                using(var window=new Window(station)){
                    if(test){
                        window.StartPosition=FormStartPosition.Manual;window.Location=new Point(-16000,-16000);window.ShowInTaskbar=false;window.Show();Application.DoEvents();window.RefreshInfo();
                        ((Field)window.notes.Parent).TestScroll();
                        ((Field)window.peers.Parent).TestScroll();
                        using(var image=new Bitmap(window.Width,window.Height)){
                            window.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                            foreach(var button in window.Controls.OfType<ActionKey>()){
                                button.CheckEdges();
                                foreach(int x in new[]{button.Left,button.Right-1})
                                foreach(int y in new[]{button.Top,button.Bottom-1}){
                                    Color expected=button.Chrome?window.banner.GetPixel(x,y):Art.Card;
                                    if(image.GetPixel(x,y).ToArgb()!=expected.ToArgb())
                                        throw new Exception("Incorrect button background: "+button.Text);
                                }
                            }
                            image.Save(Path.Combine(dir,"preview.png"));
                        }
                    }else Application.Run(window);
                }
            }catch(Exception ex){if(test){Environment.ExitCode=1;File.WriteAllText(Path.Combine(dir,"error.txt"),ex.ToString());}else Confirm(ex.Message,"BigDig");}
        }
    }
}
}