// Inference on already authorized observation data. The value returned by
// this head is a proposal only, not a local execution or stop decision.
namespace choice {
constexpr int Done=23,Halt=28;
// A possible hold can defer an early proposal. This learned lexical signal
// reads only instruction tokens and has no access to the desktop.
inline float riskOf(unsigned piece){
  auto it=std::lower_bound(std::begin(riskIds),std::end(riskIds),piece);
  return it!=std::end(riskIds)&&*it==piece ? riskWeights[it-riskIds] : 0.f;
}
inline bool uncertainDone(const float* scores,int i){
  return i==Done && scores[i]<.99f;
}
struct Support {
  bool unknown=false,cue=false;
  bool certain()const{return !unknown&&!cue;}
  explicit Support(const int* ids){
    unsigned prev=4096;
    float risk=riskWeights[256];
#ifdef SW_LOCAL_BUDGET
    int unseen=0,length=0;
    bool last=false;
#endif
    for(int i=0;i<Text&&ids[i]!=0;i++){
      unsigned w=unsigned(ids[i]);
      if(w>=4096){unknown=true;cue=true;return;}
      bool missing=(observedCharacters[w>>3]&(1u<<(w&7)))==0;
#ifdef SW_LOCAL_BUDGET
      length++;
      if(missing){unseen++;if(last)unknown=true;}
      last=missing;
#else
      unknown|=missing;
#endif
      auto rare=[](unsigned piece){
        return std::binary_search(std::begin(cautiousPieces),std::end(cautiousPieces),piece);
      };
      if(rare(w)||rare((prev<<12)+w)){cue=true;break;}
      risk+=riskOf(w);
      risk+=riskOf((prev<<12)+w);
      prev=w;
    }
#ifdef SW_LOCAL_BUDGET
    if(SW_LOCAL_BUDGET*unseen>length)unknown=true;
    if(risk>=riskThreshold)cue=true;
#endif
  }
};
inline int winner(const float* p){return int(std::max_element(p,p+Classes)-p);}
inline bool early(const float* proposal,const float*,float* vote,const Support& support){
  int i=winner(proposal);
  if(support.cue ? i!=Halt : (support.unknown||uncertainDone(proposal,i)))return false;
  return merit(vote)>=threshold;
}
// Refine the decision using the second shared-block state, history context,
// ordinary and position-weighted token sums, screen evidence and original probabilities.
// All features are transient. The caller still owns every authorization.
inline void refine(const float* state,const float* x,const int* ids,float* logits){
  float input[128],mid[64];
  normalized(state,p::n3w,p::n3b,input);
  std::copy_n(x+D,D,input+D);
  std::copy_n(x+3*D,D,input+2*D);
  int n=0;
  while(n<Text&&ids[n])++n;
  pooled<true>(ids,n,input+3*D);
  input[96]=x[96];input[97]=x[97];
  std::copy_n(logits,Classes,input+98);
  for(int i=0;i<128;i++)
    input[i]=std::clamp((input[i]-tailMean[i])*tailInv[i],-6.f,6.f);
  project(input,tailWeights,tailHidden,128,64,mid);
  for(auto& h:mid)h=std::max(h,0.f);
  project(mid,tailOut,tailBias,64,Classes,logits);
  softmax(logits,Classes);
}
} // namespace choice
