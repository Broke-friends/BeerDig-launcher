using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace BigDig {
static class Art {
    internal static readonly Color Bg=C(0x12161a),Well=C(0x151a1f),Card=C(0x20262c),Edge=C(0x363e45),Light=C(0xf4f3ed),Dim=C(0xabb5bd),Amber=C(0xffbb46),Green=C(0x86cf86);
    public static Color C(int rgb)=>Color.FromArgb(255,Color.FromArgb(rgb));
    public static GraphicsPath Round(Rectangle r,int n){
        var p=new GraphicsPath();int d=n*2;
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    public static void Tile(Graphics g,Rectangle bounds,Color fill,Color line,int radius=9){
        using(var path=Round(bounds,radius))using(var b=new SolidBrush(fill))using(var pen=new Pen(line)){
            g.FillPath(b,path);g.DrawPath(pen,path);
        }
    }
    public static Bitmap Resource(string name){
        using(var stream=typeof(Art).Assembly.GetManifestResourceStream(name))
        using(var img=Image.FromStream(stream))return new Bitmap(img);
    }
    // The buttons share the window's bitmaps. Repaint in place and decode only the active scene.
    public static void Landscape(string name,Bitmap cover,Bitmap shade){
        int width=cover.Width,height=cover.Height;
        using(var g=Graphics.FromImage(cover))
        using(var stream=typeof(Art).Assembly.GetManifestResourceStream(name))
        using(var photo=Image.FromStream(stream)){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            float scale=Math.Max((float)width/photo.Width,(float)height/photo.Height);
            int w=(int)Math.Ceiling(photo.Width*scale),h=(int)Math.Ceiling(photo.Height*scale);
            g.DrawImage(photo,(width-w)/2,(height-h)/2,w,h);
            var area=new Rectangle(0,0,width,height);
            using(var fade=new LinearGradientBrush(area,Color.FromArgb(156,9,15,16),Color.FromArgb(0,9,15,16),0f))g.FillRectangle(fade,area);
            using(var fade=new LinearGradientBrush(area,Bg,Bg,90f)){
                var dark=Color.FromArgb(11,17,18);
                fade.InterpolationColors=new ColorBlend{Positions=new[]{0f,.19f,.56f,1f},
                    Colors=new[]{Color.FromArgb(183,dark),Color.FromArgb(0,dark),Color.FromArgb(0,dark),Color.FromArgb(230,dark)}};
                g.FillRectangle(fade,area);
            }
        }
        using(var g=Graphics.FromImage(shade))
        using(var bg=new SolidBrush(Color.FromArgb(215,12,17,20))){
            g.DrawImageUnscaled(cover,0,0);
            g.FillRectangle(bg,0,0,width,height);
        }
    }
    // Windows 11 rounds a window smoothly. Older versions can only cut the corners off along the pixels.
    public static void Corners(Form window,int radius){
        int round=2,edge=Edge.R|Edge.G<<8|Edge.B<<16;
        try{if(DwmSetWindowAttribute(window.Handle,33,ref round,4)==0){DwmSetWindowAttribute(window.Handle,34,ref edge,4);return;}}
        catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        using(var path=Round(window.ClientRectangle,radius))window.Region=new Region(path);
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    public static HashSet<string> Drawn; // only in the page test
    public static void Type(Graphics g,string text,int x,int y,int w,int h,int size,Color c,bool bold=false,bool center=false){
        Drawn?.Add(text);
        using(var font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            TextRenderer.DrawText(g,text,font,new Rectangle(x,y,w,h),c,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|(center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
    }
    public static void Person(Graphics g,int x,int y,int size,Color fg){
        using(var line=new Pen(fg,2f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
            g.DrawEllipse(line,x+size*.33f,y+size*.21f,size*.34f,size*.34f);
            g.DrawArc(line,x+size*.19f,y+size*.61f,size*.62f,size*.52f,195,150);
        }
    }
}
sealed class ActionKey:Control,IButtonControl {
    bool primary,hover,held,space;
    public bool Chrome,Profile,Hero,Plain,Scene;
    public string Subtitle="";
    public Bitmap Header;
    public bool Primary {
        get=>primary;
        set{if(primary!=value){primary=value;Invalidate();}}
    }
    public DialogResult DialogResult {get;set;}
    public void NotifyDefault(bool value){}
    public void PerformClick(){if(CanSelect)OnClick(EventArgs.Empty);}
    public ActionKey(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|
            ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
        SetStyle(ControlStyles.StandardDoubleClick,false);
        BackColor=Art.Card;Cursor=Cursors.Hand;TabStop=true;AccessibleRole=AccessibleRole.PushButton;
    }
    protected override void OnSizeChanged(EventArgs e){
        base.OnSizeChanged(e);
        // Keep the native control's rectangular corners out of the parent surface.
        if(Width>18&&Height>18)using(var clip=Art.Round(ClientRectangle,8))Region=new Region(clip);
    }
    protected override void OnClick(EventArgs e){
        if(!Enabled)return;
        if(DialogResult!=DialogResult.None&&FindForm() is Form form)form.DialogResult=DialogResult;
        base.OnClick(e);
    }
    protected override bool ProcessDialogKey(Keys key){
        if(key==Keys.Enter){PerformClick();return true;}
        return base.ProcessDialogKey(key);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        if(e.KeyCode==Keys.Space){space=true;e.Handled=true;Invalidate();}
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e){
        if(e.KeyCode==Keys.Space&&space){space=false;e.Handled=true;Invalidate();PerformClick();}
        base.OnKeyUp(e);
    }
    protected override void OnLostFocus(EventArgs e){space=held=false;base.OnLostFocus(e);Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){held=hover=space=false;base.OnEnabledChanged(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)held=false;base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnMouseEnter(EventArgs e){hover=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hover=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){held=e.Button==MouseButtons.Left;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){held=false;base.OnMouseUp(e);Invalidate();}
    Color Fill(bool enabled,bool hot,bool down){
        if(!enabled)return Primary?Art.C(0xbf893d):Art.C(0x293139);
        if(Primary)return down?Art.C(0xe99d30):hot?Art.C(0xffcd6b):Art.Amber;
        if(Chrome)return hot&&Text=="×"?Art.C(0xc55146):hot?Art.C(0x48525b):Art.C(0x222930);
        return down?Art.C(0x303944):hot?Art.C(0x455462):Art.C(0x35404b);
    }
    protected override void OnPaint(PaintEventArgs e){
        PaintFace(e.Graphics,Enabled,hover||(Focused&&ShowFocusCues),space||(held&&hover));
    }
    void PaintFace(Graphics g,bool enabled,bool hot,bool down){
        if(Header!=null)g.DrawImage(Header,ClientRectangle,Bounds,GraphicsUnit.Pixel);
        else g.Clear(Art.Card);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(Profile){
            using(var fill=new SolidBrush(Color.FromArgb(190,22,26,26)))g.FillEllipse(fill,2,4,43,43);
            using(var ring=new Pen(hot?Color.White:Art.Amber,2))g.DrawEllipse(ring,2,4,43,43);
            Art.Person(g,4,5,39,Art.Light);
            Art.Type(g,Text,55,3,Width-79,25,15,Art.Light,true);
            Art.Type(g,Subtitle,55,25,Width-79,20,12,Art.Amber);
            using(var pen=new Pen(Art.Light,1.6f))g.DrawLines(pen,new[]{new Point(Width-20,21),new Point(Width-15,26),new Point(Width-10,21)});
            return;
        }
        if(!Plain||hot||down||Primary)
            using(var path=Art.Round(new Rectangle(1,1,Width-2,Height-2),Hero?13:9))
            using(var brush=new SolidBrush(Fill(enabled,hot,down)))g.FillPath(brush,path);
        if(Hero){
            using(var fgBrush=new SolidBrush(Art.Bg))
            using(var pen=new Pen(Art.Bg,2.4f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                int y=Height/2,x=34;
                if(Text==L("Играть","Play"))g.FillPolygon(fgBrush,new[]{new Point(x-6,y-9),new Point(x+9,y),new Point(x-6,y+9)});
                else if(Text==L("Обновить","Update")){g.DrawArc(pen,x-8,y-8,16,16,32,280);g.DrawLines(pen,new[]{new Point(x+1,y-4),new Point(x+8,y-4),new Point(x+8,y-11)});}
                else{g.DrawLine(pen,x,y-10,x,y+4);g.DrawLines(pen,new[]{new Point(x-6,y-1),new Point(x,y+5),new Point(x+6,y-1)});g.DrawLine(pen,x-9,y+10,x+9,y+10);}
            }
            Art.Type(g,Text,43,down?1:0,Width-63,Height,20,Art.Bg,true,true);
            return;
        }
        Color fg=Primary?Art.Bg:!enabled?Art.Dim:Text==L("Удалить","Remove")?Art.C(0xffb49e):Art.Light;
        if(Scene){
            int y=Height/2+(down?1:0);
            using(var pen=new Pen(Art.Amber,1.6f){LineJoin=LineJoin.Round})
            using(var frame=Art.Round(new Rectangle(13,y-7,18,14),3)){
                g.DrawPath(pen,frame);
                g.DrawEllipse(pen,17,y-4,2,2);
                g.DrawLines(pen,new[]{new Point(14,y+5),new Point(20,y),new Point(23,y+3),new Point(27,y-1),new Point(31,y+3)});
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle(36,down?1:0,Width-43,Height),fg,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            return;
        }
        if(Sign(g,(Width-1)/2f,(Height-1)/2f+(down?1:0),fg))return;
        var r=ClientRectangle;if(down)r.Offset(0,1);
        TextRenderer.DrawText(g,Text,Font,r,fg,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
    }
    // Letters stand on the line of the text, not in the middle of a button. These signs are drawn around its centre.
    bool Sign(Graphics g,float x,float y,Color color){
        using(var pen=new Pen(color,2f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
        using(var fill=new SolidBrush(color))
            switch(Text){
                case "×":g.DrawLine(pen,x-5,y-5,x+5,y+5);g.DrawLine(pen,x-5,y+5,x+5,y-5);return true;
                case "–":g.DrawLine(pen,x-5,y,x+5,y);return true;
                case "‹":g.DrawLines(pen,new[]{new PointF(x+2.5f,y-5),new PointF(x-2.5f,y),new PointF(x+2.5f,y+5)});return true;
                case "›":g.DrawLines(pen,new[]{new PointF(x-2.5f,y-5),new PointF(x+2.5f,y),new PointF(x-2.5f,y+5)});return true;
                case "▾":g.FillPolygon(fill,new[]{new PointF(x-5,y-2),new PointF(x+5,y-2),new PointF(x,y+4)});return true;
            }
        return false;
    }
    // A flat face must blend directly into its background, without a dark intermediate line.
    internal void CheckEdges(){
        using(var bmp=new Bitmap(Width,Height))
        using(var g=Graphics.FromImage(bmp)){
            for(int state=0;state<4;state++){
                bool enabled=state!=3,hot=state==1,down=state==2;
                PaintFace(g,enabled,hot,down);
                var fill=Fill(enabled,hot,down);
                for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){
                    if(Math.Min(Math.Min(x,Width-1-x),Math.Min(y,Height-1-y))>=5)continue;
                    var bg=Header==null?Art.Card:Header.GetPixel(Left+x,Top+y);
                    var p=bmp.GetPixel(x,y);
                    if(!Profile&&!Plain&&(p.R+2<Math.Min(bg.R,fill.R)||p.G+2<Math.Min(bg.G,fill.G)||p.B+2<Math.Min(bg.B,fill.B)))
                        throw new Exception($"Dark edge {Text} at {x},{y}, state {state}");
                }
            }
        }
    }
}
sealed class Field:Control {
    internal readonly TextBox Edit;
    readonly string hint;
    internal string Hinted=>hint;
    int grab=-1;
    [DllImport("user32.dll")]static extern int SendMessage(IntPtr h,int m,int a,int b);
    int First=>SendMessage(Edit.Handle,206,0,0);
    int Lines=>SendMessage(Edit.Handle,186,0,0);
    int VisibleLines=>Math.Max(1,Edit.ClientSize.Height/Edit.Font.Height);
    int Range=>Math.Max(0,Lines-VisibleLines);
    int Track=>Height-18;
    int SizeY=>Math.Max(16,Track*VisibleLines/Math.Max(1,Lines));
    int Thumb=>9+(Track-SizeY)*First/Math.Max(1,Range);
    public Field(int w,int h,string text,bool multi,string placeholder){
        DoubleBuffered=true;Size=new Size(w,h);BackColor=Art.Card;hint=placeholder;
        Edit=new TextBox{Font=new Font("Segoe UI",14,GraphicsUnit.Pixel),BackColor=Art.Well,ForeColor=Art.Light,BorderStyle=BorderStyle.None,Multiline=multi,ScrollBars=ScrollBars.None,Text=text,Width=w-(multi?33:24),Left=12};
        if(multi)Edit.Height=h-18;
        Edit.Top=(h-Edit.Height)/2;Controls.Add(Edit);
        Edit.GotFocus+=(o,e)=>Invalidate();Edit.LostFocus+=(o,e)=>Invalidate();Edit.TextChanged+=(o,e)=>Invalidate();
        Edit.KeyUp+=(o,e)=>Invalidate();Edit.MouseMove+=(o,e)=>{if(e.Button!=MouseButtons.None)Invalidate();};
        if(multi){
            Edit.MouseWheel+=(o,e)=>{if(e is HandledMouseEventArgs hme)hme.Handled=true;ScrollBy(-Math.Sign(e.Delta)*3);};
            MouseWheel+=(o,e)=>ScrollBy(-Math.Sign(e.Delta)*3);
        }else if(hint.Length>0)Hint(Edit.Handle,0x1501,1,hint);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageW")]static extern IntPtr Hint(IntPtr h,int m,int flag,string text);
    internal void TestScroll(){
        var text=Edit.Text;
        Edit.Text=string.Join(Environment.NewLine,System.Linq.Enumerable.Range(1,55));
        ScrollBy(100);
        if(First!=Range||Range==0)throw new Exception("Scroll end: "+First+"/"+Range);
        ScrollBy(-100);
        if(First!=0)throw new Exception("Scroll start");
        Edit.Text=text;Edit.Select(0,0);
    }
    void ScrollBy(int lines){SendMessage(Edit.Handle,182,0,Math.Max(-First,Math.Min(Range-First,lines)));Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){
        Edit.Focus();if(!Edit.Multiline||e.X<Width-21||Range==0)return;
        grab=e.Y>=Thumb&&e.Y<Thumb+SizeY?e.Y-Thumb:SizeY/2;Capture=true;OnMouseMove(e);
    }
    protected override void OnMouseMove(MouseEventArgs e){
        if(grab>=0&&Capture)ScrollBy((e.Y-9-grab)*Range/Math.Max(1,Track-SizeY)-First);
    }
    protected override void OnMouseUp(MouseEventArgs e){Capture=false;grab=-1;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        Art.Tile(g,new Rectangle(1,1,Width-3,Height-3),Art.Well,Edit.Focused?Art.Amber:Art.Edge,8);
        if(Edit.Multiline&&Range>0){
            using(var t=new Pen(Art.Edge,4){StartCap=LineCap.Round,EndCap=LineCap.Round}){g.DrawLine(t,Width-10,9,Width-10,Height-9);t.Color=Art.Amber;g.DrawLine(t,Width-10,Thumb,Width-10,Thumb+SizeY);}
        }
    }
}
}
