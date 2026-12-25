using System;
using System.Linq;

namespace Wiggle {
// Pure parser checks, also run by --verify. No windows, audio or event input.
internal static class PlannerChecks {
    static readonly string[] Pair={"左","右"};
    static void CheckPair(string raw,string first,string second){
        var plan=Goals.Parse(EnglishCommand.Canonical(raw),Pair,-1);
        if(plan.Count!=2 || plan[0].Window!=0 || plan[1].Window!=1 ||
           plan[0].Literal!=first || plan[1].Literal!=second)
            throw new InvalidOperationException("Unexpected binding: "+raw);
    }
    static void Reject(string raw){
        var text=EnglishCommand.Canonical(raw);
        if(text==null)return;
        try{Goals.Parse(text,Pair,0);}
        catch(Halt){return;}
        throw new InvalidOperationException("Expected a stop: "+raw);
    }
    public static void Verify(){
        StopIntent.Verify();
        var chain=Goals.Parse("在《左》输入「红色」，然后在《右》输入蓝色，然后在《中》输入上一段",
            new[]{"左","中","右"},-1);
        if(chain.Count!=3||chain[1].Window!=2||chain[2].Window!=1||chain[2].Literal!="蓝色")
            throw new InvalidOperationException("Reference must bind to the preceding text");
        foreach(string a in new[]{"红色","「红色」"})
            foreach(string b in new[]{"蓝色","「蓝色」"})
                CheckPair("在《左》输入"+a+"，然后在《右》输入"+b,"红色","蓝色");
        CheckPair("在两个窗口输入「红色」","红色","红色");
        CheckPair("在《左》和《右》输入蓝色","蓝色","蓝色");
        CheckPair("在《左》输入红色，然后在《右》输入上一段","红色","红色");
        CheckPair("在《左》输入「红色」，然后在《右》同样输入蓝色","红色","蓝色");
        CheckPair("在《左》输入「红色」，然后在《右》输入同样的内容","红色","红色");
        foreach(string literal in new[]{"content","contact","notes","Notepad","October","context","hello","text"}){
            var raw="type \""+literal+"\"";
            var goal=Goals.Parse(EnglishCommand.Canonical(raw),new[]{"editor"},0).Single();
            if(goal.Role!="edit" || goal.Literal!=literal)
                throw new InvalidOperationException("Changed literal: "+literal);
        }
        foreach(string raw in new[]{"在《左》输入，然后在《右》输入「蓝色」",
            "在《左》输入「红色」，然后在《右》输入","在《左》输入上一段","在《左》输入「红色」，然后在《右》输入上一个",
            "在《左》输入「红色」，然后在《右》输入它","在《左》输入「红色」「蓝色」",
            "在《左》输入红色，然后不要在《右》输入蓝色","不要输入「content」",
            "别输入「notes」","输入「hello」改成「world」","type \"cancel\"",
            "type \"do not click\"","type \"delete\"","type \"password\"",
            "type \"send\"","type \"s e n d\"","type \"hello\" instead","type \"notes\" stop",
            "type \"hello\" then type \"contact\"","type \"no\"","type \"wait\""})
            Reject(raw);
        Console.WriteLine("PASS clause bindings, typed literals and command vetoes");
    }
}
}
