using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexCapsule {
    internal sealed class Reading {
        internal Surface Host;
        internal string Id="",State="";
        internal Snapshot Data;
        internal Bill Charge;
        internal bool Ready {get{return Data!=null && Data.Ready && Desktop.Matches(Data.Model,Host.Model);}}
        internal string Status {get {
            if(State!="")return Ui.T(State);
            if(Data!=null && Data.WaitingAfterCompact)return Ui.T("压缩后待更新");
            if(Data!=null && Data.Ready && !Desktop.Matches(Data.Model,Host.Model))return Ui.T("切换模型后待更新");
            return Ui.T("等待用量");
        }}
    }
    internal static class Look {
        internal static bool Dark() {
            try {return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;}catch{return false;}
        }
        internal static Color C(string hex){return ColorTranslator.FromHtml(hex);}
        internal static readonly Color[] Colors={C("#408797"),C("#7964C2"),C("#397BC2"),C("#C08842"),C("#42957C"),C("#92979F")};
        internal static GraphicsPath Round(RectangleF r,float radius) {
            var path=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
        internal static string K(double n){return n>=1000?(n/1000).ToString("0.#",Ui.Culture)+"k":Math.Round(n).ToString("0");}
        internal static string P(double n){return n.ToString("0")+"%";}
    }
    internal abstract class FloatForm:Form {
        protected bool dark; internal float ScaleBy=1;
        protected Color Ink {get{return Look.C(dark?"#F2F3F4":"#242A30");}}
        protected Color Muted {get{return Look.C(dark?"#B4B9C1":"#56626B");}}
        protected Color Paper {get{return Look.C(dark?"#27292D":"#FCFCFD");}}
        protected Color Edge {get{return Look.C(dark?"#474A50":"#CDD2D8");}}
        protected FloatForm(){
            dark=Look.Dark();ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;TopMost=true;
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw,true);
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}}
        protected override void WndProc(ref Message m){if(m.Msg==0x0021){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
        protected void Shape(RectangleF[] logical,float rad) {
            using(var path=new GraphicsPath()) {
                foreach(var r in logical) using(var sub=Look.Round(r,rad)) path.AddPath(sub,false);
                using(var m=new Matrix()){m.Scale(ScaleBy,ScaleBy);path.Transform(m);}
                var old=Region;Region=new Region(path);if(old!=null)old.Dispose();
            }
        }
        protected void PaintBox(Graphics g,RectangleF r,float rad,Color bg,Color border){
            using(var path=Look.Round(r,rad))using(var brush=new SolidBrush(bg))using(var pen=new Pen(border,1)){g.FillPath(brush,path);g.DrawPath(pen,path);}
        }
        protected static readonly StringFormat TextFormat=MakeFormat();
        static StringFormat MakeFormat(){var f=new StringFormat(StringFormat.GenericTypographic);f.LineAlignment=StringAlignment.Center;f.FormatFlags|=StringFormatFlags.NoWrap;f.Trimming=StringTrimming.EllipsisCharacter;return f;}
        protected void TextAt(Graphics g,string text,float x,float y,float w,float h,float size,Color c,bool bold=false) {
            if(w<=0 || h<=0)return;
            using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var b=new SolidBrush(c))g.DrawString(text,f,b,new RectangleF(x,y,w,h),TextFormat);
        }
        protected void Fill(Graphics g,Color color,float x,float y,float w,float h){if(w<=0 || h<=0)return;using(var b=new SolidBrush(color))g.FillRectangle(b,x,y,w,h);}
        protected void Canvas(Graphics g){g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;g.ScaleTransform(ScaleBy,ScaleBy);}
    }

    internal sealed class Bar:FloatForm {
        internal Reading Current;
        internal int Threshold=10;
        internal event Action<int,bool> OpenPanel;
        readonly Bitmap measurePixel=new Bitmap(1,1);
        readonly Graphics measureGraphics;
        Font labelFont;
        Rectangle contextBox,quotaBox;
        int padding,gap,hover=-1,pinned=-1;
        internal UsageStrip Strip;
        string context="",composition="",quota="",quotaDetail="";
        Color foreground,secondary,highlight;
        bool quotaLow;
        static readonly string[] ShortNames={"用户","回复","工具","指令","摘要","未归类"};

        internal Bar(){
            Text="Codex Capsule";AccessibleName=Ui.T("Codex 胶囊 · 上下文与额度");Cursor=Cursors.Hand;
            measureGraphics=Graphics.FromImage(measurePixel);
            measureGraphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        }
        static Color Mix(Color a,Color b,double amount){
            return Color.FromArgb((int)Math.Round(a.R+(b.R-a.R)*amount),(int)Math.Round(a.G+(b.G-a.G)*amount),(int)Math.Round(a.B+(b.B-a.B)*amount));
        }
        int Measure(string s){return string.IsNullOrEmpty(s)?0:(int)Math.Ceiling(measureGraphics.MeasureString(s,labelFont,PointF.Empty,TextFormat).Width);}
        int WidthFor(string a,string b){return 2*padding+Measure(a)+(b==""?0:gap+Measure(b));}

        internal bool Place(Reading r) {
            ScaleBy=r.Host.Scale;var anchor=r.Host.ModelBox;
            if(r.Host.Space<150 || anchor.Height<16*ScaleBy)return false;
            Current=r;
            if(r.Charge!=null){
                var next=new UsageStrip(r);
                bool reshape=Strip==null || Strip.PixelWidth!=next.PixelWidth ||
                    Strip.PixelHeight!=next.PixelHeight || Strip.Radius!=next.Radius;
                Strip=next;
                BackColor=UsageStrip.Paper;
                Bounds=new Rectangle(anchor.Left-Math.Max(3,(int)Math.Round(4*ScaleBy))-Strip.PixelWidth,
                    anchor.Top+(anchor.Height-Strip.PixelHeight)/2,Strip.PixelWidth,Strip.PixelHeight);
                if(reshape)using(var path=Strip.Outline()){
                    var old=Region;Region=new Region(path);if(old!=null)old.Dispose();
                }
                Invalidate();return true;
            }
            if(Strip!=null)contextBox=quotaBox=Rectangle.Empty;
            Strip=null;
            var bg=r.Host.ComposerColor;
            if(bg.IsEmpty)bg=dark?Color.FromArgb(33,33,33):Color.White;
            BackColor=bg;
            bool onDark=bg.GetBrightness()<.5f;
            foreground=onDark?Color.FromArgb(240,240,240):Color.FromArgb(26,28,31);
            secondary=Mix(bg,foreground,onDark?.57:.47);
            highlight=Mix(bg,foreground,onDark?.10:.055);

            // The composer's text, horizontal padding and line height scale together with its model button.
            float em=anchor.Height*12f/28;
            if(labelFont==null || Math.Abs(labelFont.Size-em)>.01f){
                if(labelFont!=null)labelFont.Dispose();
                labelFont=new Font("Microsoft YaHei UI",em,FontStyle.Regular,GraphicsUnit.Pixel);
            }
            padding=Math.Max(3,(int)Math.Round(anchor.Height*8.0/28));
            gap=Math.Max(2,(int)Math.Round(anchor.Height*4.0/28));
            int available=(int)Math.Floor(r.Host.Space*ScaleBy);
            bool spacious=available>=anchor.Height*10.8;
            var d=r.Data;var now=DateTime.UtcNow;
            context=r.Ready?Ui.T(spacious?"上下文已用 {0}":"已用 {0}",Look.P(d.Pct)):r.Status;
            string biggest="",first="",second="";
            if(r.Ready && d.Used>0){
                var top=Enumerable.Range(0,6).Where(i=>d.Parts[i]>0).OrderByDescending(i=>d.Parts[i]).Take(2).ToArray();
                if(top.Length>0){
                    biggest=Ui.T(ShortNames[top[0]]);
                    first=biggest+"≈"+Look.P(100*d.Parts[top[0]]/d.Used);
                }
                if(top.Length>1)second=Ui.T(ShortNames[top[1]])+"≈"+Look.P(100*d.Parts[top[1]]/d.Used);
                var seconds=(now-d.Measured).TotalSeconds;
                if(!double.IsNaN(d.Delta) && Math.Abs(d.Delta)>=.5 && seconds>=0 && seconds<6)
                    second=(d.Delta>0?"↑":"↓")+Ui.T("{0}点",Math.Abs(d.Delta).ToString("0.#",Ui.Culture));
                if(r.Host.Draft>=200 || r.Host.Draft<0){
                    first=r.Host.Draft<0?Ui.T("长草稿待估"):Ui.T("发出后约 {0}",Look.P(100*(d.Used+r.Host.Draft)/d.Limit));
                    second="";
                }
            }

            var windows=d==null?new List<Quota>():d.Quotas.Where(q=>!q.Expired(now)).OrderBy(q=>q.Left).ToList();
            if(windows.Any(q=>q.Pool=="codex"))windows=windows.Where(q=>q.Pool=="codex").ToList();
            var low=windows.FirstOrDefault();
            quotaLow=Threshold>0 && low!=null && low.Left<=Threshold;
            quota=Ui.T("额度待更新");quotaDetail="";
            if(low!=null){
                quota=Ui.T("{0}剩 {1}",low.Window,Look.P(low.Left));
                if((now-low.Seen).TotalMinutes>=15)quota=Ui.T("上次 {0}",quota);
                else if(quotaLow && spacious)quotaDetail=low.Countdown(now);
                else if(spacious && windows.Count>1){
                    var pair=windows.OrderBy(q=>q.Minutes).Take(2).ToArray();
                    string primary=Ui.T("{0}剩 {1}",pair[0].Window,Look.P(pair[0].Left));
                    string other=Ui.T("{0}剩 {1}",pair[1].Window,Look.P(pair[1].Left));
                    if(WidthFor(context,biggest)+gap+WidthFor(primary,other)<=available){quota=primary;quotaDetail=other;}
                }
            }
            if(WidthFor(context,biggest)+gap+WidthFor(quota,quotaDetail)>available)quotaDetail="";
            if(WidthFor(context,biggest)+gap+WidthFor(quota,"")>available && r.Ready)context=Ui.T("已用 {0}",Look.P(d.Pct));

            int quotaWidth=Math.Min(WidthFor(quota,quotaDetail),Math.Max(available/2,available-gap-WidthFor(context,biggest)));
            int room=available-gap-quotaWidth;
            string both=second==""?first:first+"  "+second;
            composition=new[]{both,first,biggest,""}.FirstOrDefault(s=>WidthFor(context,s)<=room)??"";
            int contextWidth=Math.Min(room,WidthFor(context,composition));
            return PlaceBoxes(anchor,contextWidth,quotaWidth);
        }
        bool PlaceBoxes(Rectangle anchor,int contextWidth,int quotaWidth){
            if(contextWidth<=0 || quotaWidth<=0)return false;
            int width=contextWidth+gap+quotaWidth;
            var nextContext=new Rectangle(0,0,contextWidth,anchor.Height);
            var nextQuota=new Rectangle(contextWidth+gap,0,quotaWidth,anchor.Height);
            bool reshape=nextContext!=contextBox || nextQuota!=quotaBox;
            contextBox=nextContext;quotaBox=nextQuota;
            Bounds=new Rectangle(anchor.Left-Math.Max(3,(int)Math.Round(4*ScaleBy))-width,anchor.Top,width,anchor.Height);
            if(reshape){
                using(var region=new Region(contextBox)){region.Union(quotaBox);var old=Region;Region=region.Clone();if(old!=null)old.Dispose();}
            }
            Invalidate();return true;
        }
        // DrawToBitmap alone omits the native window's corner mask.
        internal Bitmap StripPreview(){
            var output=new Bitmap(Width,Height);
            using(var frame=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            using(var g=Graphics.FromImage(output)){
                DrawToBitmap(frame,ClientRectangle);
                if(Region!=null)g.SetClip(Region,CombineMode.Replace);
                g.DrawImageUnscaled(frame,0,0);
            }
            return output;
        }
        internal void SetPinned(int part){if(pinned!=part){pinned=part;Invalidate();}}
        int Part(Point p){return Strip!=null?Strip.Hit(p.X):contextBox.Contains(p)?0:quotaBox.Contains(p)?1:-1;}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);int part=Part(e.Location);
            if(hover!=part){hover=part;Invalidate();}
            if(part>=0 && OpenPanel!=null)OpenPanel(part,false);
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=-1;Invalidate();}
        protected override void OnMouseClick(MouseEventArgs e){base.OnMouseClick(e);int part=Part(e.Location);if(e.Button==MouseButtons.Left && part>=0 && OpenPanel!=null)OpenPanel(part,true);}
        void DrawButton(Graphics g,Rectangle box,string main,string extra,Color ink,int part){
            bool active=hover==part || pinned==part;
            if(active){
                using(var path=Look.Round(box,box.Height/2f))using(var fill=new SolidBrush(highlight))g.FillPath(fill,path);
            }
            var text=Rectangle.Inflate(box,-padding,0);
            using(var brush=new SolidBrush(ink))g.DrawString(main,labelFont,brush,text,TextFormat);
            if(extra.Length==0)return;
            int start=text.Left+Measure(main)+gap;
            if(start<text.Right)using(var brush=new SolidBrush(secondary))g.DrawString(extra,labelFont,brush,Rectangle.FromLTRB(start,text.Top,text.Right,text.Bottom),TextFormat);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);if(Current==null)return;
            if(Strip!=null){Strip.Paint(e.Graphics,hover,pinned);return;}
            if(labelFont==null)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Color warning=BackColor.GetBrightness()<.5f?Color.FromArgb(250,179,145):Color.FromArgb(163,74,38);
            DrawButton(e.Graphics,contextBox,context,composition,Current.Ready && Current.Data.Pct>=90?warning:foreground,0);
            DrawButton(e.Graphics,quotaBox,quota,quotaDetail,quotaLow?warning:foreground,1);
        }
        protected override void Dispose(bool disposing){
            if(disposing){if(labelFont!=null)labelFont.Dispose();measureGraphics.Dispose();measurePixel.Dispose();}
            base.Dispose(disposing);
        }
    }

    internal sealed class Detail:FloatForm {
        readonly bool systemDark;
        internal Detail(){systemDark=dark;Text="Codex Capsule Details";AccessibleName=Ui.T("Codex 胶囊详情");}
        internal int Tab,Filter=-1;internal bool Pinned;internal Reading Current;
        internal bool Statistics;Bar ownerBar;
        bool Strip {get{return Current!=null && Current.Charge!=null;}}
        new Color Paper {get{return Strip?UsageStrip.Paper:base.Paper;}}
        new Color Edge {get{return Strip?Look.C("#393C44"):base.Edge;}}
        new Color Ink {get{return Strip?Look.C("#f0f2f4"):base.Ink;}}
        new Color Muted {get{return Strip?Look.C("#C4C9D2"):base.Muted;}}
        // The detail layout uses DIPs. GDI text expects physical pixel rectangles.
        void DetailText(Graphics g,string text,float x,float y,float w,float h,float size,Color color,bool bold,TextFormatFlags align){
            int px=(int)Math.Round(Math.Max(12,size)*ScaleBy,MidpointRounding.AwayFromZero);
            var rect=Rectangle.FromLTRB((int)Math.Round(x*ScaleBy),(int)Math.Round(y*ScaleBy),
                (int)Math.Round((x+w)*ScaleBy),(int)Math.Round((y+h)*ScaleBy));
            var state=g.Save();
            g.ResetTransform();
            using(var f=NativeText.Face("Microsoft YaHei UI",px,bold))NativeText.Draw(g,text,f,rect,color,align);
            g.Restore(state);
        }
        new void TextAt(Graphics g,string text,float x,float y,float w,float h,float size,Color color,bool bold=false){
            if(!Strip){base.TextAt(g,text,x,y,w,h,size,color,bold);return;}
            DetailText(g,text,x,y,w,h,size,color,bold,TextFormatFlags.Left);
        }
        int logicalWidth,logicalHeight,quotaOffset;float oldScale;
        internal void Place(Bar bar,int tab,bool pinned){
            bool changed=tab!=Tab || Current==null || bar.Current.Id!=Current.Id;
            ownerBar=bar;Current=bar.Current;Tab=tab;Pinned=pinned;if(changed){Filter=-1;quotaOffset=0;}ScaleBy=bar.ScaleBy;
            dark=Strip || systemDark;
            BackColor=Paper;
            if(Strip)Statistics=false;
            var area=Screen.FromRectangle(bar.Bounds).WorkingArea;int w=Math.Min(Ui.Language.StartsWith("zh")?370:470,(int)(area.Width/ScaleBy)-8);
            int qCount=Current.Data==null?0:Current.Data.Quotas.Count;
            int h=tab==0?(Statistics?374:(Current.Ready?420:124)+32):Math.Min(455,Math.Max(142,94+qCount*63));
            if(tab==0 && Strip)h-=32;
            if(tab==1 && Current.Charge!=null)h=qCount==0?164:212+63*Math.Min(5,qCount);
            if(tab==2){
                w=Math.Min(w,Ui.Language.StartsWith("zh")?320:420);
                h=Current.Data==null?100:188;
            }
            int width=(int)(w*ScaleBy),height=(int)(h*ScaleBy);
            int left=tab==2 || (tab==0 && !Strip)?bar.Left:bar.Right-width;
            left=Math.Max(area.Left,Math.Min(left,area.Right-width));
            int top=bar.Top-height-(int)(3*ScaleBy);
            if(top<area.Top)top=Math.Min(area.Bottom-height,bar.Bottom+(int)(3*ScaleBy));
            Bounds=new Rectangle(left,top,width,height);
            if(w!=logicalWidth || h!=logicalHeight || oldScale!=ScaleBy){logicalWidth=w;logicalHeight=h;oldScale=ScaleBy;Shape(new[]{new RectangleF(0,0,w,h)},13);}
            Invalidate();
        }
        protected override void OnMouseClick(MouseEventArgs e){
            base.OnMouseClick(e);int y=(int)(e.Y/ScaleBy);
            if(e.Button!=MouseButtons.Left)return;
            if(Tab==0 && !Strip && y>=38 && y<68){
                Statistics=e.X/ScaleBy>=logicalWidth/2f;
                Place(ownerBar,Tab,Pinned);return;
            }
            if(Tab==0 && !Strip){if(Statistics)return;y-=32;}
            if(Tab==1 && Current!=null && Current.Data!=null && Current.Data.Quotas.Count>5 && y>=logicalHeight-35){
                quotaOffset=quotaOffset+5>=Current.Data.Quotas.Count?0:quotaOffset+5;Invalidate();return;
            }
            if(Tab==0 && Current!=null && Current.Ready && y>=99 && y<237) {
                int k=(y-99)/23;Filter=Filter==k?-1:k;Invalidate();
            }
        }
        static string TokenText(long? value){return value.HasValue?value.Value.ToString("N0",Ui.Culture)+" tok":"—";}
        static string Seconds(double? ms){return ms.HasValue?(ms.Value/1000).ToString("0.#",Ui.Culture)+" s":"—";}
        void Metric(Graphics g,string key,string value,int y){
            int split=(int)(logicalWidth*.57);
            TextAt(g,Ui.T(key),16,y,split-20,21,12,Muted);
            if(!Strip){TextAt(g,value,split,y,logicalWidth-split-16,21,12,Ink);return;}
            Value(g,value,split,y,21,12,Ink,false);
        }
        void Value(Graphics g,string text,float x,int y,int h,int size,Color color,bool bold){
            DetailText(g,text,x,y,logicalWidth-16-x,h,size,color,bold,TextFormatFlags.Right);
        }
        static string Rounds(SessionMetrics m){
            return Ui.T("{0} 轮 · {1} 步",m.Turns>0?m.Turns.ToString(Ui.Culture):"—",m.Steps>0?m.Steps.ToString(Ui.Culture):"—");
        }
        void TimeRows(Graphics g,SessionMetrics m,int y){
            Metric(g,"模型活动用时",Seconds(m.ModelMs),y);Metric(g,"工具调用用时",Seconds(m.ToolMs),y+23);
            Metric(g,"平均首 token（TTFT）",Seconds(m.TtftCount==0?(double?)null:(double)m.TtftMs/m.TtftCount),y+46);
            Metric(g,"输出速度（TPS）",m.Tps.HasValue?m.Tps.Value.ToString("0.#",Ui.Culture)+" tok/s":"—",y+69);
        }
        void TokenRows(Graphics g,SessionMetrics m,int y){
            Metric(g,"缓存命中",m.CachePercent.HasValue?m.CachePercent.Value.ToString("0.#",Ui.Culture)+"%":"—",y);
            Metric(g,"未缓存输入",TokenText(m.Uncached),y+22);Metric(g,"缓存读取",TokenText(m.Cached),y+44);Metric(g,"输出",TokenText(m.Output),y+66);
        }
        void DrawStripDetail(Graphics g){
            int w=logicalWidth;
            var d=Current.Data;
            TextAt(g,Ui.T("会话统计"),16,9,w*.46f-16,28,14,Ink,true);
            Fill(g,Edge,16,44,w-32,1);
            if(d==null){TextAt(g,Current.Status,16,55,w-32,25,12,Muted);return;}
            var m=d.Metrics;
            Value(g,Rounds(m),w*.46f,9,28,13,Ink,true);
            TimeRows(g,m,54);
            TextAt(g,Ui.T("仅统计有计量记录的事件"),16,151,w-32,22,11,Muted);
        }
        void DrawStatistics(Graphics g){
            var d=Current.Data;if(d==null){TextAt(g,Current.Status,16,73,logicalWidth-32,28,13,Muted);return;}
            var m=d.Metrics;int w=logicalWidth;
            TextAt(g,Ui.T("Token 用量"),16,70,w/2-18,25,15,Ink,true);
            TextAt(g,TokenText(m.Total),w/2,70,w/2-16,25,14,Ink,true);
            TokenRows(g,m,99);
            Fill(g,Edge,16,194,w-32,1);
            TextAt(g,Ui.T("会话统计"),16,201,w/2-18,26,15,Ink,true);
            TextAt(g,Rounds(m),w/2,201,w/2-16,26,13,Ink,true);
            TimeRows(g,m,234);
            TextAt(g,Ui.T("仅统计有计量记录的事件"),16,339,w-32,22,11,Muted);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);if(Current==null)return;
            var g=e.Graphics;Canvas(g);int w=logicalWidth;
            PaintBox(g,new RectangleF(.6f,.6f,w-1.2f,logicalHeight-1.2f),13,Paper,Edge);
            if(Tab==2){DrawStripDetail(g);return;}
            TextAt(g,Ui.T(Tab==1?(Current.Charge==null?"账号额度":"中转周额度扣减"):Statistics?"用量与统计":"上下文组成"),16,10,w*.54f-18,26,17,Ink,true);
            TextAt(g,Ui.T(Pinned?"已固定 · 再点收起":"点击胶囊固定"),w*.54f,11,w*.46f-12,23,11,Muted);
            var d=Current.Data;
            if(Tab==0 && !Strip){
                int half=w/2;
                Fill(g,Edge,16,66,w-32,1);Fill(g,Look.Colors[2],Statistics?half:16,65,half-16,2);
                TextAt(g,Ui.T("上下文组成"),16,38,half-20,24,12,Statistics?Muted:Ink,!Statistics);
                TextAt(g,Ui.T("用量与统计"),half+4,38,half-23,24,12,Statistics?Ink:Muted,Statistics);
                if(Statistics){DrawStatistics(g);return;}g.TranslateTransform(0,32);
            }
            if(Tab==1){
                int offset=0;
                var b=Current.Charge;
                if(b!=null){
                    Color tint=b.State=="实扣"?Look.C("#64dda0"):Muted;
                    TextAt(g,b.Amount,16,40,w*.55f-18,31,21,Ink,true);
                    Value(g,Ui.T(b.State),w*.57f,42,28,13,tint,true);
                    Metric(g,"已核对请求",b.Total==0?"—":b.Matched+" / "+b.Total,74);
                    Metric(g,"其中中转补记",b.Extra==0?"—":Bill.Dollars(b.ExtraMicros)+"  ("+b.Extra+")",96);
                    var stamp=b.At==DateTime.MinValue?Ui.T(b.State):Ui.T("更新于 {0}",b.At.ToLocalTime().ToString("T",Ui.Culture));
                    if(b.State=="部分")stamp+="  ·  "+Ui.T("仅统计已核实的扣减");
                    TextAt(g,stamp,16,123,w-32,22,11,Muted);
                    if(d==null || d.Quotas.Count==0)return;
                    Fill(g,Edge,16,153,w-32,1);offset=122;
                }
                if(d==null || d.Quotas.Count==0) {TextAt(g,Ui.T("等待对话返回额度快照"),16,51,w-32,25,13,Muted);return;}
                var now=DateTime.UtcNow;int i=0;
                if(quotaOffset>=d.Quotas.Count)quotaOffset=0;
                foreach(var q in d.Quotas.OrderBy(v=>v.Pool=="codex"?0:1).ThenBy(v=>v.Minutes).Skip(quotaOffset).Take(5)){
                    int y=42+offset+63*i++;bool expired=q.Expired(now);
                    TextAt(g,(q.Pool=="codex"?"Codex":q.Pool)+" · "+q.Window,16,y,w-108,22,13,Ink,true);
                    TextAt(g,expired?Ui.T("等待刷新"):Ui.T("剩余 {0}",Look.P(q.Left)),w-146,y,135,22,13,Ink,true);
                    Fill(g,Edge,16,y+27,w-32,4);if(!expired)Fill(g,Look.Colors[2],16,y+27,(float)((w-32)*q.Left/100),4);
                    string reset=q.Reset>0?Ui.T("{0} 重置",Ui.Stamp(now.Add(q.Until(now)),false)):Ui.T("重置时间未知");
                    TextAt(g,(expired?Ui.T("已到重置时间"):q.Countdown(now))+"  ·  "+reset,16,y+34,w-32,19,11,Muted);
                }
                string last=Ui.Stamp(d.Quotas.Max(q=>q.Seen),true);
                TextAt(g,Ui.T("会话额度快照")+"  ·  "+last+(d.Quotas.Count>5?"  ·  "+Ui.T("点击翻页 {0}/{1}",quotaOffset/5+1,(d.Quotas.Count+4)/5):""),16,logicalHeight-30,w-30,20,11,Muted);
                return;
            }
            if(!Current.Ready){TextAt(g,Current.Status,16,49,w-32,26,14,Muted);return;}
            TextAt(g,Ui.T("已用 {0}",Look.P(d.Pct)),16,37,w*.43f-20,29,21,Ink,true);
            TextAt(g,Look.K(d.Used)+" / "+Look.K(d.Limit)+" tokens",w*.43f,40,w*.57f-15,24,13,Muted);
            string change=double.IsNaN(d.Delta)?Ui.T("等待读数"):Ui.T("{0} 个百分点",d.Delta.ToString("+0.#;-0.#;0",Ui.Culture));
            TextAt(g,Ui.T("本轮 {0}   ·   {1} 更新",change,d.Measured.ToLocalTime().ToString("T",Ui.Culture)),16,71,w-32,20,11,Muted);
            for(int i=0;i<6;i++){
                int y=99+i*23;double share=d.Used>0?d.Parts[i]/d.Used:0;
                if(Filter==i)Fill(g,dark?Look.C("#373B42"):Look.C("#EAF0F7"),10,y,w-20,22);
                Fill(g,Look.Colors[i],17,y+8,7,7);TextAt(g,Ui.T(Meter.Categories[i]),32,y,w*.4f-35,22,12,Ink);
                Fill(g,Edge,w*.4f,y+9,w*.6f-120,4);Fill(g,Look.Colors[i],w*.4f,y+9,(float)((w*.6f-120)*share),4);
                TextAt(g,"≈"+Look.K(d.Parts[i])+"  ·  "+Look.P(share*100),w-109,y,99,22,11.5f,Muted);
            }
            TextAt(g,Filter<0?Ui.T("大条目排行（估算）"):Ui.T("{0} · 大条目（估算）",Ui.T(Meter.Categories[Filter])),16,248,w-32,23,13,Ink,true);
            var rows=d.Top.Where(v=>Filter<0 || Filter==v.Group).Take(3).ToArray();
            if(rows.Length==0)TextAt(g,Ui.T("没有可归类条目"),16,273,w-32,20,12,Muted);
            for(int i=0;i<rows.Length;i++){var entry=rows[i];int y=273+i*20;
                TextAt(g,(i+1)+".  "+entry.Label,16,y,w-100,20,12,Muted);TextAt(g,"≈"+Look.K(entry.Size),w-76,y,62,20,12,Ink);}
            string note=d.Compact!=""?Ui.T("最近压缩  {0}",d.Compact):Ui.T("最近请求的 token 总量 / 有效窗口");
            TextAt(g,note,16,343,w-32,20,11,Muted);
            string draft=Current.Host.Draft<0?Ui.T("超过 10 万字符，草稿待估"):Current.Host.Draft>0?Ui.T("草稿约 {0} tokens · 发出后约 {1}",Look.K(Current.Host.Draft),Look.P(100*(d.Used+Current.Host.Draft)/d.Limit)):Ui.T("分类按可见文本估算，差额计入未归类");
            TextAt(g,draft,16,365,w-32,20,11,Muted);TextAt(g,Ui.T("点分类可筛选排行，再点一次查看全部"),16,387,w-32,20,11,Muted);
        }
    }
}
