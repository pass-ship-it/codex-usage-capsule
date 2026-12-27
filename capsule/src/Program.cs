using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodexCapsule {
    internal static class Program {
        const string StopEvent=@"Local\CodexUsageMonitor.Standalone.Stop";
        [STAThread] static int Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--stop-overlay"){
                EventWaitHandle signal;
                if(EventWaitHandle.TryOpenExisting(StopEvent,out signal))using(signal)signal.Set();
                return 0;
            }
            if(args.Length==1 && args[0]=="--dashboard")return Launcher.Run(true);
            if(args.Length==1 && args[0]=="--service-only")return Launcher.Run(false);
            if(args.Length==2 && (args[0]=="--probe" || args[0]=="--probe-relay")) return Probe(args[1],args[0]=="--probe-relay");
            if(args.Length==2 && args[0]=="--test") return Checks.Run(args[1]);
            int port=0;
            bool standalone=args.Length==0 || (args.Length==1 && args[0]=="--overlay");
            if(!standalone && (args.Length!=2 || args[0]!="--monitor" || !int.TryParse(args[1],out port) || port<1 || port>65535))return 2;
            bool first;
            using(var owned=new Mutex(true,@"Local\CodexCapsule.Windows.1",out first)) {
                if(!first)return 4;
                using(var stop=standalone?new EventWaitHandle(false,EventResetMode.AutoReset,StopEvent):null)
                using(var app=new Companion(port,stop)) Application.Run(app);
            }
            return 0;
        }
        internal static Reading Fetch(LocalStore store,IntPtr handle,Surface previous=null,bool sampleColor=true) {
            var host=Desktop.Inspect(handle,previous,sampleColor); if(host==null)return null;
            var id=store.Resolve(host.Title);
            var data=store.Read(id);
            if(host.Document.Current.Name!=host.Title)return null;
            // Keep the UI's reading immutable while the worker consumes the next batch.
            if(data!=null)data=new Snapshot{Used=data.Used,Limit=data.Limit,Delta=data.Delta,Measured=data.Measured,Model=data.Model,
                Requests=data.Requests,Metrics=data.Metrics,Compact=data.Compact,WaitingAfterCompact=data.WaitingAfterCompact,Parts=(double[])data.Parts.Clone(),Top=data.Top,Quotas=data.Quotas};
            return new Reading{Host=host,Id=id,Data=data,State=id==""?"等待识别对话":data==null?"正在读取对话":""};
        }
        static int Probe(string path,bool billing) {
            try{
                var language=new LanguageSettings(LocalStore.DefaultRoot,Companion.PreferenceDirectory);
                language.Refresh(CultureInfo.CurrentUICulture.Name);
                var store=new LocalStore(LocalStore.DefaultRoot);var h=Desktop.AnyHost();var r=Fetch(store,h);
                for(int pass=1;pass<24 && r!=null && r.Id!="" && r.Data==null;pass++)r=Fetch(store,h);
                var lines=new List<string>{"host="+(h!=IntPtr.Zero),"anchor="+(r!=null),"languageMode="+language.Mode,"effectiveLocale="+language.EffectiveTag,"displayLanguage="+Ui.Language};
                if(r!=null){
                    if(billing && r.Data!=null){
                        var relay=new Relay();var batch=r.Data.Requests;
                        lines.Add("configured="+relay.Supports(batch));
                        r.Charge=relay.Query(r.Id,batch);
                        lines.Add("settled="+(r.Charge.State=="实扣"));
                        lines.Add("amount="+r.Charge.Amount);
                        lines.Add("verified="+r.Charge.Matched+"/"+r.Charge.Total);
                        lines.Add("currentThread="+(r.Id==Environment.GetEnvironmentVariable("CODEX_THREAD_ID")));
                    }
                    lines.Add("uniqueThread="+(r.Id!=""));lines.Add("ready="+r.Ready);lines.Add("recognizedComposer="+r.Host.Composer);
                    lines.Add("threadFileLoaded="+(r.Data!=null));
                    if(r.Data!=null){lines.Add("hasMeasurement="+r.Data.Ready);lines.Add("used="+r.Data.Used);lines.Add("window="+r.Data.Limit);}
                    if(r.Data!=null){var m=r.Data.Metrics;lines.Add("sessionTurns="+m.Turns);lines.Add("sessionSteps="+m.Steps);lines.Add("sessionTokens="+m.Total);lines.Add("timingAvailable="+(m.Tps.HasValue && m.TtftCount>0));}
                    lines.Add("anchorBounds="+r.Host.ModelBox);lines.Add("availableWidthDip="+r.Host.Space);
                    lines.Add("scopedComposer="+!r.Host.ComposerBounds.IsEmpty);
                    lines.Add("matchedModel="+(r.Data!=null && Desktop.Matches(r.Data.Model,r.Host.Model)));
                    lines.Add("categoryCount="+(r.Data==null?0:r.Data.Parts.Count(x=>x>0)));
                    lines.Add("quotaWindowCount="+(r.Data==null?0:r.Data.Quotas.Count));lines.Add("rankedEntries="+(r.Data==null?0:r.Data.Top.Count));
                    if(r.Host.Space>=150)using(var bar=new Bar())using(var detail=new Detail()){
                        bar.Place(r);detail.Place(bar,0,false);lines.Add("capsuleBounds="+bar.Bounds);
                        if(billing && r.Charge!=null && r.Id==Environment.GetEnvironmentVariable("CODEX_THREAD_ID")){
                            using(var rendered=bar.StripPreview()){
                                rendered.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),"current-strip.png"),System.Drawing.Imaging.ImageFormat.Png);
                            }
                        }
                        lines.Add("clearOfModel="+(bar.Right<=r.Host.ModelBox.Left));lines.Add("popupAbove="+(detail.Bottom<=bar.Top));
                    }
                }
                File.WriteAllLines(path,lines);return r!=null && r.Ready && r.Host.Space>=150 &&
                    (!billing || r.Charge!=null && r.Charge.HasValue) ? 0 : 2;
            }catch(Exception e){File.WriteAllText(path,"probeError="+e.GetType().Name);return 3;}
        }
    }
    internal sealed class Companion:ApplicationContext {
        readonly LocalStore store=new LocalStore(LocalStore.DefaultRoot);
        readonly Bar bar=new Bar();readonly Detail panel=new Detail();
        readonly NotifyIcon tray=new NotifyIcon();readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly System.Windows.Forms.Timer clock=new System.Windows.Forms.Timer{Interval=110};
        readonly SynchronizationContext ui;
        internal static readonly string PreferenceDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexUsageMonitor","Capsule");
        readonly LanguageSettings language=new LanguageSettings(LocalStore.DefaultRoot,PreferenceDirectory);
        readonly ToolStripMenuItem status=new ToolStripMenuItem{Enabled=false},languageMenu=new ToolStripMenuItem(),thresholds=new ToolStripMenuItem(),quit=new ToolStripMenuItem();
        readonly string prefs=Path.Combine(PreferenceDirectory,"threshold.txt");
        string statusKey="等待 Codex 前台窗口";
        DateTime due,leaveAt,languageDue;bool busy,closing;IntPtr last;int tab=-1;bool pinned;
        readonly ToolStripMenuItem dashboard=new ToolStripMenuItem();
        readonly StreamWriter output;
        readonly Relay relay;
        readonly EventWaitHandle stop;
        readonly BillingCache cache=new BillingCache();
        readonly ToolStripMenuItem check=new ToolStripMenuItem();
        DateTime lastWindow=DateTime.UtcNow;
        bool refresh;
        string sent;
        DateTime hostCheck,missedAt;
        void CheckBackground() {
            busy=true;
            Task.Run(()=>{
                string id="";
                try {
                    var h=Desktop.SingleHost();
                    if(h!=IntPtr.Zero)id=store.Resolve(Desktop.DocumentTitle(h));
                }catch(Exception e){Debug.WriteLine(e.GetType().Name);}
                if(!closing)ui.Post(_=>{
                    busy=false;
                    if(!closing && Desktop.ActiveHost()==IntPtr.Zero)Report(id==""?"waiting":"background",id);
                },null);
            });
        }
        // Only a state and a unique thread UUID travel over the anonymous child pipe.
        void Report(string state,string id="") {
            if(output==null)return;
            var next=state+" "+id;
            if(next==sent)return;
            try {output.WriteLine(next);sent=next;}catch(IOException){ExitThread();}
        }
        internal Companion(int port,EventWaitHandle stopSignal) {
            stop=stopSignal;
            var init=bar.Handle;ui=SynchronizationContext.Current??new WindowsFormsSynchronizationContext();
            if(port==0)relay=new Relay();
            else{
                output=new StreamWriter(Console.OpenStandardOutput(),new System.Text.UTF8Encoding(false)){AutoFlush=true};
                Report("waiting");
                Task.Run(()=>{
                    try {Console.OpenStandardInput().ReadByte();}catch(IOException){}
                    if(!closing)ui.Post(_=>{if(!closing)ExitThread();},null);
                });
            }
            try {int value;if(File.Exists(prefs) && int.TryParse(File.ReadAllText(prefs),out value) && Levels.Contains(value))bar.Threshold=value;}catch(IOException){}catch(UnauthorizedAccessException){}
            menu.Items.Add(status);menu.Items.Add(new ToolStripSeparator());
            dashboard.Click+=(s,e)=>{
                try { Process.Start(new ProcessStartInfo("http://127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture)+"/"){UseShellExecute=true}); }
                catch(System.ComponentModel.Win32Exception) {}
            };
            if(relay==null)menu.Items.Add(dashboard);
            else{
                check.Click+=(s,e)=>{refresh=true;due=DateTime.MinValue;};
                menu.Items.Add(check);
            }
            menu.Items.Add(languageMenu);
            foreach(string choice in new[]{LanguageSettings.Follow}.Concat(Ui.Languages)){
                string mode=choice;var item=new ToolStripMenuItem{Tag=mode};
                item.Click+=(s,e)=>{language.Select(mode);RefreshLanguage(true);};languageMenu.DropDownItems.Add(item);
            }
            if(relay==null)menu.Items.Add(thresholds);
            foreach(int num in Levels){
                int threshold=num;var opt=new ToolStripMenuItem(num==0?"关闭高亮":num+"%"){Checked=num==bar.Threshold};
                opt.Click+=(s,e)=>{bar.Threshold=threshold;foreach(ToolStripMenuItem item in thresholds.DropDownItems)item.Checked=item==opt;
                    try{Directory.CreateDirectory(Path.GetDirectoryName(prefs));File.WriteAllText(prefs,threshold.ToString());}catch(IOException){}catch(UnauthorizedAccessException){}
                };thresholds.DropDownItems.Add(opt);
            }
            quit.Click+=(s,e)=>ExitThread();menu.Items.Add(quit);RefreshLanguage(true);
            tray.Icon=SystemIcons.Information;tray.ContextMenuStrip=menu;tray.Visible=true;
            bar.ContextMenuStrip=menu;panel.ContextMenuStrip=menu;
            bar.OpenPanel+=Open;clock.Tick+=(s,e)=>Tick();clock.Start();
        }
        static readonly int[] Levels={0,5,10,20};
        void SetStatus(string key){statusKey=key;status.Text=key==null && bar.Current!=null?bar.Current.Status:Ui.T(key??"等待用量");}
        void RefreshLanguage(bool force){
            if(!language.Refresh(CultureInfo.CurrentUICulture.Name) && !force)return;
            languageMenu.Text=Ui.T("界面语言");
            dashboard.Text=Ui.T("打开用量面板");
            check.Text=Ui.T("重新核账");
            foreach(ToolStripMenuItem item in languageMenu.DropDownItems){
                var mode=(string)item.Tag;
                item.Text=mode==LanguageSettings.Follow?Ui.T("跟随 Codex"):Ui.Names[Array.IndexOf(Ui.Languages,mode)];
                item.Checked=mode==language.Mode;
            }
            thresholds.Text=Ui.T("底栏低额度高亮");thresholds.DropDownItems[0].Text=Ui.T("关闭高亮");
            quit.Text=Ui.T(relay==null?"退出胶囊":"退出浮层");tray.Text=Ui.T(relay==null?"Codex 胶囊 · 上下文与额度":"上下文与美元实扣");bar.AccessibleName=tray.Text;panel.AccessibleName=Ui.T("Codex 胶囊详情");
            SetStatus(statusKey);
            if(bar.Visible && bar.Current!=null){bar.Place(bar.Current);if(panel.Visible)panel.Place(bar,tab,pinned);}
        }
        void ClosePanel(){tab=-1;pinned=false;bar.SetPinned(-1);panel.Hide();leaveAt=DateTime.MinValue;}
        void Clear(){bar.Hide();bar.Current=null;ClosePanel();missedAt=DateTime.MinValue;}
        internal static bool KeepDuringRedraw(Surface previous,IntPtr window,string title,TimeSpan missed){
            return previous!=null && previous.Window==window && !string.IsNullOrEmpty(title) &&
                previous.Title==title && missed.TotalSeconds<2.5;
        }
        void UpdateCharge(Reading r,DateTime now){
            var batch=r.Data==null?null:r.Data.Requests;
            if(batch==null || r.Id==""){r.Charge=new Bill{State="待结算"};return;}
            if(!relay.Supports(batch)){r.Charge=new Bill{State="未配置中转"};return;}
            r.Charge=cache.Display(r.Id,batch);
            if(r.Host.Space<150 || !cache.Begin(r.Id,batch,now,refresh))return;
            refresh=false;
            Task.Run(()=>{
                var bill=relay.Query(r.Id,batch);
                if(!closing)ui.Post(_=>{
                    cache.Complete(bill,DateTime.UtcNow);
                    due=DateTime.MinValue; // re-inspect foreground before showing new data
                },null);
            });
        }
        void Open(int next,bool click) {
            if(bar.Current==null || !bar.Visible)return;
            if(click && pinned && next==tab){ClosePanel();return;}
            if(!click && pinned)return;
            if(click){pinned=true;bar.SetPinned(next);}
            tab=next;leaveAt=DateTime.MinValue;panel.Place(bar,tab,pinned);if(!panel.Visible)panel.Show();
        }
        void Tick() {
            if(stop!=null && stop.WaitOne(0)){ExitThread();return;}
            var now=DateTime.UtcNow;var host=Desktop.ActiveHost();
            if(now>=languageDue){RefreshLanguage(false);languageDue=now.AddSeconds(1);}
            if(host!=last){Clear();due=DateTime.MinValue;last=host;}
            if(host==IntPtr.Zero){
                SetStatus("等待 Codex 前台窗口");
                if(relay!=null){
                    if(now>=hostCheck){
                        hostCheck=now.AddSeconds(4);
                        if(Desktop.AnyHost()!=IntPtr.Zero)lastWindow=now;
                        else if((now-lastWindow).TotalSeconds>=15)ExitThread();
                    }
                    return;
                }
                if(!busy && now>=hostCheck) {
                    hostCheck=now.AddSeconds(5);
                    CheckBackground();
                }
                return;
            }
            lastWindow=now;
            if(panel.Visible && !pinned && !bar.Bounds.Contains(Cursor.Position) && !panel.Bounds.Contains(Cursor.Position)){
                if(leaveAt==DateTime.MinValue)leaveAt=now;
                if((now-leaveAt).TotalMilliseconds>220)ClosePanel();
            }else leaveAt=DateTime.MinValue;
            if(busy || now<due)return;busy=true;due=now.AddMilliseconds(520);
            Surface previous=bar.Current==null?null:bar.Current.Host;
            bool sampleColor=relay==null;
            Task.Run(()=>{
                Reading result=null;string title=null;
                try{result=Program.Fetch(store,host,previous,sampleColor);}catch(Exception e){Debug.WriteLine(e.GetType().Name);}
                if(result==null && previous!=null){
                    try{title=Desktop.DocumentTitle(host);}catch(Exception e){Debug.WriteLine(e.GetType().Name);}
                }
                if(!closing)ui.Post(s=>{
                    busy=false;if(closing || host!=Desktop.ActiveHost())return;
                    if(result==null){
                        if(missedAt==DateTime.MinValue)missedAt=DateTime.UtcNow;
                        if(KeepDuringRedraw(previous,host,title,DateTime.UtcNow-missedAt)){
                            due=DateTime.UtcNow.AddMilliseconds(140);
                            return;
                        }
                        Clear();SetStatus("等待模型选择器");Report("waiting");return;
                    }
                    missedAt=DateTime.MinValue;
                    if(bar.Current!=null && (result.Id!=bar.Current.Id || result.Host.Title!=bar.Current.Host.Title))ClosePanel();
                    if(relay!=null)UpdateCharge(result,DateTime.UtcNow);
                    if(!bar.Place(result)){Clear();SetStatus("底栏空间不足 · 可收起侧栏");Report("narrow",result.Id);return;}
                    if(!bar.Visible)bar.Show();
                    Report(result.Id==""?"unmatched":"ready",result.Id);
                    SetStatus(result.Ready?"正在显示当前对话":null);
                    if(tab>=0 && panel.Visible)panel.Place(bar,tab,pinned);
                },null);
            });
        }
        protected override void ExitThreadCore(){
            closing=true;clock.Stop();tray.Visible=false;panel.Close();bar.Close();base.ExitThreadCore();
        }
        protected override void Dispose(bool disposing){
            if(disposing){closing=true;clock.Dispose();tray.Dispose();menu.Dispose();panel.Dispose();bar.Dispose();if(output!=null)output.Dispose();}
            base.Dispose(disposing);
        }
    }
}
