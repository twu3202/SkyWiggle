// Shared 45-token desktop controller. Compile inside the native inference
// namespace after the ordinary block and read functions. No OS or IO calls.
// Only the first output row is needed to decide whether to run another pass.
// Other first-pass rows remain independent until attention in the next pass.
namespace loop_core {
constexpr int Text=44, Rows=45, D=24, Q=72, Classes=30, Features=98;
#ifdef SW_LOOP_PROFILE
constexpr int Hidden=40, GateIn=48, GateHidden=12;
#else
#include "loop_parameters.inc"
#endif
// One and LegacyTwo probe the original classification head. The trained
// readouts and the learned gate are deployed together in Adaptive mode.
enum Mode { One=1, LegacyTwo=2, Shallow=3, Adaptive=4 };

inline void project(const float* input,const float* w,const float* b,
                    int k,int out,float* y,int offset=0){
  int c=offset;
#if defined(__AVX2__) && defined(__FMA__)
  for(;c+8<=out;c+=8){
    auto v=_mm256_setzero_ps();
    const float* p0=w+c;
    for(int i=0;i<k;++i)
      v=_mm256_fmadd_ps(_mm256_loadu_ps(p0+i*out),_mm256_broadcast_ss(input+i),v);
    _mm256_storeu_ps(y+c,_mm256_add_ps(v,_mm256_loadu_ps(b+c)));
  }
#elif defined(__aarch64__) && defined(__APPLE__)
  for(;c+4<=out;c+=4){
    auto v=vdupq_n_f32(0);
    const float* p0=w+c;
    for(int i=0;i<k;++i)v=vfmaq_n_f32(v,vld1q_f32(p0+i*out),input[i]);
    vst1q_f32(y+c,vaddq_f32(v,vld1q_f32(b+c)));
  }
#endif
  for(;c<out;++c){
    float sum=0;
    for(int i=0;i<k;++i)sum+=input[i]*w[i*out+c];
    y[c]=sum+b[c];
  }
}
inline void layer(const float* input,const Layer& op,float* y,int offset=0){
  project(input,op.w,op.b,op.in,op.out,y,offset);
}
inline void normalized(const float* x,const float* scale,const float* bias,float* v){
  float mu=0,variance=0;
  for(int i=0;i<D;++i)mu+=x[i];
  mu/=D;
  for(int i=0;i<D;++i){float q=x[i]-mu;variance+=q*q;}
  float inverse=1.f/std::sqrt(variance/D+1e-5f);
  for(int i=0;i<D;++i)v[i]=(x[i]-mu)*inverse*scale[i]+bias[i];
}
inline void embed(const float* x,float* qkv,int offset=0){
  float t[D];
  normalized(x,p::n1w,p::n1b,t);
  layer(t,p::qkv,qkv,offset);
}
inline void embedding(int id,float* out){
#ifdef SW_LOOP_HALF
  auto from=p::chars16+id*D;
#if defined(__AVX2__)
  for(int j=0;j<D;j+=8)
    _mm256_storeu_ps(out+j,_mm256_cvtph_ps(_mm_loadu_si128(reinterpret_cast<const __m128i*>(from+j))));
#elif defined(__aarch64__) && defined(__APPLE__)
  for(int j=0;j<D;j+=4)vst1q_f32(out+j,vcvt_f32_f16(vreinterpret_f16_u16(vld1_u16(from+j))));
#else
#error Half storage requires an audited half-to-float conversion
#endif
#else
  std::copy_n(p::chars+id*D,D,out);
#endif
}
// A padding token still has a different position at each index. Precompute
// all 44 Q/K/V rows separately, never drop them from the attention sum.
struct Padding {
  float bank[Text][Q];
  Padding(){
    float chars[D]={};
    embedding(0,chars);
    for(int t=0;t<Text;++t){
      float x[D];
      for(int c=0;c<D;++c)x[c]=chars[c]+p::pos[t*D+c];
      embed(x,bank[t]);
    }
  }
};
inline const Padding& padding(){static const Padding pad;return pad;}
inline float dot8(const float* a,const float* b){
#if defined(__AVX2__) && defined(__FMA__)
  auto prod=_mm256_mul_ps(_mm256_loadu_ps(a),_mm256_loadu_ps(b));
  auto four=_mm_add_ps(_mm256_castps256_ps128(prod),_mm256_extractf128_ps(prod,1));
  auto two=_mm_add_ps(four,_mm_movehl_ps(four,four));
  return _mm_cvtss_f32(_mm_add_ss(two,_mm_shuffle_ps(two,two,1)));
#elif defined(__aarch64__) && defined(__APPLE__)
  auto lo=vmulq_f32(vld1q_f32(a),vld1q_f32(b));
  return vaddvq_f32(vfmaq_f32(lo,vld1q_f32(a+4),vld1q_f32(b+4)));
#else
  float total=0;
  for(int k=0;k<8;++k)total+=a[k]*b[k];
  return total;
#endif
}
using Bank=float[Rows][Q];
inline void attend(const Bank& bank,int row,float* context){
  for(int h=0;h<D;h+=8){
    float a[Rows];
    const float* query=bank[row]+h;
    for(int j=0;j<Rows;++j)a[j]=dot8(query,bank[j]+D+h)*0.353553390593f;
    softmax(a,Rows);
#if defined(__AVX2__) && defined(__FMA__)
    auto sum=_mm256_setzero_ps();
    for(int j=0;j<Rows;++j)
      sum=_mm256_fmadd_ps(_mm256_loadu_ps(bank[j]+2*D+h),_mm256_broadcast_ss(a+j),sum);
    _mm256_storeu_ps(context+h,sum);
#elif defined(__aarch64__) && defined(__APPLE__)
    auto u=vdupq_n_f32(0),v=u;
    for(int j=0;j<Rows;++j){
      u=vfmaq_n_f32(u,vld1q_f32(bank[j]+2*D+h),a[j]);
      v=vfmaq_n_f32(v,vld1q_f32(bank[j]+2*D+h+4),a[j]);
    }
    vst1q_f32(context+h,u);vst1q_f32(context+h+4,v);
#else
    for(int i=0;i<8;++i){
      float z=0;
      for(int j=0;j<Rows;++j)z+=a[j]*bank[j][2*D+h+i];
      context[h+i]=z;
    }
#endif
  }
}
inline void residual(const float* x,const float* context,float* y){
  float v[D],z[D],hidden[48];
  layer(context,p::proj,v);
  for(int j=0;j<D;++j)y[j]=x[j]+v[j];
  normalized(y,p::n2w,p::n2b,z);
  layer(z,p::ff1,hidden);
  for(float& a:hidden)a*=.5f*(1+std::erf(a*.707106781187f));
  layer(hidden,p::ff2,v);
  for(int j=0;j<D;++j)y[j]+=v[j];
}
inline void readHead(const float* state,float* values){
  float v[D],mid[80];
  normalized(state,p::n3w,p::n3b,v);
  layer(v,p::head1,mid);
  for(float& x:mid)x/=1.f+std::exp(-x);
  layer(mid,p::head2,values);
  softmax(values,Classes);
}
inline void makeState(const int* history,int delta,float absence,float* state){
  float raw[72]={},small[56];
  for(int i=0;i<6;++i)std::copy_n(p::prev+(history?history[i]:0)*8,8,raw+i*8);
  raw[70]=std::min(1.f,delta*.01f);
  raw[71]=absence;
  layer(raw,p::context1,small);
  for(float& x:small)x/=1.f+std::exp(-x);
  layer(small,p::context2,state);
}
// Scratch belongs to one prediction. After the head reads row 0, the other
// outputs of that same pass need only be materialized on a deeper decision.
struct First {
  alignas(32) Bank bank;
  float hidden[Rows][D];
  float attended[D];
  float output[D];
  float avg[D];
  int length;
  void run(const float* state,const int* ids){
    std::copy_n(state,D,hidden[0]);
    embed(state,bank[0]);
    std::fill_n(avg,D,0.f);
    length=0;
    const auto& pad=padding();
    for(int i=0;i<Text;++i){
      float* word=hidden[i+1];
      embedding(ids[i],word);
      if(ids[i]){++length;for(int k=0;k<D;++k)avg[k]+=word[k];}
      for(int k=0;k<D;++k)word[k]+=p::pos[i*D+k];
      if(ids[i])embed(word,bank[i+1]);
      else std::copy_n(pad.bank[i],Q,bank[i+1]);
    }
    float scale=1.f/std::max(1,length);
    for(float& x:avg)x*=scale;
    attend(bank,0,attended);
    residual(state,attended,output);
  }
  void features(float delta,float absence,float* out)const{
    normalized(output,p::n3w,p::n3b,out);
    std::copy_n(hidden[0],D,out+D);
    std::copy_n(attended,D,out+2*D);
    std::copy_n(avg,D,out+3*D);
    out[96]=delta;out[97]=absence;
  }
  void finish(float* z)const{
    std::copy_n(output,D,z);
    for(int i=1;i<Rows;++i){
      float context[D];
      attend(bank,i,context);
      residual(hidden[i],context,z+i*D);
    }
  }
};
inline void second(const float* first,float* out){
  alignas(32) Bank next;
  embed(first,next[0]);
  // There is no consumer for the other 44 queries.
  for(int i=1;i<Rows;++i)embed(first+i*D,next[i],D);
  float context[D];
  attend(next,0,context);
  residual(first,context,out);
}

#ifndef SW_LOOP_PROFILE
inline void small(const float *x,float *logits,float *gate){
  float input[Features],mid[Hidden];
  for(int i=0;i<Features;++i)
    input[i]=std::min(6.f,std::max(-6.f,(x[i]-mean[i])*inv[i]));
  project(input,mat1,bias1,Features,Hidden,mid);
  for(int k=0;k<Hidden;++k)mid[k]=std::max(mid[k],0.f);
  project(mid,mat2,bias2,Hidden,Classes,logits);
  float high=-1e30f,runner=-1e30f;
  for(int i=0;i<Classes;++i){
    if(logits[i]>high){runner=high;high=logits[i];}
    else runner=std::max(runner,logits[i]);
  }
  softmax(logits,Classes);
  if(!gate)return;
  std::copy_n(mid,Hidden,gate);
  float top=0,secondBest=0,concentration=0;
  for(int i=0;i<Classes;++i){
    float p=logits[i];concentration+=p*p;
    if(p>top){secondBest=top;top=p;}else secondBest=std::max(secondBest,p);
  }
  gate[40]=top;gate[41]=secondBest;gate[42]=top-secondBest;
  gate[43]=concentration;gate[44]=high;gate[45]=high-runner;
  gate[46]=x[96];gate[47]=x[97];
}
inline float merit(float* v){
  for(int i=0;i<GateIn;++i)v[i]=std::min(6.f,std::max(-6.f,(v[i]-ctr[i])*invGate[i]));
  float mid[GateHidden],s=gateBias;
  project(v,gateW,gateB,GateIn,GateHidden,mid);
  for(int i=0;i<GateHidden;++i)s+=std::max(0.f,mid[i])*gateOut[i];
  return s;
}
#if defined(SW_CHECK_SUPPORT)
#include "loop_choice.inc"
#endif
struct Decision {
  unsigned depth=0;
  bool cached=false;
};
inline Vec predict(Mode mode,PromptMemory& memory,const int* ids,const int* history,
                   int delta,float absence,Decision& meta){
  meta={};
  Vec z(D);
  makeState(history,delta,absence,z.data());
  // Changes to either raw scalar invalidate the gate even if the projected
  // state rounded to the same bytes. Task identity remains separate.
  uint32_t code=0;
  std::memcpy(&code,&absence,sizeof(code));
  const uint64_t key=uint64_t(code)|(uint64_t(std::min(delta,100))<<32)|
                     (uint64_t(mode)<<48);
  Vec logits(Classes);
#ifdef SW_CHECK_SUPPORT
  // A cached entry contains either an early feature row or the complete
  // first-pass activations plus that row. No decision is replayed.
  const choice::Support coverage(ids);
#endif
  bool made=false;
  meta.cached=true;
  memory.first(z,ids,[&]{
    meta.cached=false;
    First first;
    first.run(z.data(),ids);
    if(mode==One){z.assign(first.output,first.output+D);return;}
    if(mode==Shallow||mode==Adaptive){
      float input[Features],vote[GateIn];
      first.features(std::min(1.f,delta*.01f),absence,input);
#ifdef SW_LOOP_POOL
      pooled(ids,first.length,input+72);
#endif
      small(input,logits.data(),mode==Adaptive?vote:nullptr);
#ifdef SW_CHECK_SUPPORT
      if(mode==Shallow||choice::early(logits.data(),input,vote,coverage)){
#else
      if(mode==Shallow||merit(vote)>=threshold){
#endif
        made=true;
        // Never cache action scores, locations, safety or user permission.
        z.assign(input,input+Features);
        return;
      }
#ifdef SW_CHECK_SUPPORT
      // Keep the normalized first pass inputs needed for late refinement.
      z.resize(Rows*D+Features);
      std::copy_n(input,Features,z.data()+Rows*D);
      first.finish(z.data());
      return;
#endif
    }
    z.resize(Rows*D);
    first.finish(z.data());
  },key);
  if(z.size()==D){
    meta.depth=1;
    readHead(z.data(),logits.data());
  }else if(z.size()==Features){
    meta.depth=1;
    if(!made)small(z.data(),logits.data(),nullptr);
  }else{
    meta.depth=2;
    float finalState[D];
    second(z.data(),finalState);
    readHead(finalState,logits.data());
#ifdef SW_CHECK_SUPPORT
    if(mode==Adaptive&&z.size()==Rows*D+Features){
      choice::refine(finalState,z.data()+Rows*D,ids,logits.data());
    }
#endif
  }
  return logits;
}
#endif
}  // namespace loop_core
