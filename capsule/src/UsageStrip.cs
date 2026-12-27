using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace CodexCapsule {
    // Windows measures and rasterizes every glyph at its final device pixel size.
    // A narrower layout changes the wording, never the aspect ratio of the font.
    internal static class NativeText {
        internal const TextFormatFlags Flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|
            TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter;
        internal static Font Face(string name,int px,bool bold=false){
            return new Font(name,Math.Max(1,px),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        internal static int Measure(Graphics g,string text,Font font){
            return string.IsNullOrEmpty(text)?0:TextRenderer.MeasureText(g,text,font,Size.Empty,Flags).Width;
        }
        internal static void Draw(Graphics g,string text,Font font,Rectangle box,Color color,TextFormatFlags align=TextFormatFlags.Left){
            if(box.Width<=0 || box.Height<=0 || string.IsNullOrEmpty(text))return;
            TextRenderer.DrawText(g,text,font,box,color,Flags|align|TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class UsageStrip {
        internal static readonly Color Paper=Look.C("#1B1C20");
        static readonly Color edge=Look.C("#404249"),line=Look.C("#B6BBC6"),label=Look.C("#E1E4EA");
        internal const int MaxWidth=344;
        static readonly int[] tabs={2,1,0};
        readonly int[] cuts;
        readonly float scale;
        readonly string[] timing;
        readonly string money,badge,context;
        readonly float percent;
        readonly bool settled,priced,previous;
        internal readonly int PixelWidth,PixelHeight,Radius;
        int Px(float dip){return (int)Math.Round(dip*scale,MidpointRounding.AwayFromZero);}
        static string Number(double? n){return n.HasValue?Math.Round(n.Value,MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture):"—";}

        internal UsageStrip(Reading r){
            var m=r.Data==null?new SessionMetrics():r.Data.Metrics;
            var b=r.Charge;
            scale=r.Host.Scale;
            int space=Math.Min(MaxWidth,r.Host.Space);
            PixelWidth=(int)Math.Floor(space*scale);
            PixelHeight=Math.Min(Px(34),r.Host.ModelBox.Height);
            Radius=Math.Min(Px(9),PixelHeight/2);
            string turns=m.Turns>0?Number(m.Turns):"—",steps=m.Steps>0?Number(m.Steps):"—";
            string speed=Number(m.Tps);
            percent=r.Ready?(float)Math.Min(100,Math.Max(0,r.Data.Pct)):0;
            context=r.Ready?Number(percent)+"%":"—";
            money=b.HasValue?b.Amount:"—";settled=b.State=="实扣";priced=b.HasValue;previous=b.State=="上次";
            badge=Ui.T(b.State);
            bool zh=Ui.Language.StartsWith("zh");
            string rounds=zh?turns+"轮 "+steps+"步":turns+"T "+steps+"S";
            timing=new[]{
                Ui.T("{0} 轮 · {1} 步",turns,steps).Replace(" · "," ")+" · "+speed+" tok/s",
                rounds+" · "+speed+" tok/s",rounds+" · "+speed+"/s",rounds,steps+(zh?"步":"S")};
            // Stable hit targets, even when the price or response speed changes.
            int tail=Px(space>=320?66:space>=265?60:space>=200?54:48);
            int cost=Px(space>=335?113:space>=300?106:space>=253?96:space>=205?87:76);
            cuts=new[]{0,PixelWidth-tail-cost,PixelWidth-tail,PixelWidth};
        }
        internal int Hit(int x){
            for(int i=0;i<tabs.Length;i++)if(x<cuts[i+1])return tabs[i];
            return 0;
        }
        internal GraphicsPath Outline(){
            return Look.Round(new RectangleF(0,0,PixelWidth,PixelHeight),Radius);
        }
        void Icon(Graphics g,bool gauge,int x){
            var save=g.Save();
            g.TranslateTransform(x,PixelHeight/2f);
            g.ScaleTransform(scale,scale);
            using(var pen=new Pen(line,1.35f)){
                if(gauge){
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    g.DrawArc(pen,.7f,-5.3f,12.6f,12.6f,147,246);
                    g.DrawLine(pen,7,1,10.4f,-2.4f);
                    using(var center=new SolidBrush(line))g.FillEllipse(center,5.65f,-.35f,2.7f,2.7f);
                }else{
                    pen.Width=2;pen.Color=Look.C("#484C55");
                    g.DrawEllipse(pen,1,-6,12,12);
                    pen.Color=percent>=90?Look.C("#FFB968"):Look.C("#C6CDDA");
                    if(percent>0)g.DrawArc(pen,1,-6,12,12,-90,percent*3.6f);
                }
            }
            g.Restore(save);
        }
        void DrawMetric(Graphics g,int i,Font font){
            int width=cuts[i+1]-cuts[i],gap=Px(PixelWidth>=Px(270)?6:4);
            int icon=Px(14),room=width-icon-gap-Px(PixelWidth>=Px(310)?10:5);
            string text=context;
            if(i==0){
                text="";
                foreach(var option in timing)if(NativeText.Measure(g,option,font)<=room){text=option;break;}
            }
            int size=NativeText.Measure(g,text,font);
            bool showIcon=i==0 || size<=room;
            int extra=showIcon?icon+gap:0;
            int x=cuts[i]+Math.Max(0,(width-(text==""?icon:extra+size))/2);
            if(showIcon)Icon(g,i==0,x);
            if(text!="")NativeText.Draw(g,text,font,new Rectangle(x+extra,0,size+1,PixelHeight),label);
        }
        void DrawPrice(Graphics g,Font amount,Font status){
            int available=cuts[2]-cuts[1]-Px(6),gap=Px(6);
            int tagHeight=Math.Min(Px(19),PixelHeight-Px(4));
            int amountWidth=NativeText.Measure(g,money,amount);
            int textWidth=NativeText.Measure(g,badge,status);
            bool dot=amountWidth+gap+textWidth+Px(20)<=available;
            int tagWidth=textWidth+Px(dot?20:10);
            bool full=amountWidth+gap+tagWidth<=available;
            string value=money;
            // Keep the billing state unambiguous if a translated label won't fit.
            if(!full){
                value=!priced?badge:(settled?"":previous?"~":"≥")+money;
                amountWidth=NativeText.Measure(g,value,amount);
                if(amountWidth>available){value="—";amountWidth=NativeText.Measure(g,value,amount);}
                tagWidth=gap=0;
            }
            int x=cuts[1]+Math.Max(Px(3),(cuts[2]-cuts[1]-amountWidth-gap-tagWidth)/2);
            Color accent=Look.C(settled?"#77EDB1":"#FFCB82");
            NativeText.Draw(g,value,amount,new Rectangle(x,0,Math.Min(available,amountWidth+1),PixelHeight),
                full?Look.C("#FAFBFF"):accent);
            if(!full)return;
            int tag=x+amountWidth+gap;
            var box=new Rectangle(tag,(PixelHeight-tagHeight)/2,tagWidth,tagHeight);
            using(var path=Look.Round(box,Px(6)))
            using(var fill=new SolidBrush(Look.C(settled?"#143B2E":"#403121")))g.FillPath(fill,path);
            if(dot){
                int d=Px(4);
                using(var brush=new SolidBrush(accent))g.FillEllipse(brush,tag+Px(6),box.Top+(tagHeight-d)/2,d,d);
            }
            NativeText.Draw(g,badge,status,new Rectangle(tag+Px(dot?14:5),box.Top,textWidth+1,tagHeight),accent);
        }
        internal void Paint(Graphics g,int hover,int pinned){
            var saved=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            using(var path=Look.Round(new RectangleF(.5f,.5f,PixelWidth-1,PixelHeight-1),Radius-.5f))
            using(var bg=new SolidBrush(Paper))
            using(var stroke=new Pen(edge,1)){
                g.FillPath(bg,path);g.DrawPath(stroke,path);
            }
            for(int i=0;i<tabs.Length;i++){
                if(hover==tabs[i] || pinned==tabs[i]){
                    int inset=Px(2);
                    var rect=Rectangle.FromLTRB(cuts[i]+inset,inset,cuts[i+1]-inset,PixelHeight-inset);
                    using(var path=Look.Round(rect,Radius-inset))
                    using(var brush=new SolidBrush(Look.C("#2B2E35")))g.FillPath(brush,path);
                }
                if(i>0)using(var rule=new SolidBrush(edge))
                    g.FillRectangle(rule,cuts[i],(PixelHeight-Px(12))/2,Math.Max(1,Px(.8f)),Px(12));
            }
            bool wide=PixelWidth>=Px(300);
            using(var face=NativeText.Face("Microsoft YaHei UI",Px(wide?13:12)))
            using(var cost=NativeText.Face("Segoe UI Semibold",Px(wide?14:13)))
            using(var tag=NativeText.Face("Microsoft YaHei UI",Px(12))){
                DrawMetric(g,0,face);
                DrawPrice(g,cost,tag);
                DrawMetric(g,2,face);
            }
            g.Restore(saved);
        }
    }
}
