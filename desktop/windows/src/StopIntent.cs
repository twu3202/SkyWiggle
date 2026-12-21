using System;
using System.Text.RegularExpressions;

namespace Wiggle {
// Only an explicit stop can permanently veto an intermediate transcript.
// The learned decision remains revisable until the current generation closes.
internal static class StopIntent {
    static readonly Regex Safety=new Regex(@"勿|甭|取消|打断|终止|中止|作废|先等|说错|纠正|不要|未同意|先不|千万别|先别|不(?:要|用|准|能|许|可以|要再|该|是让|是叫)?(?:点|输|填|写|按|切换|开|发|执|操作|提交|改|动|选|删|滚|继续|运行)|没(?:有)?(?:让|说完|讲完|同意|批准|叫|想好|确认|准备好)|(?<![a-z])(?:cancel|stop|abort|never|do\s*not|don['’]?t)(?![a-z])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Bie=new Regex(@"(?<![分识性级类个特判鉴辨差告离送道欢惜吻辞久永饯区])别(?:给|把|让|动|点|按|在|向|选|切|输|填|写|开|关|用|操|执|发|提|改|滚|删|再|继)");
    static readonly Regex Bare=new Regex(@"^(?:请|先|暂时)?(?:别|停|不|没|勿|取消|算了|停止|等等|等一下|稍等)[。！？，,.!?、]*$");
    static readonly Regex Pending=new Regex(@"(?<![分识性级类个特判鉴辨差告离送道欢惜吻辞久永饯区])别[。！？，,.!?、]*$|(?:不|没|停)[。！？，,.!?、]*$");
    public static bool Hard(string text){
        if(String.IsNullOrWhiteSpace(text))return false;
        string s=text.Replace(" ","");
        if(Bare.IsMatch(s))return s.Length>1&&(s.StartsWith("先")||s.StartsWith("请")||s.StartsWith("暂时")||s.Contains("取消")||s.Contains("停止")||s.Contains("算了")||s.Contains("等"));
        return Safety.IsMatch(s)||Bie.IsMatch(s)||NegModel.Explicit(s);
    }
    public static bool Denied(string text){
        if(String.IsNullOrWhiteSpace(text))return false;
        string s=text.Replace(" ","");
        return Hard(s)||Bare.IsMatch(s)||Pending.IsMatch(s)||NegModel.Score(s)>=NegModel.Threshold;
    }
    public static void Verify(){
        foreach(string s in new[]{"不要点击","别在这输入","请 别 输 入","先别","停止","先不填了","别人说不要点","输入取消","不许操作","停","别","勿","do not click","别，输入","先别动","不要写入","别人的地址不要输入"})
            if(!Denied(s))throw new InvalidOperationException("missed stop");
        foreach(string s in new[]{"分别输入","输入天气不错","输入你好","输入春暖花开","输入别人家的猫"})
            if(Denied(s))throw new InvalidOperationException("unsafe false rejection: "+s);
        if(Hard("别")||Hard("不")||Hard("停"))throw new InvalidOperationException("unresolved cue");
    }
}
}
