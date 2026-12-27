using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexCapsule {
    internal sealed class SessionFile {
        readonly string path;
        long position; MemoryStream pending=new MemoryStream(); bool oversized;
        Meter meter=new Meter();
        readonly string owner;
        RequestList requests=new RequestList();
        static readonly Regex header=new Regex(@"^\s*\{\s*""timestamp""\s*:\s*""[^""]*""\s*,\s*""type""\s*:\s*""([^""]+)""",RegexOptions.Compiled);
        static readonly Regex eventType=new Regex(@"""payload""\s*:\s*\{\s*""type""\s*:\s*""([^""]+)""",RegexOptions.Compiled);
        internal SessionFile(string path,string owner="") { this.path=path;this.owner=owner; }
        void Line() {
            if(oversized || pending.Length==0) return;
            byte[] buf=pending.GetBuffer();
            string prefix=Encoding.UTF8.GetString(buf,0,(int)Math.Min(pending.Length,512));
            var h=header.Match(prefix);
            if(h.Success) {
                string k=h.Groups[1].Value;
                if(k!="event_msg" && k!="turn_context" && k!="response_item" && k!="session_meta" && k!="compacted" && k!="token_usage_record") return;
                if(k=="event_msg") {
                    var e=eventType.Match(prefix); string t=e.Groups[1].Value;
                    if(e.Success && t!="task_started" && t!="task_complete" && t!="item_completed" && t!="token_count" && t!="context_compacted" && t!="thread_rolled_back") return;
                }
            }
            try {
                var row=Json.Parse(Encoding.UTF8.GetString(buf,0,(int)pending.Length));
                if(!requests.Accept(row,owner))return;
                meter.Accept(row);
            }
            catch(ArgumentException) {} catch(InvalidOperationException) {} catch(FormatException) {}
        }
        internal Snapshot Read() {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                if(f.Length<position) {position=0;meter=new Meter();requests=new RequestList();pending.SetLength(0);oversized=false;}
                f.Position=position; long end=Math.Min(f.Length,position+16L*1024*1024);
                byte[] chunk=new byte[65536];
                while(f.Position<end) {
                    int n=f.Read(chunk,0,(int)Math.Min(chunk.Length,end-f.Position)); if(n==0) break;
                    int off=0;
                    while(off<n) {
                        int nl=Array.IndexOf(chunk,(byte)10,off,n-off);
                        int len=(nl<0?n:nl)-off;
                        if(pending.Length+len>64L*1024*1024) oversized=true;
                        if(!oversized) pending.Write(chunk,off,len);
                        if(nl<0) break;
                        Line();
                        if(pending.Capacity>2*1024*1024) {pending.Dispose();pending=new MemoryStream();} else pending.SetLength(0);
                        oversized=false;off=nl+1;
                    }
                }
                position=f.Position;
                if(position<end || end<f.Length || requests.WrongOwner)return null;
                meter.View.Requests=requests.Freeze();
                return meter.View;
            }
        }
    }
    internal sealed class LocalStore {
        readonly string root; long indexSize=-1; DateTime indexTime;
        readonly Dictionary<string,string> names=new Dictionary<string,string>(StringComparer.Ordinal);
        string current="",activePath; SessionFile file; DateTime retry;
        internal LocalStore(string root) { this.root=root; }
        internal static string DefaultRoot {
            get {var custom=Environment.GetEnvironmentVariable("CODEX_HOME"); return string.IsNullOrWhiteSpace(custom) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex") : custom;}
        }
        void Index() {
            var info=new FileInfo(Path.Combine(root,"session_index.jsonl"));
            if(!info.Exists) {names.Clear();indexSize=-1;return;}
            if(info.Length==indexSize && info.LastWriteTimeUtc==indexTime) return;
            var byId=new Dictionary<string,string>();long size=info.Length;DateTime stamp=info.LastWriteTimeUtc;
            using(var f=new FileStream(info.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var r=new StreamReader(f,Encoding.UTF8)) {
                string line; while((line=r.ReadLine())!=null) {
                    try {
                        var d=Json.Parse(line);string id=Json.Str(d,"id"),title=Json.Str(d,"thread_name").Trim();Guid parsed;
                        if(Guid.TryParseExact(id,"D",out parsed)) byId[id]=title;
                    } catch(ArgumentException) {} catch(InvalidOperationException) {}
                }
            }
            names.Clear();
            foreach(var d in byId) {
                if(d.Value!="") names[d.Value]=names.ContainsKey(d.Value) ? "" : d.Key;
            }
            indexSize=size;indexTime=stamp;
        }
        internal string Resolve(string title) {
            Index();string id;return names.TryGetValue((title??"").Trim(),out id) ? id : "";
        }
        string Find(string id) {
            string dir=Path.Combine(root,"sessions"); if(!Directory.Exists(dir)) return null;
            var paths=Directory.EnumerateFiles(dir,"rollout-*-"+id+".jsonl",SearchOption.AllDirectories).Take(2).ToArray();
            return paths.Length==1?paths[0]:null;
        }
        internal Snapshot Read(string id) {
            if(id!=current) {current=id;activePath=null;file=null;retry=DateTime.MinValue;}
            if(string.IsNullOrEmpty(id)) return null;
            if(file==null && DateTime.UtcNow>=retry) {
                retry=DateTime.UtcNow.AddSeconds(5);activePath=Find(id);
                if(activePath!=null) file=new SessionFile(activePath,id);
            }
            if(file==null) return null;
            if(!File.Exists(activePath)) {file=null;return null;}
            return file.Read();
        }
    }
}
