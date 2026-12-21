using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Wiggle {
// A result is a display-name query only. Never interpret it as a command or path.
public static class LaunchIntent {
    const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Han = @"[\u3400-\u9fff]";
    const string Verb = @"(?>打开|启动|开启|开)(?:一下)?";
    const string Qualifier = @"(?:一个|个)?(?:新的?|我的)?(?:系统默认的?|默认的?|上网用的|上网的)?";
    static readonly Regex Chinese = new Regex(
        @"\A(?:请|麻烦)?(?:你|您)?(?<ask>能不能|可不可以|可否|能否|能|可以)?(?:帮我|给我|帮忙)?" +
        @"(?:" + Verb + " *" + Qualifier + @" *(?<name>.+?)|把 *" + Qualifier + @" *(?<name>.+?) *" + Verb + ")" +
        @" *(?:吧|(?<ask>好吗|可以吗|行吗|吗))?[。.!！]?(?<question>[?？])?\z");
    static readonly Regex English = new Regex(
        @"\A(?<ask>(?:can|could|would|will) you )?(?:please )?(?:open(?: up)?|launch|start) " +
        @"(?:(?:a|an|the|my) )?(?:(?:default|new) )?(?<name>.+?)(?: for me)?(?:,? please)?[.!]?(?<question>\?)?\z", IgnoreCase);

    // Only words and attached name punctuation. No paths, switches, quotes,
    // URLs, shell syntax, line breaks or invisible formatting characters.
    static readonly Regex Name = new Regex(@"\A[\p{L}\p{Nd}]+(?:\+{1,2}|#)?(?:[ -][\p{L}\p{Nd}]+(?:\+{1,2}|#)?)*\z");
    static readonly Regex OtherIntent = new Regex(
        @"不|别|勿|没|停|取消|算了|放弃|等一下|稍等|撤销|先等|等等|禁止|算啦|怎么|如何|是否|已经|了吗|了没|" +
        @"然后|接着|之后|再|同时|并|和|或者?|以及|顺便|接下来|打开|启动|开启|关闭|退出|切换|展开|输入|写入|填入|" +
        @"搜索|查找|点击|按下|选择|滚动|翻页|[上下]一?页|[向往][上下][翻滚]|菜单|选单|标签页|练习场|命令行|命令提示符|终端|脚本|参数|" +
        @"\A(?:的|了|开始|始|启\z)|(?:吧|吗|了|呢|一下|网页浏览)\z|.设置\z|" +
        @"(?<![a-z0-9])(?:no|not|never|dont|stop|cancel|abort|wait|and|or|then|also|after|before|without|with|using|" +
        @"open|launch|start|close|quit|click|scroll|type|search|menu|tab|url|https?|www|shell|cmd|powershell|pwsh|terminal|bash|sh)(?![a-z0-9])|" +
        @" settings\z|\A(?:一个|个|新|新的|默认|默认的|一下|应用|软件|程序|a|an|the|my|new|default|app|please|up)\z", IgnoreCase);

    static string Spaces(string s){
        s = Regex.Replace(s, @"[ \t　]+", " ").Trim(' ');
        return Regex.Replace(s, @"(?<=" + Han + ") (?=" + Han + ")", "");
    }

    public static string Parse(string raw){
        if(String.IsNullOrEmpty(raw) || raw.Length > 128)return null;
        string s = Spaces(raw);
        Match m = Chinese.Match(s);
        if(!m.Success)m = English.Match(s);
        if(!m.Success || (m.Groups["question"].Success && !m.Groups["ask"].Success))return null;
        string target = m.Groups["name"].Value.Trim(' ');
        if(!Name.IsMatch(target) || OtherIntent.IsMatch(Normalize(target)))return null;
        return target;
    }

    public static string Normalize(string name){
        if(String.IsNullOrEmpty(name))return "";
        string s = Regex.Replace(name, @"[！-～]", m => ((char)(m.Value[0] - 0xfee0)).ToString());
        return Spaces(s).ToLowerInvariant();
    }

    // Never fuse different words or match inside a Latin token. Han words
    // often have no spaces, so allow two or more characters within a label.
    static bool Boundary(string text, int pos){
        if(pos == 0 || pos == text.Length)return true;
        char a = text[pos-1], b = text[pos];
        return " -()[]".IndexOf(a) >= 0 || " -()[]".IndexOf(b) >= 0 ||
            (a >= '\u3400' && a <= '\u9fff') || (b >= '\u3400' && b <= '\u9fff');
    }

    public static int[] Resolve(string query, string[] displayNames){
        string key = Normalize(query);
        if(key.Length == 0 || displayNames == null)return new int[0];
        var exact = new List<int>();
        var possible = new List<int>();
        for(int i = 0; i < displayNames.Length; i++){
            string label = Normalize(displayNames[i]);
            if(label == key){exact.Add(i);continue;}
            if(key.Length < 2 || exact.Count != 0)continue;
            int pos = 0;
            while((pos = label.IndexOf(key, pos, StringComparison.Ordinal)) >= 0){
                if(Boundary(label, pos) && Boundary(label, pos + key.Length)){
                    possible.Add(i);break;
                }
                pos++;
            }
        }
        return (exact.Count > 0 ? exact : possible).ToArray();
    }
}
}
