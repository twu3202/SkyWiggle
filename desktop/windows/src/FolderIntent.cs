using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Wiggle {
// One complete directory query. Root == null never implies the process's
// working directory. The caller must resolve every part before navigating.
public sealed class FolderIntent {
    public readonly string Root;
    public readonly string[] Parts;
    public readonly bool Manager;

    FolderIntent(string root, List<string> parts, bool manager){
        Root = root;
        Parts = parts.ToArray();
        Manager = manager;
    }

    const RegexOptions CI = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Han = @"[\u3400-\u9fff]";
    const string Verb = @"(?:打开|进入|进去|转到|前往|切换到|访问|开启)(?:一下)?";
    static readonly Regex Action = new Regex(
        @"\A(?:(?:请|麻烦)?(?:你|您)?(?:帮我|帮忙|给我)?(?:先)?(?:" + Verb + @"|启动)" +
        @" *|(?:please )?(?:open|go to|navigate to|enter|launch|start) (?:the )?)", CI);
    static readonly Regex Next = new Regex(
        @"(?: *[,，。] *(?:然后|接着|再|之后|(?:and )?then )?| *(?:然后|接着|再|之后)| (?:and )?then ) *(?=" +
        Verb + @"|(?:open|go to|navigate to|enter) )", CI);
    static readonly Regex Explorer = new Regex(
        @"\A(?:文件管理器|(?:文件)?资源管理器|(?:windows |file )?explorer|file manager)\z", CI);
    static readonly Regex Literal = new Regex(@"\A(?<drive>[A-Za-z]) *[:：] *\\(?<path>.*)\z");
    static readonly Regex Drive = new Regex(
        @"\A(?:(?:本地磁盘 *)?(?<drive>[a-z]) *盘(?:符)?(?: *" +
        @"(?>里[面边]?的?|下[面边]?的?|中的?|内的?|的) *(?<child>.+))?|" +
        @"(?:drive (?<drive>[a-z])|(?<drive>[a-z]) drive))\z", CI);
    static readonly Regex OnDrive = new Regex(
        @"\A(?<child>.+) (?:on|in) (?:the )?(?:drive (?<drive>[a-z])|(?<drive>[a-z]) drive)\z", CI);
    static readonly Regex Folder = new Regex(
        @"\A(?:(?<name>.+?) *(?:文件夹|目录)|(?<name>.+?) (?:folder|directory)|(?:folder|directory) (?<name>.+))\z", CI);
    // Deliberately narrower than Windows filenames. No extensions, quotes,
    // control characters, switches, shell operators, ADS or path separators.
    static readonly Regex Name = new Regex(@"\A[A-Za-z0-9_\u3400-\u9fff]+(?:[ -][A-Za-z0-9_\u3400-\u9fff]+)*\z");
    static readonly Regex Reserved = new Regex(
        @"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9]|的|里面|文件夹|目录|folder|directory)\z|[a-z] *盘|" +
        @"别|不|勿|没|取消|算了|放弃|撤销|停止|等等|稍等|禁止|怎么|如何|然后|接着|再|之后|并|和|或|同时|顺便|" +
        Verb + @"|启动|执行|运行|关闭|退出|删除|移除|新建|创建|复制|粘贴|移动|重命名|搜索|查找|输入|点击|按下|滚动|" +
        @"脚本|终端|命令|浏览器|计算器|记事本|画图|微信|资源管理器|文件管理器|(?:吧|好吗|吗|呢|算啦|了)\z|" +
        @"(?<![a-z0-9])(?:no|not|never|dont|stop|cancel|abort|wait|and|or|then|also|before|after|without|" +
        @"open|enter|navigate|launch|start|close|quit|run|execute|delete|remove|create|rename|move|copy|paste|" +
        @"type|click|search|scroll|cmd|shell|powershell|pwsh|terminal|bash|sh|explorer|browser|notepad|calculator|chrome|" +
        @"https?|www|url|exe|lnk|bat|vbs|ps1)(?![a-z0-9])", CI);

    static bool Add(List<string> parts, string name){
        if(name.Length > 255 || !Name.IsMatch(name) || Reserved.IsMatch(name))return false;
        parts.Add(name);
        return true;
    }

    public static FolderIntent Parse(string raw){
        if(String.IsNullOrEmpty(raw) || raw.Length > 512)return null;
        // ASR can insert spaces between words. In literal paths those same
        // spaces can distinguish directories, so leave the path untouched.
        int slash = raw.IndexOf('\\');
        string spoken = slash < 0 ? raw : raw.Substring(0,slash);
        string s = Regex.Replace(spoken, @"[ \t　]+", " ").Trim(' ');
        s = Regex.Replace(s, @"(?<=" + Han + ") (?=" + Han + ")", "");
        s = Regex.Replace(s, @"[Ａ-Ｚａ-ｚ](?= *[盘:：])", m => ((char)(m.Value[0] - 0xfee0)).ToString());
        if(slash >= 0)s += raw.Substring(slash);
        else {
            s = Regex.Replace(s, @" *[。！!]\z", "");
            s = Regex.Replace(s, @"(?: *吧|\.)\z", "");
        }

        bool manager = false;
        string root = null;
        var parts = new List<string>();
        foreach(string step in Next.Split(s)){
            Match action = Action.Match(step);
            if(!action.Success)return null;
            string target = step.Substring(action.Length);
            bool firstPath = root == null && parts.Count == 0;
            if(Explorer.IsMatch(target)){
                if(manager || !firstPath)return null;
                manager = true;
                continue;
            }
            if(Regex.IsMatch(action.Value, @"启动|launch|start", CI))return null;
            // A literal path has its own syntax. Never interpret a suffix
            // like " folder" as a spoken qualifier inside a literal path.
            Match literal = Literal.Match(target);
            if(literal.Success){
                if(!firstPath)return null;
                root = literal.Groups["drive"].Value.ToUpperInvariant() + @":\";
                string path = literal.Groups["path"].Value;
                if(path.Length == 0)continue;
                if(path.EndsWith("\\", StringComparison.Ordinal))path = path.Substring(0, path.Length-1);
                foreach(string part in path.Split('\\'))if(!Add(parts,part))return null;
                continue;
            }
            Match drive = Drive.Match(target);
            if(!drive.Success)drive = OnDrive.Match(target);
            if(drive.Success){
                if(!firstPath)return null;
                root = drive.Groups["drive"].Value.ToUpperInvariant() + @":\";
                if(!drive.Groups["child"].Success)continue;
                target = drive.Groups["child"].Value;
            }
            foreach(string child in Regex.Split(target, @" *(?:里[面边]?的|下[面边]?的|中的|内的) *")){
                Match folder = Folder.Match(child);
                if(!folder.Success && root == null && parts.Count == 0)return null;
                if(!Add(parts,folder.Success ? folder.Groups["name"].Value.Trim(' ') : child))return null;
            }
        }
        return new FolderIntent(root,parts,manager);
    }
}
}
