namespace Wiggle {
// Final permission for a non-transactional, automatic external write.
// No more waiting can turn a suspect inflection into a positive decision.
internal static class ExternalWrite {
    public static bool Permit(string draft,string reviewed,int silence,double prosody,bool guarded){
        if(!guarded && prosody>=0 && prosody<TurnProsody.Low)return false;
        // The GPU channel may veto, but cannot suppress a learned local retract.
        return ActionDecision.Predict(draft,reviewed,"",silence,true)!=2;
    }
    public static void Verify(){
        if(Permit("输入明天","输入明天",300,.25,false) ||
           !Permit("输入收到","输入收到",20,.91,false) ||
           Permit("输入收到","不要输入收到",85,.81,false))
            throw new System.InvalidOperationException("automatic write permission");
    }
}
}
