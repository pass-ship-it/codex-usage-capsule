using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace CodexCapsule {
    internal sealed class Surface {
        internal IntPtr Window; internal Rectangle ModelBox,ComposerBounds,Frame; internal int Space; internal float Scale;
        internal Color ComposerColor;
        internal string Title="",Model=""; internal double Draft; internal bool Composer;
        internal AutomationElement Document;
    }
    internal static class Desktop {
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);
        static Color ComposerColor(IntPtr window,Rectangle button) {
            // The gap between the overlay and the model button contains plain composer background.
            var p=new Point(button.Left-2,button.Top+button.Height/2);
            if(GetAncestor(WindowFromPoint(p),2)!=window)return Color.Empty;
            var dc=GetDC(IntPtr.Zero);if(dc==IntPtr.Zero)return Color.Empty;
            try {
                uint rgb=GetPixel(dc,p.X,p.Y);
                return rgb==uint.MaxValue?Color.Empty:Color.FromArgb((int)(rgb&255),(int)((rgb>>8)&255),(int)((rgb>>16)&255));
            }finally{ReleaseDC(IntPtr.Zero,dc);}
        }
        static Condition Is(ControlType t) {return new PropertyCondition(AutomationElement.ControlTypeProperty,t);}
        static readonly string[] automatic={"Auto","自动","自动选择","自動","自動選擇","자동","자동 선택","Automatique","Automatisch","Automático"};
        static readonly Regex modelName=new Regex(@"^(GPT\b|o[1-9]\b|Codex\b|模型(?:选择|選擇)?$|Select model\b|Model$|Modèle$|Modell$|Modelo$|モデル$|모델$)",RegexOptions.IgnoreCase);
        static readonly Regex effort=new Regex(@"\s+(?:极高|極高|超高|非常高|高|中|低|最低|自动|自動|extra high|very high|medium|high|low|xhigh|max|ultra|非常に高い|最高|高い|標準|低い|매우 높음|최고|높음|중간|낮음|très élevé[e]?|élevé[e]?|moyen(?:ne)?|faible|sehr hoch|hoch|mittel|niedrig|muy alt[oa]|muito alt[oa]|alt[oa]|m[eé]di[oa]|baj[oa]|baix[oa])(?:\s.*)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string Key(string s) {return Regex.Replace((s??"").ToLowerInvariant(),@"[^a-z0-9.]","");}
        internal static bool Matches(string model,string button) {
            if(string.IsNullOrWhiteSpace(model)) return false;
            // Compare model identity before localized effort labels. Permit labels with whitespace or hyphens.
            string clean=effort.Replace(button.Trim(),"");
            return Key(model)==Key(clean) || automatic.Contains(button.Trim(),StringComparer.OrdinalIgnoreCase);
        }
        static bool IsCodex(Process p) {
            try {
                return p.ProcessName.Equals("Codex",StringComparison.OrdinalIgnoreCase) ||
                    (p.ProcessName.Equals("ChatGPT",StringComparison.OrdinalIgnoreCase) &&
                    p.MainModule.FileName.IndexOf("OpenAI.Codex",StringComparison.OrdinalIgnoreCase)>=0);
            } catch(System.ComponentModel.Win32Exception) {return false;} catch(InvalidOperationException) {return false;}
        }
        internal static IntPtr ActiveHost() {
            IntPtr h=GetForegroundWindow();int pid;GetWindowThreadProcessId(h,out pid);
            if(h==IntPtr.Zero || pid==0 || IsIconic(h)) return IntPtr.Zero;
            try {using(var p=Process.GetProcessById(pid)) {
                return IsCodex(p) ? h : IntPtr.Zero;
            }} catch(ArgumentException){return IntPtr.Zero;} catch(InvalidOperationException){return IntPtr.Zero;}
        }
        internal static IntPtr AnyHost() {
            var active=ActiveHost();if(active!=IntPtr.Zero) return active;
            foreach(var name in new[]{"ChatGPT","Codex"}) foreach(var p in Process.GetProcessesByName(name))
                using(p) {if(p.MainWindowHandle!=IntPtr.Zero && IsWindowVisible(p.MainWindowHandle) && IsCodex(p)) return p.MainWindowHandle;}
            return IntPtr.Zero;
        }
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,IntPtr data);
        delegate bool WindowCallback(IntPtr hwnd,IntPtr data);
        // If the monitor starts in front of Codex, only use a single unambiguous window.
        internal static IntPtr SingleHost() {
            IntPtr found=IntPtr.Zero;
            EnumWindows((hwnd,unused)=>{
                if(!IsWindowVisible(hwnd) || IsIconic(hwnd))return true;
                int pid;GetWindowThreadProcessId(hwnd,out pid);
                try {
                    using(var p=Process.GetProcessById(pid)){
                        if(!IsCodex(p))return true;
                        if(found!=IntPtr.Zero){found=IntPtr.Zero;return false;}
                        found=hwnd;
                    }
                } catch(ArgumentException) {} catch(InvalidOperationException) {}
                return true;
            },IntPtr.Zero);
            return found;
        }
        internal static string DocumentTitle(IntPtr hwnd) {
            var root=AutomationElement.FromHandle(hwnd);
            var doc=root==null?null:root.FindFirst(TreeScope.Descendants,new AndCondition(Is(ControlType.Document),new PropertyCondition(AutomationElement.AutomationIdProperty,"RootWebArea")));
            return doc==null?"":doc.Current.Name??"";
        }
        static Rectangle Box(System.Windows.Rect r) {
            if(r.IsEmpty || r.Width<1 || r.Height<1 || r.Width>65536 || r.Height>65536) return Rectangle.Empty;
            return Rectangle.FromLTRB((int)Math.Round(r.Left),(int)Math.Round(r.Top),(int)Math.Round(r.Right),(int)Math.Round(r.Bottom));
        }
        // Only peers of the real editor occupy the composer row. The Chromium
        // accessibility tree also exposes buttons scrolled *behind* the composer.
        internal static int ComposerSpace(Rectangle group,Rectangle editor,Rectangle model,float scale,IEnumerable<Rectangle> peers){
            int left=Math.Max(group.Left,editor.Left),mid=model.Top+model.Height/2;
            foreach(var b in peers)
                if(b.Top<=mid && b.Bottom>mid && b.Right<=model.Left && b.Right>left)left=b.Right;
            return (int)Math.Floor((model.Left-left)/scale)-8;
        }
        internal static bool RestoreRow(Surface next,Surface prior){
            if(prior==null || prior.Window!=next.Window || prior.Title!=next.Title || next.Title=="" ||
                next.Frame.Size!=prior.Frame.Size || prior.ComposerBounds.IsEmpty || next.ComposerBounds.IsEmpty ||
                prior.ComposerBounds.Width!=next.ComposerBounds.Width || next.Scale!=prior.Scale ||
                prior.ModelBox.IsEmpty || prior.Space<150)return false;
            var row=prior.ModelBox;
            row.Offset(next.ComposerBounds.Left-prior.ComposerBounds.Left,next.ComposerBounds.Bottom-prior.ComposerBounds.Bottom);
            if(!next.Frame.Contains(row) || !next.ComposerBounds.Contains(row))return false;
            next.ModelBox=row;next.Model=prior.Model;next.Space=prior.Space;
            return true;
        }
        static readonly Condition buttons=new OrCondition(Is(ControlType.Button),Is(ControlType.ComboBox));
        static readonly Regex editorName=new Regex("tiptap|ProseMirror|composer",RegexOptions.IgnoreCase);
        static bool ModelControl(string name){
            return name.Length<=70 && (modelName.IsMatch(name) || automatic.Contains(name,StringComparer.OrdinalIgnoreCase));
        }
        static void Draft(Surface s,AutomationElement edit){
            // An in-progress render can invalidate a text range; this should
            // never change the validity of the already measured toolbar.
            try{
                if(!edit.Current.HasKeyboardFocus)return;
                object pattern;
                if(edit.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
                    var value=((TextPattern)pattern).DocumentRange.GetText(100001);
                    if(!string.IsNullOrWhiteSpace(value))s.Draft=value.Length>100000?-1:Meter.Estimate(value.Trim());
                }
            }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        }
        static bool InspectComposer(Surface s,CacheRequest cache,Surface prior){
            AutomationElementCollection edits;
            using(cache.Activate())edits=s.Document.FindAll(TreeScope.Descendants,Is(ControlType.Edit));
            AutomationElement edit=null;Rectangle editBox=Rectangle.Empty;
            foreach(AutomationElement node in edits){
                var z=node.Cached;
                if(!editorName.IsMatch(z.ClassName??""))continue;
                var box=Box(z.BoundingRectangle);
                if(box.IsEmpty || !s.Frame.IntersectsWith(box) || box.Bottom<=editBox.Bottom)continue;
                edit=node;editBox=box;
            }
            if(edit==null)return false;
            var group=TreeWalker.RawViewWalker.GetParent(edit);
            if(group==null)return false;
            var area=Box(group.Current.BoundingRectangle);
            if(area.IsEmpty || area.Bottom<s.Frame.Top+s.Frame.Height*.45 || area.Bottom>s.Frame.Bottom+2*s.Scale ||
               area.Height>editBox.Height+420*s.Scale || area.Width<180*s.Scale)return false;
            s.ComposerBounds=area;s.Composer=true;
            var controls=new List<Rectangle>();
            AutomationElementCollection siblings;
            using(cache.Activate())siblings=group.FindAll(TreeScope.Children,buttons);
            foreach(AutomationElement node in siblings){
                var z=node.Cached;var box=Box(z.BoundingRectangle);
                if(box.IsEmpty || !area.IntersectsWith(box) || box.Bottom<=editBox.Bottom ||
                    box.Height<10*s.Scale || box.Height>65*s.Scale)continue;
                var name=z.Name??"";
                if(ModelControl(name) && box.Top>=s.ModelBox.Top && s.Frame.Contains(box)){
                    s.ModelBox=box;s.Model=name;
                }
                if(!z.IsOffscreen || (z.ClassName??"").IndexOf("composer",StringComparison.OrdinalIgnoreCase)>=0)controls.Add(box);
            }
            if(s.ModelBox.IsEmpty){
                if(!RestoreRow(s,prior))return false;
                s.Space=Math.Min(s.Space,ComposerSpace(area,editBox,s.ModelBox,s.Scale,controls));
            }else s.Space=ComposerSpace(area,editBox,s.ModelBox,s.Scale,controls);
            Draft(s,edit);
            return true;
        }
        internal static Surface Inspect(IntPtr hwnd,Surface prior=null,bool sampleColor=true) {
            if(hwnd==IntPtr.Zero) return null;
            var root=AutomationElement.FromHandle(hwnd);if(root==null) return null;
            var bounds=Box(root.Current.BoundingRectangle); if(bounds.IsEmpty) return null;
            var doc=root.FindFirst(TreeScope.Descendants,new AndCondition(Is(ControlType.Document),new PropertyCondition(AutomationElement.AutomationIdProperty,"RootWebArea")));
            if(doc==null) return null;
            var s=new Surface{Window=hwnd,Frame=bounds,Document=doc,Title=doc.Current.Name??"",Scale=Math.Max(.75f,GetDpiForWindow(hwnd)/96f)};
            var cache=new CacheRequest();
            foreach(var property in new[]{AutomationElement.ControlTypeProperty,AutomationElement.IsOffscreenProperty,AutomationElement.BoundingRectangleProperty,
                    AutomationElement.ClassNameProperty,AutomationElement.NameProperty})cache.Add(property);
            if(InspectComposer(s,cache,prior)){
                if(sampleColor && s.Space>=150)s.ComposerColor=ComposerColor(hwnd,s.ModelBox);
                return s;
            }
            // Fallback for builds whose controls are wrapped in extra UIA groups.
            AutomationElementCollection all;
            using(cache.Activate())all=doc.FindAll(TreeScope.Descendants,new OrCondition(Is(ControlType.Button),Is(ControlType.Edit),Is(ControlType.ComboBox)));
            var controls=new List<Rectangle>(); AutomationElement edit=null; Rectangle editBox=Rectangle.Empty;
            foreach(AutomationElement node in all) {
                var z=node.Cached; if(z.IsOffscreen) continue;
                var box=Box(z.BoundingRectangle);
                if(box.IsEmpty || box.Bottom<bounds.Top+bounds.Height*.45 || !bounds.IntersectsWith(box)) continue;
                if(z.ControlType==ControlType.Edit) {
                    if(editorName.IsMatch(z.ClassName??"") && box.Bottom>editBox.Bottom) {edit=node;editBox=box;}
                    continue;
                }
                if(box.Height<10*s.Scale || box.Height>65*s.Scale) continue;
                if((z.ClassName??"").IndexOf("composer",StringComparison.OrdinalIgnoreCase)<0)continue;
                if(!s.ComposerBounds.IsEmpty && !s.ComposerBounds.IntersectsWith(box))continue;
                controls.Add(box);
                var name=z.Name??"";
                if(!ModelControl(name) || box.Top<s.ModelBox.Top && !s.ModelBox.IsEmpty) continue;
                s.ModelBox=box;s.Model=name;
            }
            if(s.ModelBox.IsEmpty || edit==null) return null;
            s.Space=ComposerSpace(s.ComposerBounds.IsEmpty?bounds:s.ComposerBounds,editBox,s.ModelBox,s.Scale,controls);
            if(sampleColor && s.Space>=150)s.ComposerColor=ComposerColor(hwnd,s.ModelBox);
            s.Composer=edit!=null;
            Draft(s,edit);
            return s;
        }
    }
}
