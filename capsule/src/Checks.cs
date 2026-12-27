using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Data=System.Collections.Generic.Dictionary<string,object>;

namespace CodexCapsule {
    internal static class Checks {
        static readonly JavaScriptSerializer json=new JavaScriptSerializer();
        static Data D(params object[] values){var d=new Data();for(int i=0;i<values.Length;i+=2)d[(string)values[i]]=values[i+1];return d;}
        static Data Row(string kind,Data payload){return D("timestamp","2026-11-30T01:00:00Z","type",kind,"payload",payload);}
        static Data Msg(string role,string text){return D("type","message","role",role,"content",new[]{D("type","input_text","text",text)});}
        static Data Usage(int used,int seq,int limit){return Row("event_msg",D("type","token_count","info",D("last_token_usage",D("total_tokens",used),"total_token_usage",D("total_tokens",seq),"model_context_window",limit)));}
        static Data Limits(){return Row("event_msg",D("type","token_count","rate_limits",D("limit_id","codex","primary",D("used_percent",28,"window_minutes",300,"resets_at",2000000000),"secondary",D("used_percent",9,"window_minutes",10080,"resets_at",2000050000))));}
        static Data Turn(string id,string model){return Row("turn_context",D("turn_id",id,"model",model));}
        static Data Parsed(Data row){return Json.Parse(json.Serialize(row));}
        static void Give(Meter m,Data row){m.Accept(Parsed(row));}
        static void Assert(bool condition,string name,List<string> results){if(!condition)throw new InvalidOperationException(name);results.Add("PASS "+name);}
        static void CheckLanguages(string temp,Snapshot existing,List<string> results){
            var profile=Path.Combine(temp,"locale-profile");var prefs=Path.Combine(temp,"prefs");
            Directory.CreateDirectory(profile);
            string path=Path.Combine(profile,"config.toml");
            string decoy="[project]\nlocaleOverride='de'\nnotes='''\n[desktop]\nlocaleOverride='ja'\n'''\n";
            File.WriteAllText(path,decoy+"[desktop] # generated config\nlocaleOverride=\"zh-CN\"\n");
            var settings=new LanguageSettings(profile,prefs);
            Assert(settings.Mode==LanguageSettings.Follow && settings.Refresh("en-US") && Ui.Language=="zh-Hans","default follows the desktop locale, ignoring unrelated TOML values",results);
            File.WriteAllText(path,"[desktop]\nlocaleOverride='en-GB'\n");
            Assert(settings.Refresh("zh-CN") && Ui.Language=="en" && Ui.Culture.Name=="en-GB","running process picks up desktop language edits",results);
            Assert(existing.Top.First().Label.StartsWith("Result: 读取文件") && existing.Quotas[0].Window=="5h","existing entries and quotas retranslate while preserving tool names",results);
            settings.Select("ja");settings.Refresh("en-US");
            var reopened=new LanguageSettings(profile,prefs);reopened.Refresh("en-US");
            Assert(reopened.Mode=="ja" && Ui.T("界面语言")=="表示言語","explicit language preference persists",results);
            File.WriteAllText(path,"desktop.localeOverride='zh-HK' # regional variant\n");
            Assert(!reopened.Refresh("en-US") && Ui.Language=="ja","pinned language stays active across host changes",results);
            reopened.Select(LanguageSettings.Follow);reopened.Refresh("en-US");
            Assert(Ui.Language=="zh-Hant" && Ui.T("周")=="週","switching back follows the current Traditional Chinese locale",results);
            File.Delete(path);reopened.Refresh("es-MX");
            Assert(Ui.Language=="es" && Ui.T("退出")=="Salir","automatic host locale uses Windows display language when unset",results);
            File.WriteAllText(path,"[desktop]\nlocaleOverride='system'\n");reopened.Refresh("fr-CA");
            Assert(Ui.Language=="fr" && Ui.T("界面语言")=="Langue","explicit system default follows display language",results);
            File.WriteAllText(path,"[desktop]\nlocaleOverride='fi-FI'\n");reopened.Refresh("zh-CN");
            Assert(Ui.Language=="en" && Ui.T("等待用量")=="Waiting for usage","unsupported locale has a consistent English fallback",results);
            foreach(var lang in Ui.Languages){
                Ui.Use(lang);
                Assert(Ui.T("{0}剩 {1}",existing.Quotas[0].Window,"72%").Contains("72%") && existing.Top.First().Label.Contains("读取文件"),"formatted quota and localized item: "+lang,results);
            }
            Assert(Desktop.Matches("gpt-6.2-astra","GPT-6.2 Astra Sehr hoch") && Desktop.Matches("gpt-6.2-astra","GPT-6.2 Astra 매우 높음"),"localized model effort labels preserve thread binding",results);
            Ui.Use("zh-CN");
        }
        static void CheckSessionMetrics(string temp,List<string> results){
            var events=new List<Data>();var tokens=D("input_tokens",1000,"cached_input_tokens",800,"output_tokens",90,"total_tokens",1090);
            events.Add(Turn("t1","model"));events.Add(Row("token_usage_record",D("turn_id","t1","response_id","r1","thread_token_usage",tokens)));
            events.Add(events.Last());events.Add(Row("token_usage_record",D("turn_id","t1","response_id","r2","thread_token_usage",tokens)));
            events.Add(Row("event_msg",D("type","task_complete","turn_id","t1","time_to_first_token_ms",500)));events.Add(events.Last());
            events.Add(Row("event_msg",D("type","item_completed","turn_id","t1","item",D("type","AgentMessage","id","m"),"started_at_ms",1000,"completed_at_ms",2000,"content_token_count",90)));
            events.Add(events.Last());
            foreach(var start in new[]{5000,4800})events.Add(Row("event_msg",D("type","item_completed","item",D("type","CommandExecution"),"started_at_ms",start,"completed_at_ms",start+1000)));
            string file=Path.Combine(temp,"metrics.jsonl");File.WriteAllLines(file,events.Select(x=>json.Serialize(x)),new UTF8Encoding(false));
            var reader=new SessionFile(file);var stats=reader.Read().Metrics;
            Assert(stats.Total==1090 && stats.Uncached==200 && stats.CachePercent==80 && stats.Cached==800 && stats.Output==90,"cumulative session token breakdown",results);
            Assert(stats.Turns==1 && stats.Steps==2 && stats.TtftCount==1 && stats.TtftMs==500,"deduplicated turns, model requests and TTFT",results);
            Assert(stats.ToolMs==1200 && stats.ModelMs==1000 && stats.Tps==90,"parallel timed events and observed stream TPS",results);
            Assert(reader.Read().Metrics.Steps==2 && !new SessionMetrics().Tps.HasValue,"idle reads and missing timing",results);
        }
        static void CheckBilling(List<string> results){
            var list=new RequestList();
            list.Accept(Row("session_meta",D("id","a","model_provider","local")),"a");
            Assert(!list.Accept(Row("session_meta",D("id","b","model_provider","wrong")),"a") &&
                !list.Accept(Row("token_usage_record",D("thread_id","b","response_id","resp_other")),"a"),"replayed foreign requests are excluded",results);
            var row=Row("token_usage_record",D("thread_id","a","response_id","resp_one"));
            list.Accept(row,"a");list.Accept(row,"a");
            var first=list.Freeze();
            Assert(first.Provider=="local" && first.Ids.SequenceEqual(new[]{"resp_one"}) && first==list.Freeze(),"idle reads reuse a single deduplicated request list",results);
            list.Accept(Row("token_usage_record",D("response_id","resp_two")),"a");
            var second=list.Freeze();
            var bill=Bill.From(D("matched",1,"micros",4370000,"supplement",D("matched",1,"total",1,"micros",150000)),first);
            Assert(bill.Amount=="$4.52" && bill.Extra==1 && bill.Matched==2 && bill.Total==2 && bill.State=="实扣","relay-only weekly deductions included exactly once",results);
            var cache=new BillingCache();DateTime now=DateTime.UtcNow;
            Assert(cache.Begin("a",first,now,false) && !cache.Begin("b",second,now,false),"one SSH lookup in flight",results);
            cache.Complete(bill,now);
            Assert(!cache.Display("b",first).HasValue && cache.Display("a",first).Amount=="$4.52","late settlement cannot cross between chats",results);
            Assert(!cache.Begin("a",first,now.AddHours(2),false) && !cache.Begin("a",second,now.AddSeconds(7),false) &&
                cache.Display("a",second).State=="上次" && cache.Begin("a",second,now.AddSeconds(16),false),"no idle polling and bounded refresh after a new step",results);
            var partial=Bill.From(D("matched",1,"micros",120000),second);
            cache.Complete(partial,now);
            Assert(cache.Display("a",second).State=="部分" && !cache.Display("a",first).HasValue,"partial and rolled back snapshots never become full totals",results);
            Assert(!Bill.From(D("matched",0,"micros",0),first).HasValue && Bill.From(D("matched",1,"micros",0),first).Amount=="$0.00","distinguish unverified from confirmed zero",results);
            list.Accept(Row("token_usage_record",D("response_id","resp_1');bad")),"a");
            Assert(list.Freeze().Missing==1 && list.Freeze().Ids.Length==2,"invalid response ID excluded and counted as missing",results);
            bool refused=false;try{Bill.From(D("matched",2,"micros",1),first);}catch(InvalidDataException){refused=true;}
            Assert(refused,"inconsistent relay result refused",results);
            var bad=new RequestList();bad.Accept(Row("session_meta",D("id","other")),"a");
            Assert(bad.WrongOwner,"wrong rollout owner rejected",results);
        }
        sealed class WheelPanel:System.Windows.Forms.Panel {
            internal void ScrollDown(){
                OnMouseWheel(new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.None,0,0,0,-120));
            }
        }
        static void CheckScroll(List<string> results){
            var frame=new Rectangle(284,203,1700,945);
            var footer=new Rectangle(746,1034,737,98);
            var editor=new Rectangle(758,1048,713,40);
            var model=new Rectangle(1258,1096,145,28);
            var peers=new[]{new Rectangle(754,1096,29,28),new Rectangle(782,1096,79,28),model,new Rectangle(1410,1096,29,28)};
            var hwnd=new IntPtr(12);
            var prior=new Surface{Title="A",Window=hwnd,Frame=frame,ComposerBounds=footer,ModelBox=model,Space=389,Scale=1};
            using(var bar=new Bar())using(var list=new WheelPanel()){
                list.Size=frame.Size;list.AutoScroll=true;list.AutoScrollMinSize=new Size(600,9400);
                var handle=list.Handle;list.PerformLayout();
                var read=new Reading{Id="a",Host=prior,Charge=new Bill{State="实扣",Matched=1,Total=1,Micros=1370000}};
                Assert(bar.Place(read),"initial toolbar position",results);
                var position=bar.Bounds;int collisions=0;
                for(int i=0;i<40;i++){
                    list.ScrollDown();
                    int y=frame.Top+1020+list.AutoScrollPosition.Y;
                    // Long transcript with unrelated response actions every 60px.
                    var behind=Enumerable.Range(0,100).Select(j=>new Rectangle(1116,y+60*j,90,36)).ToArray();
                    if(Desktop.ComposerSpace(footer,editor,model,1,peers.Concat(behind))<150)collisions++;
                    var next=new Surface{Title="A",Window=hwnd,Frame=frame,ComposerBounds=footer,Scale=1};
                    if(i%4==0){
                        if(!Desktop.RestoreRow(next,prior))throw new InvalidOperationException("missing model during scroll");
                    }else{
                        next.ModelBox=model;next.Space=Desktop.ComposerSpace(footer,editor,model,1,peers);
                    }
                    read.Host=next;
                    if(!bar.Place(read) || bar.Bounds!=position)throw new InvalidOperationException("toolbar moved during wheel input");
                    prior=next;
                }
                Assert(list.AutoScrollPosition.Y<0 && collisions>0,"reproduced old obstruction and held the full strip through 40 downward wheel events",results);
                var other=new Surface{Title="B",Window=hwnd,Frame=frame,ComposerBounds=footer,Scale=1};
                Assert(!Desktop.RestoreRow(other,prior) && !Companion.KeepDuringRedraw(prior,hwnd,"B",TimeSpan.Zero),"never bridge a redraw between conversations",results);
                Assert(Companion.KeepDuringRedraw(prior,hwnd,"A",TimeSpan.FromMilliseconds(900)) &&
                    !Companion.KeepDuringRedraw(prior,hwnd,"A",TimeSpan.FromSeconds(3)) &&
                    !Companion.KeepDuringRedraw(prior,IntPtr.Zero,"A",TimeSpan.Zero),"short same-chat redraw keeps the strip while focus changes clear it",results);
                other.Title="A";other.ComposerBounds=new Rectangle(746,1000,737,132);
                Assert(Desktop.RestoreRow(other,prior) && other.ModelBox==model,"multiline draft remains bottom anchored",results);
                other.ComposerBounds=new Rectangle(746,1000,604,132);
                Assert(!Desktop.RestoreRow(other,prior),"resizing invalidates cached geometry",results);
            }
        }
        internal static int Run(string report){
            var results=new List<string>();Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report)));
            string temp=Path.Combine(Path.GetTempPath(),"codex-capsule-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try{
                CheckSessionMetrics(temp,results);
                CheckBilling(results);
                CheckScroll(results);
                var m=new Meter();Give(m,Turn("a","gpt-6.2-astra"));
                Give(m,Row("response_item",Msg("developer",new string('d',192))));
                Give(m,Row("response_item",Msg("user",new string('问',68))));
                Give(m,Row("response_item",D("type","custom_tool_call","call_id","123","name","读取文件","input","test")));
                Give(m,Row("response_item",D("type","custom_tool_call_output","call_id","123","output",new string('x',1200))));
                Give(m,Row("response_item",Msg("assistant",new string('答',92))));
                Give(m,Usage(570,20000,1500));Give(m,Limits());var d=m.View;
                Assert(d.Pct==38 && d.Used==570,"latest request divided by effective window",results);
                Assert(Math.Abs(d.Parts.Sum()-570)<.001 && d.Parts[5]>0,"composition accounts for residual",results);
                Assert(d.Parts[0]>0 && d.Parts[1]>0 && d.Parts[2]>0 && d.Parts[3]>0,"user, assistant, tool and instruction text parsed from JSON arrays",results);
                Assert(d.Top.First().Label.Contains("读取文件"),"largest output associated with tool call",results);
                CheckLanguages(temp,d,results);
                var boundary=new Meter();Give(boundary,Turn("a","gpt"));Give(boundary,Row("response_item",Msg("user","上一轮")));
                Give(boundary,Row("token_usage_record",D("usage",D("total_tokens",100),"thread_token_usage",D("total_tokens",100))));
                Give(boundary,Row("response_item",D("type","function_call_output","output",new string('t',800))));
                Give(boundary,Usage(100,100,1000));
                Assert(boundary.View.Parts[2]==0,"a tool result arriving after a request is counted on the next request",results);
                Assert(d.Quotas.Count==2 && d.Quotas[0].Left==72,"quota remaining and separate windows",results);
                Assert(d.Quotas[0].Expired(new DateTime(2040,1,1,0,0,0,DateTimeKind.Utc)),"expired quota never inferred as replenished",results);
                Give(m,Turn("b","gpt-6.2-astra"));Give(m,Usage(675,20675,1500));Give(m,Usage(690,21365,1500));
                Assert(Math.Abs(d.Delta-8)<.001,"delta against start of user turn across requests",results);
                Give(m,Row("compacted",D("message","压缩摘要","replacement_history",new[]{Msg("user","压缩摘要")})));
                Assert(!d.Ready,"usage hidden during compaction",results);
                Give(m,Row("event_msg",D("type","context_compacted")));Give(m,Usage(90,21455,1500));
                Assert(d.Ready && d.Pct==6 && d.Parts[4]>0 && d.Parts[2]==0 && d.Compact.Contains("46% → 6%"),"post-compaction summary and before/after",results);
                Give(m,Turn("c","different"));Assert(!d.Ready,"old model invalidated",results);
                Give(m,Usage(90,21455,1500));Assert(!d.Ready,"quota-only echo cannot revive previous model",results);
                Assert(Desktop.Matches("gpt-6.2-astra","GPT-6.2 Astra 极高") && !Desktop.Matches("gpt-6","GPT-6.2 Astra 极高"),"model identity",results);
                Give(m,Row("response_item",Msg("user",new string('x',10000))));Give(m,Usage(50,21505,1500));
                Assert(Math.Abs(d.Parts.Sum()-50)<.001 && d.Parts.All(x=>x>=0),"estimate overflow calibrated",results);
                Give(m,Row("event_msg",D("type","thread_rolled_back")));Give(m,Usage(50,21505,1500));
                Assert(!d.Ready,"rollback waits for a new request",results);
                var dir=Path.Combine(temp,"sessions","2026","11","30");Directory.CreateDirectory(dir);
                string a=Guid.NewGuid().ToString(),b=Guid.NewGuid().ToString(),idx=Path.Combine(temp,"session_index.jsonl");
                File.WriteAllText(idx,json.Serialize(D("id",a,"thread_name","A"))+"\n"+json.Serialize(D("id",b,"thread_name","B"))+"\n",new UTF8Encoding(false));
                string fa=Path.Combine(dir,"rollout-sample-"+a+".jsonl"),fb=Path.Combine(dir,"rollout-sample-"+b+".jsonl");
                string lead=json.Serialize(Turn("first","gpt-6.2-astra"))+"\n";
                File.WriteAllText(fa,lead+json.Serialize(Usage(120,120,1000))+"\n",new UTF8Encoding(false));
                File.WriteAllText(fb,lead+json.Serialize(Usage(310,310,1000))+"\n",new UTF8Encoding(false));
                var store=new LocalStore(temp);
                Assert(store.Read(store.Resolve("A")).Pct==12 && store.Read(store.Resolve("B")).Pct==31,"foreground A/B isolation",results);
                File.AppendAllText(fa,json.Serialize(Usage(810,930,1000))+"\n");
                Assert(store.Read(store.Resolve("B")).Pct==31,"background A does not replace B",results);
                Assert(store.Read(store.Resolve("A")).Pct==81,"switch back picks latest A",results);
                var next=json.Serialize(Usage(820,1750,1000));File.AppendAllText(fa,next.Substring(0,20));
                Assert(store.Read(a).Pct==81,"partial JSONL record deferred",results);
                File.AppendAllText(fa,next.Substring(20)+"\n");Assert(store.Read(a).Pct==82,"partial record resumes",results);
                File.AppendAllText(idx,json.Serialize(D("id",b,"thread_name","A"))+"\n");
                Assert(store.Resolve("A")=="" && store.Resolve("B")=="" && store.Read("")==null,"duplicate and renamed titles do not misbind",results);
                Assert(Meter.Estimate("abcd")==1 && Meter.Estimate("中文")>1,"draft estimate supports Latin and CJK",results);
                // Render the actual controls using a synthetic reading, without capture of a user's desktop.
                var preview=new Meter();Give(preview,Turn("demo","gpt-6.2-astra"));
                Give(preview,Row("response_item",Msg("developer",new string('d',60000))));
                Give(preview,Row("response_item",Msg("user",new string('问',6500))));
                Give(preview,Row("response_item",Msg("assistant",new string('答',8750))));
                Give(preview,Row("response_item",D("type","function_call_output","name","读取文件","output",new string('x',194000))));
                Give(preview,Usage(98192,98192,258400));Give(preview,Limits());
                var now=DateTime.UtcNow;
                foreach(var quota in preview.View.Quotas){
                    quota.Seen=now;
                    quota.Reset=(long)(now.AddMinutes(quota.Minutes==300?133:7972)-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
                }
                using(var bar=new Bar())using(var detail=new Detail()){
                    var r=new Reading{Id="sample",Data=preview.View,Host=new Surface{Model="GPT-6.2 Astra 极高",ModelBox=new Rectangle(600,560,120,28),Scale=1,Space=434,ComposerColor=Color.White}};
                    Assert(bar.Place(r) && bar.Right<=600,"desktop anchor clearance",results);
                    detail.Place(bar,0,false);
                    using(var panelImage=new Bitmap(detail.Width,detail.Height))using(var pills=new Bitmap(bar.Width,bar.Height))
                    using(var combined=new Bitmap(Math.Max(bar.Width,detail.Width)+24,detail.Height+bar.Height+28)){
                        bar.DrawToBitmap(pills,new Rectangle(Point.Empty,pills.Size));detail.DrawToBitmap(panelImage,new Rectangle(Point.Empty,panelImage.Size));
                        Assert(pills.GetPixel(22,2).ToArgb()==Color.White.ToArgb() && pills.GetPixel(22,bar.Height-3).ToArgb()==Color.White.ToArgb(),"idle capsule blends into composer at both edges",results);
                        bar.SetPinned(0);using(var selected=new Bitmap(bar.Width,bar.Height)){
                            bar.DrawToBitmap(selected,new Rectangle(Point.Empty,selected.Size));
                            Assert(selected.GetPixel(22,2).ToArgb()!=Color.White.ToArgb() && selected.GetPixel(bar.Width-22,2).ToArgb()==Color.White.ToArgb(),"rounded active background is scoped to selected button",results);
                        }bar.SetPinned(-1);
                        using(var g=Graphics.FromImage(combined)){g.Clear(Color.White);g.DrawImageUnscaled(panelImage,12,10);g.DrawImageUnscaled(pills,12,detail.Height+15);}
                        combined.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)),"preview.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Ui.Use("en-US");bar.Place(r);detail.Place(bar,0,true);
                    using(var image=new Bitmap(detail.Width,detail.Height)){
                        detail.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                        Assert(detail.Pinned && detail.Current.Id==r.Id,"pinned context panel renders after language change",results);
                    }
                    Ui.Use("de-DE");bar.Place(r);detail.Place(bar,1,true);
                    using(var image=new Bitmap(detail.Width,detail.Height)){
                        detail.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                        Assert(detail.Current.Data.Quotas[1].Window=="Woche","quota panel renders translated windows and reset times",results);
                    }
                    Ui.Use("zh-CN");
                    r.Charge=new Bill{Matched=226,Total=226,Micros=9754580,Extra=5,ExtraMicros=162329,State="实扣",At=DateTime.UtcNow};
                    r.Data.Metrics=new SessionMetrics{Turns=9,Steps=221,StreamMs=1000,StreamTokens=62,Input=27000000,Cached=26460000,Total=27211953,Output=211953};
                    r.Data.Used=r.Data.Limit*.4;
                    foreach(int width in new[]{535,389,371,344,315,280,235,180,150}){
                        if(width==371){
                            r.Data.Metrics=new SessionMetrics{Turns=13,Steps=275,StreamMs=1000,StreamTokens=62,Input=35000000,Cached=33950000,Total=35053012,Output=53012};
                            r.Charge.Micros=13705800;
                        }
                        r.Host.Space=width;r.Host.ModelBox=new Rectangle(600,560,120,width==535?34:28);
                        Assert(bar.Place(r) && bar.Width==Math.Min(width,344) && bar.Strip!=null,"strip width "+width,results);
                        var tabs=Enumerable.Range(0,bar.Width).Select(i=>bar.Strip.Hit(i)).Distinct().ToArray();
                        Assert(tabs.SequenceEqual(new[]{2,1,0}),"session, cost and context hover regions only "+width,results);
                        using(var image=bar.StripPreview()){
                            Assert(image.GetPixel(0,0).A==0 && image.GetPixel(image.Width-1,image.Height-1).A==0 &&
                                image.GetPixel(image.Width/2,2).ToArgb()==UsageStrip.Paper.ToArgb() &&
                                !bar.Region.IsVisible(0,0) && bar.Region.IsVisible(1,bar.Height/2),"rounded native strip mask "+width,results);
                            image.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)),"strip-"+width+".png"),System.Drawing.Imaging.ImageFormat.Png);
                        }
                        foreach(int part in tabs){
                            detail.Place(bar,part,false);
                            using(var panel=new Bitmap(detail.Width,detail.Height))detail.DrawToBitmap(panel,new Rectangle(Point.Empty,panel.Size));
                        }
                    }
                    r.Host.Space=389;
                    foreach(int dpi in new[]{100,125,150,200}){
                        r.Host.Scale=dpi/100f;
                        r.Host.ModelBox=new Rectangle(1000,650,160,(int)(28*r.Host.Scale));
                        Assert(bar.Place(r) && bar.Height==r.Host.ModelBox.Height && bar.Width==344*dpi/100 &&
                            bar.Right<=r.Host.ModelBox.Left && !bar.Region.IsVisible(0,0) &&
                            bar.Region.IsVisible(bar.Width/2,bar.Height/2),"native text and rounded corners at "+dpi+"%",results);
                        using(var sample=bar.StripPreview()){
                            sample.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)),"dpi-"+dpi+".png"),System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    r.Host.Scale=1;r.Host.ModelBox=new Rectangle(600,560,120,28);
                    Assert(bar.Place(r) && bar.Right<=600,"dollar overlay clears the model selector",results);
                    var verifiedBill=r.Charge;
                    foreach(string filename in new[]{"dollars.png","no-relay.png"}){
                        if(filename=="no-relay.png"){
                            r.Charge=new Bill{State="未配置中转"};
                            Assert(bar.Place(r) && r.Charge.Amount=="—" && !r.Charge.HasValue,"no relay displays no charge",results);
                        }
                        detail.Place(bar,1,false);
                        using(var panel=new Bitmap(detail.Width,detail.Height))using(var pills=bar.StripPreview())
                        using(var both=new Bitmap(detail.Width+24,detail.Height+bar.Height+26)){
                            detail.DrawToBitmap(panel,new Rectangle(Point.Empty,panel.Size));
                            using(var g=Graphics.FromImage(both)){
                                g.Clear(Color.White);g.DrawImageUnscaled(panel,12,10);
                                g.DrawImageUnscaled(pills,both.Width-pills.Width-12,detail.Height+14);
                            }
                            both.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)),filename),System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    r.Charge=verifiedBill;
                    foreach(var lang in Ui.Languages){
                        Ui.Use(lang);
                        foreach(string state in new[]{"实扣","部分","上次","核对中","待结算","暂不可用","未配置中转","等待新请求"}){
                            r.Charge.State=state;r.Host.Space=150;
                            Assert(bar.Place(r) && bar.Width<=150 && bar.Right<=600,"narrow USD "+lang+" "+state,results);
                        }
                    }
                    Ui.Use("zh-CN");r.Charge.State="实扣";
                    r.Host.Space=180;Assert(bar.Place(r) && bar.Width<=180 && bar.Right<=600,"compact layout",results);
                    r.Host.Scale=1.5f;r.Host.ModelBox=new Rectangle(800,600,155,42);r.Host.ComposerColor=Color.FromArgb(35,36,38);
                    Assert(bar.Place(r) && bar.Top==600 && bar.Height==42 && bar.Width<=270 && bar.BackColor==UsageStrip.Paper,"uses host height, DPI and dark strip color",results);
                    r.Host.Space=80;Assert(!bar.Place(r),"occupied button row is not covered",results);
                }
                File.WriteAllLines(report,results);return 0;
            }catch(Exception e){results.Add("FAIL "+e);File.WriteAllLines(report,results);return 1;}
            finally{foreach(var f in Directory.EnumerateFiles(temp,"*",SearchOption.AllDirectories))File.Delete(f);
                foreach(var dir in Directory.GetDirectories(temp,"*",SearchOption.AllDirectories).OrderByDescending(s=>s.Length))Directory.Delete(dir);
                Directory.Delete(temp);}
        }
    }
}
