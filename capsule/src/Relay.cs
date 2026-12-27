using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Data=System.Collections.Generic.Dictionary<string,object>;

namespace CodexCapsule {
    // Published snapshots are never modified by the incremental file reader.
    internal sealed class RequestBatch {
        internal string Provider;
        internal string[] Ids;
        internal int Missing;
        internal bool Same(RequestBatch other){
            return ReferenceEquals(this,other) || (other!=null && Provider==other.Provider &&
                Missing==other.Missing && Ids.SequenceEqual(other.Ids));
        }
    }
    internal sealed class RequestList {
        readonly List<string> ids=new List<string>();
        readonly HashSet<string> known=new HashSet<string>();
        internal static readonly Regex Response=new Regex(@"\Aresp_[A-Za-z0-9_-]{1,160}\z");
        string provider;int missing;
        internal bool WrongOwner;
        RequestBatch snapshot;
        internal bool Accept(Data row,string owner){
            var kind=Json.Str(row,"type");var p=Json.Obj(row,"payload");
            if(kind=="session_meta"){
                if(provider!=null)return false; // child rollouts can replay the parent header
                var id=Json.Str(p,"id");if(id=="")id=Json.Str(p,"session_id");
                WrongOwner=owner!="" && id!=owner;
                provider=Json.Str(p,"model_provider");snapshot=null;
                return !WrongOwner;
            }
            if(kind!="token_usage_record")return true;
            string thread=Json.Str(p,"thread_id"),response=Json.Str(p,"response_id");
            if(owner!="" && thread!="" && thread!=owner)return false;
            if(!Response.IsMatch(response))missing++;
            else if(known.Add(response))ids.Add(response);
            else return false;
            snapshot=null;return true;
        }
        internal RequestBatch Freeze(){
            return snapshot??(snapshot=new RequestBatch{Provider=provider,Ids=ids.ToArray(),Missing=missing});
        }
    }
    internal sealed class Bill {
        internal string State;
        internal long Micros,ExtraMicros;
        internal int Matched,Total,Extra;
        internal DateTime At;
        internal bool HasValue {get{return Matched>0 && (State=="实扣" || State=="部分" || State=="上次");}}
        internal static string Dollars(long micros){
            if(micros>0 && micros<50)return "<$0.0001";
            return "$"+(micros/1000000m).ToString(micros>0 && micros<10000?"0.0000":"0.00",CultureInfo.InvariantCulture);
        }
        internal string Amount {get{return HasValue?Dollars(Micros):"—";}}
        static long Number(Data data,string field,long max){
            object value=Json.Get(data,field);
            if(!(value is int || value is long))throw new InvalidDataException();
            long n=Convert.ToInt64(value);
            if(n<0 || n>max)throw new InvalidDataException();
            return n;
        }
        internal static Bill From(Data result,RequestBatch batch){
            var bill=new Bill{At=DateTime.UtcNow,Total=batch.Ids.Length+batch.Missing};
            bill.Matched=(int)Number(result,"matched",batch.Ids.Length);
            bill.Micros=Number(result,"micros",9007199254740991L);
            if(bill.Matched==0 && bill.Micros!=0)throw new InvalidDataException();
            var extra=Json.Obj(result,"supplement");
            if(Json.Get(result,"supplement")!=null && extra==null)throw new InvalidDataException();
            if(extra!=null){
                int n=(int)Number(extra,"total",1000000);if(n==0)throw new InvalidDataException();
                bill.Total+=n;
                bill.Extra=(int)Number(extra,"matched",n);
                bill.ExtraMicros=Number(extra,"micros",9007199254740991L-bill.Micros);
                if(bill.Extra==0 && bill.ExtraMicros!=0)throw new InvalidDataException();
                bill.Matched+=bill.Extra;bill.Micros+=bill.ExtraMicros;
            }
            bill.State=bill.Matched==0?"暂不可用":bill.Matched==bill.Total?"实扣":"部分";
            return bill;
        }
    }

    // Standalone mode only. No listener, API key, model invocation or browser.
    // The exact same read-only query as the CLI is embedded at build time.
    internal sealed class Relay {
        readonly string args,provider,script;
        internal bool Enabled {get{return args!=null;}}
        internal Relay(){
            try {
                string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","data","relay.json");
                if(!File.Exists(file))return;
                var settings=Json.Parse(File.ReadAllText(file));
                provider=Json.Str(settings,"overlayProvider");
                string host=Json.Str(settings,"destination"),identity=Json.Str(settings,"identity"),hosts=Json.Str(settings,"knownHosts");
                if(provider=="" || !Regex.IsMatch(host,@"\A[A-Za-z_][A-Za-z0-9_-]*@[A-Za-z0-9][A-Za-z0-9.-]*\z"))return;
                foreach(var path in new[]{identity,hosts})
                    if(!Regex.IsMatch(path,@"\A[A-Za-z]:[\\/][^\s""'%]+\z") || !File.Exists(path))return;
                using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("monitor.relay")))
                    script=reader.ReadToEnd();
                args="-T -F NUL -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes "+
                    "-o UserKnownHostsFile="+hosts.Replace('\\','/')+" -o UpdateHostKeys=no -o ClearAllForwardings=yes "+
                    "-o ForwardAgent=no -o ConnectTimeout=6 -i "+identity+" "+host+" python3 -I -B -X utf8 -";
            }catch(Exception){args=null;}
        }
        internal bool Supports(RequestBatch batch){return Enabled && batch!=null && batch.Provider==provider;}
        internal Bill Query(string thread,RequestBatch batch){
            try{
                Guid id;
                if(!Supports(batch) || !Guid.TryParseExact(thread,"D",out id) || batch.Ids.Length<1 ||
                    batch.Ids.Length>10000 || batch.Ids.Any(s=>!RequestList.Response.IsMatch(s)))throw new InvalidDataException();
                // Both fields are restricted to ASCII ID alphabets above. No free-form input enters the script.
                string payload=new JavaScriptSerializer().Serialize(new {thread=id.ToString("D"),ids=batch.Ids});
                var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"OpenSSH","ssh.exe"),args){
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
                using(var child=Process.Start(start)){
                    child.BeginErrorReadLine();
                    var read=child.StandardOutput.ReadToEndAsync();
                    var write=Task.Run(()=>{using(var stream=child.StandardInput)stream.Write(script+"\nmain("+payload+")\n");});
                    if(!child.WaitForExit(15000)){
                        try{child.Kill();}catch(InvalidOperationException){}
                        throw new TimeoutException();
                    }
                    if(child.ExitCode!=0 || !write.Wait(1000) || !read.Wait(1000) || read.Result.Length>2048)throw new InvalidDataException();
                    return Bill.From(Json.Parse(read.Result),batch);
                }
            }catch(Exception){return new Bill{State="暂不可用"};}
        }
    }

    // Accessed only by the UI thread. One lookup in flight. Results are keyed
    // by both the thread and its exact request list, never by the window title.
    internal sealed class BillingCache {
        sealed class Entry {
            internal RequestBatch Batch;
            internal Bill Bill;
            internal DateTime Checked;
            internal int Retries;
        }
        readonly Dictionary<string,Entry> history=new Dictionary<string,Entry>();
        string pending;
        RequestBatch requested;
        DateTime started;
        internal bool Begin(string id,RequestBatch batch,DateTime now,bool force){
            if(pending!=null || batch==null || batch.Ids.Length==0 || id=="")return false;
            Entry e;
            if(!force && history.TryGetValue(id,out e)){
                bool same=e.Batch.Same(batch);
                if(same && (e.Bill.State=="实扣" || e.Retries>=2))return false;
                if((now-e.Checked).TotalSeconds<(same?30:15))return false;
            }
            if((now-started).TotalSeconds<3)return false;
            started=now;pending=id;requested=batch;return true;
        }
        internal void Complete(Bill bill,DateTime now){
            if(pending==null)return;
            Entry prior;
            int retries=history.TryGetValue(pending,out prior) && prior.Batch.Same(requested)?prior.Retries+1:0;
            if(history.Count>=12 && !history.ContainsKey(pending))history.Remove(history.OrderBy(p=>p.Value.Checked).First().Key);
            history[pending]=new Entry{Batch=requested,Bill=bill,Checked=now,Retries=retries};
            pending=null;requested=null;
        }
        internal Bill Display(string id,RequestBatch batch){
            if(batch==null || id=="")return new Bill{State="待结算"};
            if(batch.Ids.Length==0)return new Bill{State=batch.Missing>0?"暂不可用":"等待新请求"};
            Entry e;
            if(history.TryGetValue(id,out e)){
                if(e.Batch.Same(batch))return e.Bill;
                if(e.Bill.State=="实扣" && e.Batch.Ids.Length<batch.Ids.Length &&
                    batch.Ids.Take(e.Batch.Ids.Length).SequenceEqual(e.Batch.Ids))
                    return new Bill{State="上次",Micros=e.Bill.Micros,At=e.Bill.At,Matched=e.Bill.Matched,
                        Total=e.Bill.Total,Extra=e.Bill.Extra,ExtraMicros=e.Bill.ExtraMicros};
            }
            return new Bill{State="核对中"};
        }
    }
}
