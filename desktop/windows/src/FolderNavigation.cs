using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
internal sealed class FolderChoice {
    public readonly string DirectoryPath;
    public readonly bool Suggested;
    public readonly long Created=Stopwatch.GetTimestamp();
    public FolderChoice(string value,bool suggest){DirectoryPath=value;Suggested=suggest;}
    public override string ToString(){return DirectoryPath??"文件资源管理器";}
}
internal static class FolderNavigation {
    // Only local, existing directory components are eligible. No command line,
    // UNC, file, reparse point, drive-relative path or process working directory.
    static bool Allowed(string value){
        try{
            var flags=File.GetAttributes(value);
            return (flags&(FileAttributes.Directory|FileAttributes.ReparsePoint))==FileAttributes.Directory;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    static void Check(string path){
        if(path==null)return;
        if(!Regex.IsMatch(path,@"\A[A-Za-z]:\\")||path.Length>=248||
           !String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))
            throw new Halt("请指定完整的本地文件夹路径。");
        string root=Path.GetPathRoot(path);
        if(new DriveInfo(root).DriveType!=DriveType.Fixed||!Allowed(root))
            throw new Halt("请指定存在的本地固定磁盘。");
        string at=root;
        if(path.Length==root.Length)return;
        foreach(string part in path.Substring(root.Length).Split('\\')){
            if(part==""||part.Contains(":")||part=="."||part==".."||part.EndsWith(".")||part.EndsWith(" "))
                throw new Halt("文件夹名称无效。");
            at=Path.Combine(at,part);
            if(!Allowed(at))throw new Halt("目录不存在、不可访问或是链接。请核对路径。");
        }
    }
    // One spelling edit (including adjacent transposition) or speech spacing.
    // This can produce choices only. It can never trigger an automatic open.
    static bool CloseName(string request,string name){
        if(request.Length<4||name.Length<3||!Regex.IsMatch(name,@"\A[\p{L}\p{Nd}_][\p{L}\p{Nd}_ -]*\z"))return false;
        string a=request.ToUpperInvariant(),b=name.ToUpperInvariant();
        if(a.Replace(" ","")==b.Replace(" ",""))return true;
        if(Math.Abs(a.Length-b.Length)>1)return false;
        int i=0;
        while(i<a.Length&&i<b.Length&&a[i]==b[i])i++;
        if(a.Length!=b.Length)return a.Length>b.Length?a.Remove(i,1)==b:b.Remove(i,1)==a;
        if(i==a.Length||a.Substring(i+1)==b.Substring(i+1))return true;
        return i+1<a.Length&&a[i]==b[i+1]&&a[i+1]==b[i]&&a.Substring(i+2)==b.Substring(i+2);
    }
    public static FolderChoice[] Resolve(FolderIntent plan,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(plan.Root==null){
            if(plan.Manager&&plan.Parts.Length==0)return new[]{new FolderChoice(null,false)};
            throw new Halt("请补充盘符，例如「打开 D 盘里的资料文件夹」。");
        }
        Check(plan.Root);
        string path=plan.Root;
        for(int i=0;i<plan.Parts.Length;i++){
            token.ThrowIfCancellationRequested();
            string part=plan.Parts[i],next=Path.Combine(path,part);
            if(Directory.Exists(next)){
                if(!Allowed(next))throw new Halt("无法直接打开链接或受限目录。");
                path=next;continue;
            }
            if(File.Exists(next))throw new Halt("目标是文件，只支持打开目录。");
            // Enumerate only the one parent whose component is missing.
            var suggestions=new List<FolderChoice>();
            int examined=0;
            foreach(var dir in new DirectoryInfo(path).EnumerateDirectories()){
                token.ThrowIfCancellationRequested();
                if(++examined>2048)break;
                if(!CloseName(part,dir.Name)||(dir.Attributes&(FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReparsePoint))!=0)continue;
                string candidate=dir.FullName;
                bool eligible=true;
                for(int j=i+1;j<plan.Parts.Length;j++){
                    if(!Allowed(candidate)){eligible=false;break;}
                    candidate=Path.Combine(candidate,plan.Parts[j]);
                }
                if(!eligible||!Allowed(candidate))continue;
                Check(candidate);
                suggestions.Add(new FolderChoice(candidate,true));
                if(suggestions.Count>=8)break;
            }
            if(suggestions.Count==0)throw new Halt("找不到文件夹「"+part+"」，请核对名称和盘符。");
            return suggestions.ToArray();
        }
        Check(path);
        return new[]{new FolderChoice(path,false)};
    }
    public static Task<string> Open(FolderChoice selected,CancellationToken token,Action dispatch){
        return AppCatalog.ShellThread<string>(()=>{
            token.ThrowIfCancellationRequested();
            string path=selected.DirectoryPath;
            if(selected.Suggested&&Stopwatch.GetTimestamp()-selected.Created>30L*Stopwatch.Frequency)
                throw new Halt("目录确认已过期，请重新提交。");
            Check(path);
            dispatch();
            token.ThrowIfCancellationRequested();
            if(!Environment.UserInteractive||Process.GetCurrentProcess().SessionId==0)
                throw new Halt("请在登录后的 Windows 桌面使用。");
            var watch=Stopwatch.StartNew();
            // Fold the navigation chain into one Windows folder-open request.
            // A bare manager request opens This PC, independent of display language.
            string dest=path??"shell:MyComputerFolder";
            using(Process.Start(new ProcessStartInfo(dest){UseShellExecute=true,Verb="open"})){}
            if(path==null)return "已请求打开文件资源管理器。";
            try{
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
                do{
                    token.ThrowIfCancellationRequested();
                    foreach(dynamic window in shell.Windows()){
                        try{
                            if(!Win.IsWindowVisible(new IntPtr((int)window.HWND)))continue;
                            string current=window.Document.Folder.Self.Path as string;
                            if(current!=null&&String.Equals(current.TrimEnd('\\'),path.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                                return "已打开 "+path;
                        }catch(Exception){}
                    }
                }while(watch.ElapsedMilliseconds<3000&&!token.WaitHandle.WaitOne(90));
            }catch(OperationCanceledException){throw;}
            catch(Exception){}
            return "已请求打开 "+path+"，未能确认窗口，请查看资源管理器。";
        });
    }
}
}
