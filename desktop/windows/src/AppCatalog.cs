using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Wiggle {
// Launch targets are registered Windows applications. Never interpret a user
// string as a URI, command line, executable path or shell verb.
internal sealed class AppEntry {
    public readonly string Name,Identity,Executable,Association;
    public AppEntry(string name,string id,string exe=null,string association=null){
        Name=name;Identity=id;Executable=exe;Association=association;
    }
    public override string ToString(){return Association!=null?Name:Name+"   ·   "+Identity;}
}
internal static class AppCatalog {
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]
    static extern int AssocQueryStringW(uint flags,uint kind,string association,string verb,
                                        StringBuilder result,ref uint size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern int GetApplicationUserModelId(IntPtr process,ref uint length,StringBuilder id);

    static string Query(string id,uint type,uint flags){
        uint size=32768;
        var dst=new StringBuilder((int)size);
        return AssocQueryStringW(flags,type,id,"open",dst,ref size)==0?dst.ToString().Trim('"'):"";
    }
    static string Association(string query){
        // Role names refer to OS associations, not to specific products.
        switch(LaunchIntent.Normalize(query).ToLowerInvariant().Replace(" ","")){
        case "网页":case "浏览器":case "网页浏览器":case "网络浏览器":case "上网用的浏览器":
        case "上网的浏览器":case "browser":case "webbrowser":case "internetbrowser":case "webpage":return "https";
        case "邮件客户端":case "邮件应用":case "电子邮件":case "mailclient":return "mailto";
        case "文本编辑器":case "texteditor":return ".txt";
        case "pdf阅读器":case "pdfreader":return ".pdf";
        default:return null;
        }
    }
    static AppEntry Handler(string association){
        bool protocol=!association.StartsWith(".");
        string key=protocol?@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\":
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";
        string id=Registry.GetValue(@"HKEY_CURRENT_USER\"+key+association+@"\UserChoice","ProgId",null) as string;
        string path=String.IsNullOrEmpty(id)?"":Query(id,2,0x800);
        if(path=="")path=Query(association,2,protocol?0x1000u:0u);
        if(!IsExe(path))throw new Halt("没有找到可直接启动的默认应用，请在 Windows 中设置默认应用，或输入应用全名。");
        string label=Query(association,4,protocol?0x1000u:0u);
        if(String.IsNullOrWhiteSpace(label))label=Path.GetFileNameWithoutExtension(path);
        return new AppEntry(label,id,Path.GetFullPath(path),association);
    }
    static bool IsExe(string path){
        return !String.IsNullOrEmpty(path)&&path.Length>3&&path[1]==':'&&path[2]=='\\'&&
            path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&File.Exists(path);
    }
    internal static Task<T> ShellThread<T>(Func<T> work){
        var t=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(delegate(){
            try{t.TrySetResult(work());}catch(Exception e){t.TrySetException(e);}
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return t.Task;
    }
    static dynamic Folder(){
        var type=Type.GetTypeFromProgID("Shell.Application",true);
        dynamic shell=Activator.CreateInstance(type);
        dynamic folder=shell.NameSpace("shell:AppsFolder");
        if(folder==null)throw new Halt("Windows 应用目录不可用，请稍后重试。");
        return folder;
    }
    static AppEntry[] Index(){
        var entries=new List<AppEntry>();
        dynamic folder=Folder();
        foreach(dynamic item in folder.Items()){
            try{
                string name=item.Name,id=item.Path;
                if(!String.IsNullOrWhiteSpace(name)&&!String.IsNullOrWhiteSpace(id)&&
                   !System.Text.RegularExpressions.Regex.IsMatch(name,@"卸载|删除|重置|修复|安装程序|\b(uninstall|remove|reset|setup|installer)\b",
                       System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    entries.Add(new AppEntry(name,id));
            }catch(COMException){}
        }
        if(entries.Count==0)throw new Halt("Windows 应用目录为空，未启动。");
        return entries.ToArray();
    }
    static Task<AppEntry[]> cached;
    static long expiry;
    static Task<AppEntry[]> Read(bool refresh){
        if(refresh||cached==null||cached.IsFaulted||Stopwatch.GetTimestamp()>expiry){
            expiry=Stopwatch.GetTimestamp()+30L*Stopwatch.Frequency;
            cached=ShellThread(Index);
            cached.ContinueWith(t=>GC.KeepAlive(t.Exception),TaskContinuationOptions.OnlyOnFaulted);
        }
        return cached;
    }
    public static void Warm(){Read(false);}
    public static async Task<AppEntry[]> Lookup(string query,CancellationToken token){
        string association=Association(query);
        if(association!=null)return new[]{await ShellThread(()=>Handler(association))};
        for(int i=0;i<2;i++){
            var list=await Read(i!=0);
            token.ThrowIfCancellationRequested();
            var ids=LaunchIntent.Resolve(query,list.Select(c=>c.Name).ToArray());
            if(ids.Length>0)return ids.Select(n=>list[n]).ToArray();
        }
        return new AppEntry[0];
    }
    // Resolve the shell item afresh. A stale result cannot select a different
    // program by index or by a substring of its name.
    static dynamic Find(AppEntry app){
        dynamic folder=Folder();
        foreach(dynamic item in folder.Items()){
            if(String.Equals((string)item.Path,app.Identity,StringComparison.OrdinalIgnoreCase)&&
                String.Equals((string)item.Name,app.Name,StringComparison.Ordinal))return item;
        }
        throw new Halt("应用列表已变化，请重新提交。");
    }
    static string ProgramPath(dynamic item){
        try{
            string path=item.ExtendedProperty("System.Link.TargetParsingPath") as string;
            if(IsExe(path))return Path.GetFullPath(path);
        }catch(COMException){}
        return null;
    }
    static bool Belongs(Target t,string exe,string id){
        try{
            using(var process=Process.GetProcessById((int)t.PID)){
                if(exe!=null&&String.Equals(process.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))return true;
                if(!String.IsNullOrEmpty(id)){
                    uint n=1024;
                    var b=new StringBuilder((int)n);
                    if(GetApplicationUserModelId(process.Handle,ref n,b)==0&&b.ToString()==id)return true;
                }
            }
        }catch(Exception){}
        return false;
    }
    public static Task<string> Open(AppEntry entry,CancellationToken token,Action dispatch){
        return ShellThread(()=>{
            token.ThrowIfCancellationRequested();
            string path=entry.Executable;
            dynamic item=null;
            if(entry.Association!=null){
                var current=Handler(entry.Association);
                if(current.Identity!=entry.Identity||current.Executable!=path)
                    throw new Halt("默认应用已变化，请重新提交。");
            }else{
                item=Find(entry);
                path=ProgramPath(item);
            }
            var seen=Win.ListTargets().Select(w=>w.Handle).ToArray();
            var front=Win.GetForegroundWindow();
            token.ThrowIfCancellationRequested();
            dispatch();
            token.ThrowIfCancellationRequested();
            if(!Environment.UserInteractive||Process.GetCurrentProcess().SessionId==0)throw new Halt("需要登录桌面才能打开应用。");
            if(entry.Association!=null){
                // The sole optional payload is a constant local blank page.
                using(var launched=Process.Start(new ProcessStartInfo(path,entry.Association=="https"?"about:blank":""){
                    WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false
                })){
                    if(launched==null)throw new Halt("系统没有接受应用启动请求。");
                }
            }else item.InvokeVerb();
            const int deadline=8000;
            var timer=Stopwatch.StartNew();
            do{
                token.ThrowIfCancellationRequested();
                var fg=Win.GetForegroundWindow();
                var candidates=Win.ListTargets().ToArray();
                var window=candidates.FirstOrDefault(w=>
                    (!seen.Contains(w.Handle)||(w.Handle==fg&&fg!=front))&&Belongs(w,path,entry.Identity));
                if(window!=null){
                    return "已打开 "+entry.Name;
                }
            }while(timer.ElapsedMilliseconds<deadline&&!token.WaitHandle.WaitOne(80));
            token.ThrowIfCancellationRequested();
            return "已请求打开 "+entry.Name+"，未能确认窗口。请查看任务栏。";
        });
    }
}
}
