using System;
using System.Collections.Generic;
using Data=System.Collections.Generic.Dictionary<string,object>;

namespace CodexCapsule {
    internal struct SessionMetrics {
        internal long? Input,Cached,Output,Total;
        internal int Turns,Steps,TtftCount;
        internal long TtftMs,StreamMs,StreamTokens;
        internal long? ModelMs,ToolMs;
        internal double? CachePercent {get{return Input>0 && Cached.HasValue?(double?) (100.0*Cached.Value/Input.Value):null;}}
        internal long? Uncached {get{return Input-Cached;}}
        internal double? Tps {get{return StreamMs>0?(double?) (1000.0*StreamTokens/StreamMs):null;}}
    }
    // Events can arrive out of order, and parallel calls can overlap.
    internal sealed class TimeRanges {
        struct Range {internal long Start,End;}
        readonly List<Range> spans=new List<Range>();
        internal long Total {get;private set;}
        internal void Include(long start,long end){
            int i=spans.Count;
            while(i>0 && spans[i-1].Start>end)i--;
            while(i>0 && spans[i-1].End>=start){
                Range old=spans[--i];spans.RemoveAt(i);Total-=old.End-old.Start;
                start=Math.Min(start,old.Start);end=Math.Max(end,old.End);
            }
            spans.Insert(i,new Range{Start=start,End=end});Total+=end-start;
        }
    }
    internal sealed class MetricsReader {
        internal SessionMetrics Value;
        readonly HashSet<string> turns=new HashSet<string>(),requests=new HashSet<string>(),firstTokens=new HashSet<string>(),messages=new HashSet<string>();
        readonly TimeRanges model=new TimeRanges(),tools=new TimeRanges();
        static readonly HashSet<string> toolTypes=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "CommandExecution","FileChange","McpToolCall","DynamicToolCall","CollabAgentToolCall","WebSearch","ImageView","ImageGeneration","Extension"};
        static long? Count(Data d,string name){double n=Json.Num(d,name);return n>=0?(long?)n:null;}
        void Tokens(Data totals){
            if(totals==null)return;
            var input=Count(totals,"input_tokens");var cached=Count(totals,"cached_input_tokens");
            Value.Input=input;Value.Cached=input<cached?null:cached;
            Value.Output=Count(totals,"output_tokens");Value.Total=Count(totals,"total_tokens")??(input+Value.Output);
        }
        internal void Accept(string kind,string type,Data p){
            string turn=Json.Str(p,"turn_id");
            if(kind=="turn_context" || kind=="token_usage_record" || (kind=="event_msg" && (type=="task_started" || type=="task_complete"))){
                if(turn!="" && turns.Add(turn))Value.Turns++;
            }
            if(kind=="token_usage_record"){
                string id=Json.Str(p,"response_id");if(id!="" && requests.Add(id))Value.Steps++;
                Tokens(Json.Obj(p,"thread_token_usage"));
            }
            if(kind!="event_msg")return;
            if(type=="token_count"){Tokens(Json.Obj(Json.Obj(p,"info"),"total_token_usage"));return;}
            if(type=="task_complete"){
                var delay=Count(p,"time_to_first_token_ms");
                if(turn!="" && delay.HasValue && firstTokens.Add(turn)){Value.TtftCount++;Value.TtftMs+=delay.Value;}
                return;
            }
            if(type!="item_completed")return;
            var item=Json.Obj(p,"item");string category=Json.Str(item,"type");
            long? start=Count(p,"started_at_ms"),end=Count(p,"completed_at_ms");
            if(!start.HasValue || !end.HasValue || end<start)return;
            if(category=="AgentMessage" || category=="Reasoning"){
                model.Include(start.Value,end.Value);Value.ModelMs=model.Total;
                long? tokens=Count(p,"content_token_count");string id=Json.Str(item,"id");
                if(category=="AgentMessage" && tokens>0 && end>start && id!="" && messages.Add(turn+"/"+id)){
                    Value.StreamTokens+=tokens.Value;Value.StreamMs+=end.Value-start.Value;
                }
            }else if(toolTypes.Contains(category)){
                tools.Include(start.Value,end.Value);Value.ToolMs=tools.Total;
            }
        }
    }
}
