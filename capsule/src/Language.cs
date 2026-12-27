using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexCapsule {
    internal static class Ui {
        static readonly Dictionary<string,string[]> strings=new Dictionary<string,string[]>();
        internal static readonly string[] Languages;
        internal static readonly string[] Names={"简体中文","English","繁體中文","日本語","한국어","Français","Deutsch","Español","Português"};
        static int column;
        internal static CultureInfo Culture=CultureInfo.GetCultureInfo("zh-CN");
        internal static string Language {get{return Languages[column];}}
        static Ui(){
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexCapsule.strings.tsv"),Encoding.UTF8)){
                Languages=reader.ReadLine().Split('\t');
                string line;while((line=reader.ReadLine())!=null){
                    if(line.Length==0)continue;
                    var cells=line.Split('\t');
                    if(cells.Length!=Languages.Length || cells.Any(string.IsNullOrEmpty))throw new InvalidDataException("Incomplete translation: "+cells[0]);
                    strings.Add(cells[0],cells);
                }
            }
        }
        internal static string Resolve(string tag){
            var parts=(tag??"").Replace('_','-').ToLowerInvariant().Split('-');
            if(parts[0]=="zh"){
                if(parts.Contains("hans"))return "zh-Hans";
                return parts.Any(x=>x=="hant" || x=="tw" || x=="hk" || x=="mo")?"zh-Hant":"zh-Hans";
            }
            return Languages.Contains(parts[0])?parts[0]:"en";
        }
        internal static void Use(string tag){
            string key=Resolve(tag);
            column=Array.IndexOf(Languages,key);
            string regional=(tag??"").Replace('_','-');
            if(!regional.Split('-')[0].Equals(key.Split('-')[0],StringComparison.OrdinalIgnoreCase))regional=key;
            try {Culture=CultureInfo.GetCultureInfo(regional);}
            catch(CultureNotFoundException){Culture=CultureInfo.GetCultureInfo(key);}
        }
        internal static string T(string key,params object[] args){
            string text=strings[key][column];
            return args.Length==0?text:string.Format(Culture,text,args);
        }
        internal static string Stamp(DateTime utc,bool seconds){
            return utc.ToLocalTime().ToString(seconds?"G":"g",Culture);
        }
    }

    internal sealed class LanguageSettings {
        internal const string Follow="auto";
        readonly string config,preference;
        string hostTag=""; long size=-2;DateTime stamp;
        internal string Mode{get;private set;}
        internal string EffectiveTag{get;private set;}
        internal LanguageSettings(string codexHome,string preferences){
            config=Path.Combine(codexHome,"config.toml");preference=Path.Combine(preferences,"language.txt");Mode=Follow;
            try{
                if(File.Exists(preference)){string saved=File.ReadAllText(preference).Trim();if(Ui.Languages.Contains(saved))Mode=saved;}
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal void Select(string mode){
            if(mode!=Follow && !Ui.Languages.Contains(mode))return;
            Mode=mode;
            try {Directory.CreateDirectory(Path.GetDirectoryName(preference));File.WriteAllText(preference,mode);}
            catch(IOException){} catch(UnauthorizedAccessException){}
        }
        static readonly Regex table=new Regex(@"^\[\s*(?:desktop|""desktop""|'desktop')\s*\]$",RegexOptions.Compiled);
        static readonly Regex setting=new Regex(@"^(?:(?<dotted>desktop)\s*\.\s*)?(?:localeOverride|""localeOverride""|'localeOverride')\s*=\s*(?<q>[""'])(?<tag>[a-zA-Z0-9_-]*)\k<q>\s*$",RegexOptions.Compiled);
        // Ignore comments and multiline string contents. Only the desktop locale key is consumed.
        internal static string ReadOverride(TextReader reader){
            string line;char block='\0';bool desktop=false,root=true;
            while((line=reader.ReadLine())!=null){
                var code=new StringBuilder();char quote='\0';
                for(int i=0;i<line.Length;i++){
                    char c=line[i];bool triple=i+2<line.Length && line[i+1]==c && line[i+2]==c && (c=='"' || c=='\'');
                    if(block!='\0'){
                        if(block=='"' && c=='\\'){i++;continue;}
                        if(triple && c==block){block='\0';i+=2;}continue;
                    }
                    if(quote!='\0'){
                        code.Append(c);if(quote=='"' && c=='\\' && i+1<line.Length){code.Append(line[++i]);continue;}
                        if(c==quote)quote='\0';continue;
                    }
                    if(c=='#')break;
                    if(triple){block=c;i+=2;code.Append(' ');continue;}
                    if(c=='"' || c=='\'')quote=c;code.Append(c);
                }
                string s=code.ToString().Trim();
                if(s.StartsWith("[")){desktop=table.IsMatch(s);root=false;continue;}
                var m=setting.Match(s);
                if(m.Success && (m.Groups["dotted"].Success?root:desktop))return m.Groups["tag"].Value;
            }
            return "";
        }
        internal bool Refresh(string systemTag){
            try{
                var f=new FileInfo(config);long length=f.Exists?f.Length:-1;
                if(length!=size || f.LastWriteTimeUtc!=stamp){
                    string tag="";
                    if(f.Exists)using(var stream=new FileStream(config,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                        using(var r=new StreamReader(stream,Encoding.UTF8))tag=ReadOverride(r);
                    size=length;stamp=f.LastWriteTimeUtc;hostTag=tag;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            string tagToUse=Mode==Follow?hostTag:Mode;
            if(new[]{"","auto","system","default","system-default"}.Contains(tagToUse,StringComparer.OrdinalIgnoreCase))tagToUse=systemTag;
            if(tagToUse==EffectiveTag)return false;
            EffectiveTag=tagToUse;Ui.Use(tagToUse);return true;
        }
    }
}
