// Opaque BGRA only. Coordinates refer to pixel centers (same as Shot.ToDesktop).
#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <immintrin.h>

namespace {
constexpr int W=1440,H=900;
struct Axis { int a,b,f; };
Axis sample(int i,int src,int dst) {
    int64_t p=(int64_t(i)*2+1)*src*128/dst-128;
    p=std::clamp<int64_t>(p,0,int64_t(src-1)*256);
    int a=int(p>>8);
    return {a,std::min(a+1,src-1),int(p&255)};
}
inline __m128i load(const uint32_t *p) {
    return _mm_cvtepu8_epi16(_mm_cvtsi32_si128(*p));
}
// Each lane is an unsigned byte before interpolation. 255*256+128 fits.
inline __m128i mix(__m128i a,__m128i b,__m128i t) {
    auto v=_mm_add_epi16(_mm_slli_epi16(a,8),_mm_mullo_epi16(_mm_sub_epi16(b,a),t));
    return _mm_srli_epi16(_mm_add_epi16(v,_mm_set1_epi16(128)),8);
}
}
extern "C" int sw_resize(const uint8_t *src,int width,int height,int stride,
                         uint32_t *out,size_t cap,int w,int h) {
    if(!src || !out || cap!=W*H*4 || w<1 || w>W || h<1 || h>H ||
       width<1 || width>32768 || height<1 || height>32768 ||
       (stride%4) || (stride>-width*4 && stride<width*4))return -1;
    Axis xmap[W];
    for(int x=0;x<w;++x)xmap[x]=sample(x,width,w);
    if(w!=W || h!=H)std::memset(out,255,cap);
    for(int y=0;y<h;++y){
        auto dst=out+((H-h)/2+y)*W+(W-w)/2;
        Axis q=sample(y,height,h);
        auto a=reinterpret_cast<const uint32_t *>(src+ptrdiff_t(q.a)*stride);
        auto b=reinterpret_cast<const uint32_t *>(src+ptrdiff_t(q.b)*stride);
        if(width==w && height==h){
            for(int x=0;x<w;++x)dst[x]=a[x]|0xff000000u;
            continue;
        }
        auto fy=_mm_set1_epi16(short(q.f));
        for(int x=0;x<w;++x){
            Axis p=xmap[x];
            auto fx=_mm_set1_epi16(short(p.f));
            auto top=mix(load(a+p.a),load(a+p.b),fx);
            auto bottom=mix(load(b+p.a),load(b+p.b),fx);
            auto v=mix(top,bottom,fy);
            dst[x]=_mm_cvtsi128_si32(_mm_packus_epi16(v,v))|0xff000000u;
        }
    }
    return 0;
}
