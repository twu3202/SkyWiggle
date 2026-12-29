using System;
using System.Text.RegularExpressions;

namespace Wiggle {
// Narrow aliases for the existing parser. Do not infer a target, split
// clauses, or rewrite the editor text, draft guard key or application query.
internal static class EnglishCommand {
    const RegexOptions CI=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    static readonly Regex StopWords=new Regex(
        @"(?<![a-z0-9])(?:don['’]?t|do +not|not|no|never|stop|cancel|abort|wait|undo|instead|except|without|hold +on|pause|disable|avoid|skip)(?![a-z0-9])",CI);
    static readonly Regex Action=new Regex(
        @"\A(?:please +)?(?:scroll +(?<dir>down|up)|click +(?:(?<digit>[0-9])|#(?<region>[1-9]|[1-4][0-9])|""(?<label>[a-z0-9_-]{1,20})"")|type +""(?<value>[a-z0-9][a-z0-9 .!?_-]{0,127})"")\z",CI);
    static readonly Regex Sensitive=new Regex(
        @"delete|pay|buy|send|submit|reset|remove|install|save|transfer|confirm|accept|allow|password|sign.?in|logout|publish|checkout|shutdown|post|download|permission|format|approve|purchase|erase|run|exit|quit|discard",CI);

    // Only mask the payload of a single, strictly delimited ASCII type command
    // for the character classifier. Keep hard stops and risk checks on full text.
    public static string IntentText(string text){
        var m=Regex.Match(text,@"\A输入「([a-z0-9][a-z0-9 .!?_-]{0,127})」\z",CI);
        if(!m.Success)return text;
        var literal=m.Groups[1].Value;
        string compact=literal.Replace(" ","");
        Halt.Unless(!StopWords.IsMatch(literal)&&!Sensitive.IsMatch(literal)&&
            !StopWords.IsMatch(compact)&&!Sensitive.IsMatch(compact),"检测到否定、接管或敏感操作。");
        return "输入";
    }

    // null is a veto. Pass through non-English commands for existing checks.
    public static string Canonical(string raw){
        if(raw==null||raw.Length>140)return null;
        // The English aliases and vetoes require letters. A compact CJK or
        // numeric command cannot match them and has no whitespace to trim.
        bool compact=true;
        foreach(char ch in raw)
            if((ch<'0'||ch>'9') && (ch<'\u4e00'||ch>'\u9fff')){compact=false;break;}
        if(compact)return raw;
        if(StopWords.IsMatch(raw))return null;
        string text=raw.Trim(' ');
        var m=Action.Match(text);
        if(!m.Success){
            // Refuse malformed English verbs even when a quoted window name
            // or Chinese action later in the line could trigger the planner.
            if(Regex.IsMatch(raw,@"\A\s*(?=[a-z])[\s\S]*?(?<![a-z])(?:click|type|scroll)(?![a-z])",CI))return null;
            return text.Trim();
        }
        if(m.Groups["dir"].Success)return String.Equals(m.Groups["dir"].Value,"up",StringComparison.OrdinalIgnoreCase)?"向上滚动":"向下滚动";
        if(m.Groups["digit"].Success)return "点击"+m.Groups["digit"].Value+"键";
        if(m.Groups["region"].Success)return "点击编号"+m.Groups["region"].Value;
        if(m.Groups["label"].Success){
            string label=m.Groups["label"].Value;
            return Sensitive.IsMatch(label)?null:"点击文字"+label;
        }
        return "输入「"+m.Groups["value"].Value+"」";
    }
}
}
