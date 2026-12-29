// Accumulate features for observed pieces of length one or two. The
// dictionary is learned from the fit split, with no application names,
// target coordinates or access to execution. Out-of-set pieces contribute
// only through the original 44-token transformer.
inline void accumulatePiece(unsigned int key,float* sum,float factor=1.f){
  const unsigned int* it=std::lower_bound(poolIds,poolIds+poolSize,key);
  if(it==poolIds+poolSize||*it!=key)return;
  const unsigned short* src=poolValues+(it-poolIds)*D;
#if defined(__AVX2__)
  for(int k=0;k<D;k+=8){
    auto q=_mm256_cvtph_ps(_mm_loadu_si128(reinterpret_cast<const __m128i*>(src+k)));
    _mm256_storeu_ps(sum+k,_mm256_add_ps(_mm256_loadu_ps(sum+k),_mm256_mul_ps(q,_mm256_set1_ps(factor))));
  }
#elif defined(__aarch64__) && defined(__APPLE__)
  for(int k=0;k<D;k+=4){
    auto q=vcvt_f32_f16(vreinterpret_f16_u16(vld1_u16(src+k)));
    vst1q_f32(sum+k,vmlaq_n_f32(vld1q_f32(sum+k),q,factor));
  }
#else
#error The visual policy requires native binary16 conversion
#endif
}
template<bool Ordered=false>
inline void pooled(const int* ids,int n,float* out){
  float extra[D]={};
  unsigned int prior=4096;
  for(int t=0;t<n;t++){
    unsigned int word=static_cast<unsigned int>(ids[t]);
    // Only the second readout needs the signed first moment. A later
    // mention gets the opposite sign to a symmetric earlier mention.
    float position=Ordered ? 2.f*t/std::max(1,n-1)-1.f : 1.f;
    accumulatePiece(word,extra,position);
    accumulatePiece((prior<<12)+word,extra,position);
    prior=word;
  }
  const float scale=1.f/std::sqrt(float(std::max(1,n)));
  for(int k=0;k<D;k++)out[k]=extra[k]*scale;
}
