using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Data = System.Collections.Generic.Dictionary<string, object>;

namespace CodexCapsule {
    internal static class Json {
        internal static Data Parse(string line) {
            return new JavaScriptSerializer { MaxJsonLength = 67108864, RecursionLimit = 160 }.Deserialize<Data>(line);
        }
        internal static object Get(Data d, string key) { object v; return d != null && d.TryGetValue(key, out v) ? v : null; }
        internal static Data Obj(Data d, string key) { return Get(d, key) as Data; }
        internal static string Str(Data d, string key) { return Get(d, key) as string ?? ""; }
        internal static double Num(Data d, string key, double missing = -1) {
            var v = Get(d, key); double n;
            return v != null && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !double.IsNaN(n) && !double.IsInfinity(n) ? n : missing;
        }
        internal static IEnumerable<Data> Items(object v) {
            var a = v as IList; return a == null ? Enumerable.Empty<Data>() : a.OfType<Data>();
        }
        internal static string Text(object v) {
            if (v is string) return (string)v;
            return string.Join("\n", Items(v).Select(x => Str(x,"text")).Where(s => s.Length > 0));
        }
    }

    internal sealed class Entry {
        internal string Key,Tool; internal double Size; internal int Group,Index;
        internal string Label {get{
            string text=Tool==null?Ui.T(Key):Ui.T(Key,Tool.Length==0?Ui.T("工具"):Tool);
            return Index==0?text:Ui.T("{0} · 第 {1} 项",text,Index);
        }}
    }
    internal sealed class Quota {
        internal string Pool; internal double Minutes, Used; internal long Reset; internal DateTime Seen;
        internal double Left { get { return Math.Max(0, 100 - Used); } }
        internal bool Expired(DateTime utc) { return Reset > 0 && Until(utc).TotalSeconds <= 0; }
        internal TimeSpan Until(DateTime utc) { return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(Reset) - utc; }
        internal string Window { get {
            if (Minutes == 10080) return Ui.T("周"); if (Minutes > 0 && Minutes % 1440 == 0) return Ui.T("{0}天",Minutes/1440);
            if (Minutes > 0 && Minutes % 60 == 0) return Ui.T("{0}小时",Minutes/60);
            return Minutes > 0 ? Ui.T("{0}分钟",Minutes) : Ui.T("额度");
        } }
        internal string Countdown(DateTime now) {
            if (Reset <= 0) return Ui.T("重置时间未知"); if (Expired(now)) return Ui.T("等待刷新");
            var left = Until(now); return left.TotalDays >= 1 ? Ui.T("{0}天",(int)left.TotalDays)+" "+Ui.T("{0}小时",left.Hours) : (left.Hours > 0 ? Ui.T("{0}小时",left.Hours)+" " : "")+Ui.T("{0}分钟",Math.Max(left.Hours > 0 ? 0 : 1,left.Minutes));
        }
    }
    internal sealed class Snapshot {
        internal RequestBatch Requests;
        internal SessionMetrics Metrics;
        internal double Used, Limit, Delta = double.NaN;
        internal DateTime Measured; internal string Model = "", Compact = "";
        internal bool WaitingAfterCompact;
        internal double[] Parts = new double[6]; internal List<Entry> Top = new List<Entry>();
        internal List<Quota> Quotas = new List<Quota>();
        internal double Pct { get { return Limit > 0 ? 100*Used/Limit : 0; } }
        internal bool Ready { get { return Limit > 0 && !WaitingAfterCompact; } }
    }

    internal sealed class Meter {
        readonly MetricsReader metrics=new MetricsReader();
        internal static readonly string[] Categories = {"用户消息","助手回复","工具","指令","压缩摘要","未归类"};
        internal readonly Snapshot View = new Snapshot();
        readonly double[] counts = new double[5];
        readonly List<Entry> entries = new List<Entry>();
        readonly Dictionary<string,string> calls = new Dictionary<string,string>();
        readonly Dictionary<string,List<Quota>> pools = new Dictionary<string,List<Quota>>();
        string turn = "", model = ""; double baseline = double.NaN, compactBefore = double.NaN, baseSize, lastSequence = -1;
        int ordinal; bool compactPending, sawCompactionRecord; DateTime compactAt;
        string latestCompactTurn=""; bool expectCompactNotice;
        double[] requestParts; List<Entry> requestTop; double requestUsed=-1,requestSequence=-1;

        // A language-aware text-length heuristic, never used as the measured context total.
        internal static double Estimate(string s) {
            if (string.IsNullOrEmpty(s)) return 0;
            double units = 0; foreach (char c in s) {
                if (c < 128) units += .25;
                else if (c >= 0x2e80 && c <= 0xd7ff || c >= 0xf900 && c <= 0xfaff) units += 1.15;
                else units += .65;
            }
            return Math.Ceiling(units);
        }
        void Add(int group, double size, string key,int index=0,string tool=null) {
            if (size <= 0) return;
            counts[group] += size;
            var e = new Entry {Group=group, Size=size, Key=key,Index=index,Tool=tool};
            entries.Add(e);
            var extra = entries.Where(x=>x.Group==group).OrderByDescending(x=>x.Size).Skip(3).ToList();
            foreach(var x in extra) entries.Remove(x);
        }
        void Item(Data p) {
            string kind = Json.Str(p,"type"), call = Json.Str(p,"call_id"), name=Json.Str(p,"name");
            ordinal++;
            if (kind=="message") {
                string role=Json.Str(p,"role"); int i=role=="user"?0:role=="assistant"?1:role=="system"||role=="developer"?3:-1;
                if(i>=0) Add(i,Estimate(Json.Text(Json.Get(p,"content"))),Categories[i],ordinal);
            } else if(kind=="function_call" || kind=="custom_tool_call") {
                if (call.Length>0) calls[call]=name;
                Add(2,Estimate(Json.Str(p,"arguments")+Json.Str(p,"input")),"调用 {0}",ordinal,Short(name));
            } else if(kind=="function_call_output" || kind=="custom_tool_call_output") {
                if(name=="" && !calls.TryGetValue(call,out name)) name="";
                calls.Remove(call);
                Add(2,Estimate(Json.Text(Json.Get(p,"output"))),"返回 {0}",ordinal,Short(name));
            } else if(kind=="compaction" || kind=="compaction_summary") {
                Add(4,Estimate(Json.Str(p,"summary")),"压缩摘要",ordinal);
            } else if(kind=="additional_tools") {
                var writer=new JavaScriptSerializer{MaxJsonLength=67108864,RecursionLimit=160};
                foreach(var definition in Json.Items(Json.Get(p,"tools")))
                    Add(2,Estimate(writer.Serialize(definition)),"工具定义 {0}",ordinal,Short(Json.Str(definition,"name")));
            }
        }
        static string Short(string s) { return string.IsNullOrEmpty(s)?"":s.Substring(0,Math.Min(32,s.Length)); }
        void ClearEstimates() {
            Array.Clear(counts,0,counts.Length); entries.Clear(); calls.Clear();
            requestParts=null;requestTop=null;
            Add(3,baseSize,"基础指令");
        }
        void StartTurn(string id) {
            if (id=="" || id==turn) return;
            requestParts=null;requestTop=null;
            turn=id; baseline=View.Ready ? View.Pct : double.NaN; View.Delta=double.NaN;
        }
        void Compact(Data p,DateTime timestamp,bool record) {
            // The persisted history and its UI notification can appear in either order.
            if (!compactPending || record && sawCompactionRecord) {
                compactAt=timestamp; compactBefore=View.Ready ? View.Pct : double.NaN;
                ClearEstimates(); sawCompactionRecord=false;
            }
            compactPending=true; View.WaitingAfterCompact=true; View.Compact="";
            if (!record) return;
            sawCompactionRecord=true;latestCompactTurn=turn;expectCompactNotice=true;
            var replacement=Json.Items(Json.Get(p,"replacement_history")).ToList();
            string summary=Json.Str(p,"message");
            foreach(var item in replacement) {
                string content=Json.Text(Json.Get(item,"content"));
                if(content.Length>0 && (content==summary || content.IndexOf("context checkpoint",StringComparison.OrdinalIgnoreCase)>=0 || content.IndexOf("another language model",StringComparison.OrdinalIgnoreCase)>=0))
                    Add(4,Estimate(content),"压缩摘要");
                else Item(item);
            }
            if(counts[4]==0 && summary.Length>0) Add(4,Estimate(summary),"压缩摘要");
        }
        void Limits(Data d, DateTime time) {
            if (d==null) return;
            string pool=Json.Str(d,"limit_id"); if(pool=="") pool="codex";
            var list=new List<Quota>();
            foreach(string field in new[]{"primary","secondary"}) {
                Data q=Json.Obj(d,field); double u=Json.Num(q,"used_percent"); if(u<0 || u>100) continue;
                long reset=(long)Json.Num(q,"resets_at",0);
                list.Add(new Quota {Pool=pool,Used=u,Minutes=Json.Num(q,"window_minutes"),Reset=reset>253402300799L ? 0 : reset,Seen=time});
            }
            pools[pool]=list; View.Quotas=pools.Values.SelectMany(x=>x).ToList();
        }
        double previousLimit=-1,previousUsage=-1;
        void Measure(Data info, DateTime timestamp) {
            Data last=Json.Obj(info,"last_token_usage"); double used=Json.Num(last,"total_tokens"), limit=Json.Num(info,"model_context_window");
            if(used<0 || limit<=0) return;
            double seq=Json.Num(Json.Obj(info,"total_token_usage"),"total_tokens");
            if(seq>=0 && seq==lastSequence && used==previousUsage && limit==previousLimit) return;
            lastSequence=seq;previousUsage=used;previousLimit=limit;
            if(View.Limit!=limit) baseline=double.NaN;
            View.Used=used;View.Limit=limit;View.Model=model;View.Measured=timestamp;View.WaitingAfterCompact=false;
            View.Delta=double.IsNaN(baseline)?double.NaN:View.Pct-baseline;
            bool sameRequest=requestParts!=null && requestUsed==used && (requestSequence<0 || seq<0 || requestSequence==seq);
            var parts=sameRequest?requestParts:counts;var ranked=sameRequest?requestTop:entries;
            double sum=parts.Sum();var factor=sum>0 ? Math.Min(1,used/sum) : 1;
            for(int i=0;i<5;i++) View.Parts[i]=parts[i]*factor;
            View.Parts[5]=Math.Max(0,used-View.Parts.Take(5).Sum());
            View.Top=ranked.Select(x=>new Entry{Key=x.Key,Tool=x.Tool,Index=x.Index,Group=x.Group,Size=x.Size*factor}).OrderByDescending(x=>x.Size).ToList();
            if(compactPending) {
                View.Compact=compactAt.ToLocalTime().ToString("HH:mm")+"  "+(double.IsNaN(compactBefore)?"—":compactBefore.ToString("0")+"%")+" → "+View.Pct.ToString("0")+"%";
                compactPending=false;sawCompactionRecord=false;
            }
        }
        internal void Accept(Data row) {
            Data p=Json.Obj(row,"payload"); if(p==null) return;
            string kind=Json.Str(row,"type"), type=Json.Str(p,"type");
            metrics.Accept(kind,type,p);View.Metrics=metrics.Value;
            DateTime time; if(!DateTime.TryParse(Json.Str(row,"timestamp"),CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out time)) time=DateTime.MinValue;
            if(kind=="session_meta") {
                baseSize=Estimate(Json.Str(Json.Obj(p,"base_instructions"),"text")); ClearEstimates();
            } else if(kind=="response_item") Item(p);
            else if(kind=="token_usage_record") {
                requestUsed=Json.Num(Json.Obj(p,"usage"),"total_tokens");
                requestSequence=Json.Num(Json.Obj(p,"thread_token_usage"),"total_tokens");
                requestParts=(double[])counts.Clone();requestTop=new List<Entry>(entries);
            }
            else if(kind=="compacted") Compact(p,time,true);
            else if(kind=="turn_context") {
                StartTurn(Json.Str(p,"turn_id")); string next=Json.Str(p,"model");
                if(next!="" && next!=model) {
                    if(model!="") {baseline=double.NaN;View.Limit=0;}
                    model=next;
                }
            } else if(kind=="event_msg") {
                if(type=="task_started") StartTurn(Json.Str(p,"turn_id"));
                else if(type=="token_count") { Limits(Json.Obj(p,"rate_limits"),time); Measure(Json.Obj(p,"info"),time); }
                else if(type=="context_compacted") {
                    if(expectCompactNotice && latestCompactTurn==turn) expectCompactNotice=false;
                    else Compact(p,time,false);
                }
                else if(type=="thread_rolled_back") { ClearEstimates(); View.Limit=0; baseline=double.NaN; }
            }
        }
    }
}
