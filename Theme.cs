using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace BigDig {
static class Art {
    internal static readonly Color Bg=C(0x12161a),Well=C(0x151a1f),Card=C(0x20262c),Edge=C(0x363e45),Light=C(0xf4f3ed),Dim=C(0xabb5bd),Amber=C(0xffbb46);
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
    public static Bitmap Banner(bool publisher){
        Bitmap img=new Bitmap(960,158);
        using(var g=Graphics.FromImage(img)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var sky=new LinearGradientBrush(new Rectangle(0,0,960,158),C(0x663f45),C(0xffb851),90f))g.FillRectangle(sky,0,0,960,158);
            using(var sun=new SolidBrush(C(0xffdf8b)))g.FillEllipse(sun,550,33,99,99);
            var rng=new Random(14);
            for(int i=0;i<36;i++){
                using(var cloud=new SolidBrush(Color.FromArgb(23,255,213,154)))g.FillEllipse(cloud,rng.Next(930),rng.Next(82),rng.Next(32,179),rng.Next(1,5));
            }
            for(int j=0;j<3;j++){
                using(var b=new SolidBrush(new[]{C(0xb46746),C(0x71423a),C(0x402e30)}[j])){
                    for(int i=0;i<960;i+=3){
                        int y=93+j*22+(int)(15*Math.Sin(i*.021+3*j)+8*Math.Cos(i*.042+j)+4*Math.Sin(i*.09));
                        g.FillRectangle(b,i,y,4,162-y);
                        if(j>0&&rng.Next(3)==0){
                            int h=rng.Next(6,23);
                            g.FillPolygon(b,new[]{new Point(i-4,y+3),new Point(i,y-h),new Point(i+4,y+3)});
                        }
                    }
                }
            }
            using(var dark=new SolidBrush(Bg)){
                Action<int[]> poly=xy=>{Point[] pts=new Point[xy.Length/2];for(int i=0;i<pts.Length;i++)pts[i]=new Point(xy[2*i],xy[2*i+1]);g.FillPolygon(dark,pts);};
                // Excavator on the ridge, articulated boom and bucket.
                poly(new[]{0,148,460,150,515,138,566,147,626,134,666,117,702,118,755,116,801,122,869,141,960,133,960,158,0,158});
                poly(new[]{680,97,690,66,699,63,728,63,734,80,765,83,771,91,769,102,685,102});
                using(var glass=new SolidBrush(C(0xe49555)))g.FillPolygon(glass,new[]{new Point(699,68),new Point(718,68),new Point(718,84),new Point(692,84)});
                g.FillRectangle(dark,707,67,2,18);g.FillRectangle(dark,750,72,3,14);
                Tile(g,new Rectangle(681,106,82,16),Bg,Bg,8);
                g.FillRectangle(dark,704,100,34,10);
                using(var p=new Pen(C(0x54352e),2))for(int i=691;i<760;i+=12)g.DrawEllipse(p,i-3,111,6,6);
                poly(new[]{689,87,650,39,598,61,594,56,646,27,654,28,698,83});
                poly(new[]{603,56,570,109,565,109,591,52,598,49});
                poly(new[]{568,103,578,106,582,115,600,120,594,125,568,123,562,115});
                using(var p=new Pen(Bg,2)){
                    g.DrawLine(p,686,88,657,53);g.DrawLine(p,654,30,681,53);g.DrawLine(p,681,53,694,78);
                    g.DrawLine(p,593,52,567,88);g.DrawLine(p,567,88,565,113);g.DrawLine(p,596,49,641,31);
                }
                g.FillEllipse(dark,588,47,10,10);
                for(int i=0;i<33;i++){
                    int x=rng.Next(832,965),h=rng.Next(30,85);
                    for(int k=0;k<4;k++){
                        int y=149-h+k*h/6,d=4+k*3;
                        poly(new[]{x-d,y+h/2,x,y,x+d,y+h/2});
                    }
                }
            }
            using(var shade=new LinearGradientBrush(new Rectangle(0,0,960,158),Bg,Bg,0f)){
                shade.InterpolationColors=new ColorBlend{Positions=new[]{0f,.26f,.58f,.79f,1f},Colors=new[]{Bg,Color.FromArgb(240,Bg),Color.Transparent,Color.Transparent,Color.FromArgb(150,Bg)}};
                g.FillRectangle(shade,0,0,960,158);
            }
            using(var f=new Font("Arial Black",42,FontStyle.Bold,GraphicsUnit.Pixel))using(var gold=new SolidBrush(Amber)){
                g.DrawString("BIG",f,Brushes.WhiteSmoke,24,30);g.DrawString("DIG",f,gold,119,30);
                using(var sub=new Font("Segoe UI",13,FontStyle.Bold,GraphicsUnit.Pixel))g.DrawString(publisher?"ПУБЛИКАЦИЯ СБОРОК":"ЗАКРЫТЫЙ ТЕСТ",sub,gold,33,91);
            }
        }
        return img;
    }
}
sealed class ActionKey:Button {
    public bool Primary,Chrome;
    public Bitmap Header;
    bool hover,held;
    public ActionKey(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);BackColor=Art.Card;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;UseMnemonic=false;}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=held=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);held=true;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);held=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        // Paint the actual surface before blending the rounded perimeter, even on partial repaints.
        if(Header!=null)g.DrawImageUnscaled(Header,-Left,-Top);
        else using(var surface=new SolidBrush(Art.Card))g.FillRectangle(surface,ClientRectangle);
        Color bg=Primary?Art.Amber:Chrome?Art.Well:Art.C(0x303942);
        if(Enabled&&hover)bg=Text=="×"?Art.C(0xc55146):ControlPaint.Light(bg,.18f);
        if(held||!Enabled)bg=ControlPaint.Dark(bg,.12f);
        Color fg=Primary?Art.Bg:!Enabled?Art.Dim:Text=="Удалить"?Art.C(0xffab97):Art.Light;
        Art.Tile(g,new Rectangle(1,1,Width-3,Height-3),bg,Focused&&ShowFocusCues?Art.Amber:Primary?bg:ControlPaint.Light(bg,.08f),8);
        var r=ClientRectangle;if(held)r.Offset(0,1);
        TextRenderer.DrawText(g,Text,Font,r,fg,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
    }
}
sealed class Meter:Control {
    int val,offset;
    readonly Timer tick=new Timer{Interval=33};
    public Meter(){DoubleBuffered=true;tick.Tick+=(o,e)=>{offset=(offset+7)%(Width+120);Invalidate();};}
    public int Value{set{val=value;Invalidate();}}
    public ProgressBarStyle Style{set{tick.Enabled=value==ProgressBarStyle.Marquee;Invalidate();}}
    protected override void Dispose(bool disposing){if(disposing)tick.Dispose();base.Dispose(disposing);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Art.Card);
        using(var mask=Art.Round(new Rectangle(0,0,Width,Height),Height/2))using(var b=new SolidBrush(Art.Edge))using(var a=new SolidBrush(Art.Amber)){
            g.SetClip(mask);g.FillRectangle(b,ClientRectangle);g.FillRectangle(a,tick.Enabled?offset-120:0,0,tick.Enabled?120:Width*val/1000,Height);
        }
    }
}
sealed class Field:Control {
    internal readonly TextBox Edit;
    readonly string hint;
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
