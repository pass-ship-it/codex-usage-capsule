using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace CodexCapsule {
    // Optional dashboard mode only. The standalone overlay never starts Node.
    internal static class Launcher {
        static string Node() {
            string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs","node.exe");
            if(File.Exists(installed))return installed;
            foreach(var dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){
                var candidate=dir.Trim().Trim('"');
                if(candidate.Length<3 || candidate[1]!=':' || candidate[2]!='\\')continue;
                var file=Path.Combine(candidate,"node.exe");
                if(File.Exists(file))return file;
            }
            throw new InvalidOperationException("需要 Node.js 22.12 或更高版本。");
        }
        internal static int Run(bool show) {
            try {
                string root=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".."));
                if(!File.Exists(Path.Combine(root,"bin","codex-usage-monitor.js")) || !File.Exists(Path.Combine(root,"app.js")))
                    throw new InvalidOperationException("未找到用量面板，请保留完整的插件目录。");
                int port;
                if(!int.TryParse(Environment.GetEnvironmentVariable("USAGE_PORT"),out port) || port<1 || port>65535)port=48731;
                string number=port.ToString(CultureInfo.InvariantCulture);
                var start=new ProcessStartInfo(Node(),"bin/codex-usage-monitor.js ensure --port "+number){
                    WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
                };
                start.EnvironmentVariables.Remove("CODEX_USAGE_MONITOR_DEMO");
                using(var child=Process.Start(start)){
                    if(!child.WaitForExit(10000) || child.ExitCode!=0)
                        throw new InvalidOperationException("用量服务启动失败，请检查本机端口 "+number+" 是否被占用。");
                }
                if(show)Process.Start(new ProcessStartInfo("http://127.0.0.1:"+number+"/"){UseShellExecute=true});
                return 0;
            }catch(Exception e){
                if(show)MessageBox.Show(e.Message,"Codex Usage Monitor",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return 1;
            }
        }
    }
}
