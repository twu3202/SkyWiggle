// Per-engine image features only. The controller, target, screen ticket,
// candidate ranking and permission checks are evaluated on every new frame.
// Include after the desktop CNN, pooling and glyph functions.
namespace local_pixels {
struct Damage {
  int x0,y0,x1,y1;
  bool empty() const {return x0>=x1||y0>=y1;}
  int size() const {return empty()?0:(x1-x0)*(y1-y0);}
  Damage project(int stride,int halo,int width,int height)const{
    if(empty())return {0,0,0,0};
    // A cell changes only if its entire receptive field is not disjoint
    // from the damage. Convolution stride and padding are layer-specific.
    int left=(std::max(0,x0-halo)+stride-1)/stride;
    int top=(std::max(0,y0-halo)+stride-1)/stride;
    int right=std::min(width,(x1-1+halo)/stride+1);
    int bottom=std::min(height,(y1-1+halo)/stride+1);
    return {left,top,right,bottom};
  }
};


// Bound the work when a pointer moves, two carets blink or windows redraw
// at distant locations. Never drop a changed byte. Rectangles are half-open,
// disjoint, and may conservatively include unchanged pixels. Once the budget
// is exhausted the caller processes the entire frame.
struct Patches {
  std::array<Damage,4> box{};
  int count=0;
  const Damage* begin()const{return box.data();}
  const Damage* end()const{return begin()+count;}
  bool empty()const{return count==0;}
  int size()const{
    int pixels=0;
    for(const auto& r:*this)pixels+=r.size();
    return pixels;
  }
  bool add(Damage next){
    if(next.empty())return true;
    for(int i=0;i<count;) {
      const Damage& b=box[i];
      if(next.x1<b.x0 || b.x1<next.x0 || next.y1<b.y0 || b.y1<next.y0){
        ++i;
        continue;
      }
      if(next.x0>=b.x0 && next.y0>=b.y0 && next.x1<=b.x1 && next.y1<=b.y1)return true;
      next={std::min(next.x0,b.x0),std::min(next.y0,b.y0),
            std::max(next.x1,b.x1),std::max(next.y1,b.y1)};
      box[i]=box[--count];
      i=0; // the merged envelope can touch a previously disjoint patch
    }
    if(count==int(box.size()))return false;
    box[count++]=next;
    return true;
  }
  static Patches dense(int w,int h){
    Patches out;
    out.add({0,0,w,h});
    return out;
  }
  static Patches compare(const Map& previous,const Map& frame,int channels){
    if(previous.h!=frame.h||previous.w!=frame.w||previous.a.size()!=frame.a.size())
      return dense(frame.w,frame.h);
    Patches out;
    const int width=frame.w*channels;
    for(int y=0;y<frame.h;y++){
      const float* a=previous.a.data()+y*width;
      const float* b=frame.a.data()+y*width;
      if(!std::memcmp(a,b,width*sizeof(float)))continue;
      int start=-1;
      for(int x=0;x<frame.w;++x){
        bool diff=std::memcmp(a+x*channels,b+x*channels,channels*sizeof(float))!=0;
        if(diff&&start<0)start=x;
        if(start>=0&&(!diff||x+1==frame.w)){
          if(!out.add({start,y,x+int(diff),y+1}))return dense(frame.w,frame.h);
          start=-1;
        }
      }
    }
    return out;
  }
  Patches project(int stride,int halo,int width,int height)const{
    Patches out;
    for(const auto& b:*this){
      if(!out.add(b.project(stride,halo,width,height)))return dense(width,height);
    }
    return out;
  }
};

struct Tower {
  std::array<Map,5> layer{};
  Vec columns,values;
  void update(const Map& x,const Layer& op,Map& y,const Damage& region){
    // Keep the reference kernel's row group boundaries. The final partial
    // group still follows the same scalar tail. Apple uses full BLAS batches.
#ifdef __APPLE__
    constexpr int group=96;
#else
    constexpr int group=6;
#endif
    const int k=op.k,c=op.in,stride=op.stride,out=op.out,pad=k/2,dim=c*k*k;
    const int width=y.w,limit=y.w*y.h;
    if(columns.size()<size_t(96*dim))columns.resize(96*dim);
    int done=0;
    for(int line=region.y0;line<region.y1;line++){
      int first=(line*width+region.x0)/group*group;
      int end=std::min(limit,((line*width+region.x1+group-1)/group)*group);
      for(int base=std::max(done,first);base<end;base+=96){
        const int n=std::min(96,end-base);
        for(int i=0;i<n;i++){
          const int row=(base+i)/width*stride-pad,col=(base+i)%width*stride-pad;
          const int from=std::max(0,-col),stop=std::min(k,x.w-col);
          for(int r=0;r<k;r++){
            float* dest=columns.data()+(i*k+r)*k*c;
            if(row+r<0||row+r>=x.h){std::fill_n(dest,k*c,0.f);continue;}
            if(from>0)std::fill_n(dest,from*c,0.f);
            std::memcpy(dest+from*c,x.a.data()+((row+r)*x.w+col+from)*c,(stop-from)*c*sizeof(float));
            if(stop<k)std::fill_n(dest+stop*c,(k-stop)*c,0.f);
          }
        }
        values.resize(n*out);
        gemm(columns.data(),op.w,values.data(),n,dim,out);
        for(int i=0;i<n;i++)for(int c0=0;c0<out;c0++)values[i*out+c0]+=op.b[c0];
        silu(values);
        std::copy(values.begin(),values.end(),y.a.begin()+base*out);
        done=base+n;
      }
    }
  }
  template<int I,const Layer* Bank>
  const Map& step(const Map& x,Patches& region,bool fresh){
    const auto& op=Bank[I];
    const int w=(x.w+op.stride-1)/op.stride,h=(x.h+op.stride-1)/op.stride;
    region=region.project(op.stride,op.k/2,w,h);
    auto& y=layer[I];
    if(fresh||y.w!=w||y.h!=h||region.size()*2>w*h){
#ifdef __APPLE__
      y=conv<false,I,Bank>(x,op);
#else
      y=conv<I,Bank,false>(x,op,&columns);
#endif
    }else if(!region.empty()){
      // Complete every patch at this depth before consuming the next layer.
      for(const auto& patch:region)update(x,op,y,patch);
    }
    return y;
  }
  template<auto& Layers,size_t... I>
  const Map& apply(const Map& source,Patches region,bool fresh,std::index_sequence<I...>){
    static_assert(std::size(Layers)==5);
    const Map* current=&source;
    ((current=&step<int(I),Layers>(*current,region,fresh)),...);
    return *current;
  }
  Vec read(const Map& source,bool guard,Patches region,bool fresh){
    auto index=std::make_index_sequence<5>{};
    const auto& last=guard?apply<p::check>(source,region,fresh,index):
                           apply<p::page>(source,region,fresh,index);
    return pageDecision(last,guard);
  }
};

// The same input to the layout tower implies the same spatial prior.
// Peak selection and final digit decisions still use this frame's scores.
struct Layout {
  Map input{};
  Vec prior;
  Tower layers;
  bool ready=false;
  const Vec& get(Map&& reduced){
    bool fresh=!ready;
#ifdef SW_VERIFY_DENSE
    fresh=true;
#endif
    Patches changed=fresh?Patches::dense(reduced.w,reduced.h):Patches::compare(input,reduced,2);
    if(!changed.empty()){
      ready=false;
      const auto& state=layers.apply<p::layout>(reduced,changed,fresh,std::make_index_sequence<5>{});
      auto coarse=resize(linear(state.a,p::layoutOut),state.h,state.w,56,90);
      for(float& v:coarse)v=std::clamp(v,-6.f,6.f);
      auto next=resize(coarse,56,90,R,S);
      input=std::move(reduced);
      prior.swap(next);
      ready=true;
    }
    return prior;
  }
};

struct Glyph {
  std::array<uint8_t,576> bytes{};
  int last=-1;
  Vec evidence;
  const Vec& get(const Bytes& plane,int center){
    const int x=(center%S)*4-12,y=(center/S)*4-12;
    std::array<uint8_t,576> next;
    if(x>=0&&y>=0&&x+24<=W&&y+24<=H){
      for(int line=0;line<24;line++)
        std::memcpy(next.data()+24*line,plane.data()+(y+line)*W+x,24);
    }else{
      next.fill(255);
      int lo=std::max(0,-x),hi=std::min(24,W-x);
      for(int line=std::max(0,-y);line<std::min(24,H-y);line++)
        std::memcpy(next.data()+24*line+lo,plane.data()+((y+line)*W+x+lo),hi-lo);
    }
    if(evidence.empty()||std::memcmp(bytes.data(),next.data(),next.size())!=0){
      auto current=glyphScores(plane,center);
      evidence.swap(current);bytes=next;
    }
    last=center;
    return evidence;
  }
};
struct Evidence {
  Tower pages[2];
  Map input{};
  bool ready=false;
  Layout layout;
  std::array<Glyph,48> glyph;
  // Reorder only before starting workers. A shifted rank is not evidence
  // of equality. Glyph::get still verifies every byte at its new location.
  void align(const std::vector<int>& peaks,int n){
    for(int i=0;i<n;++i)if(peaks[i]!=glyph[i].last){
      for(int j=i+1;j<int(glyph.size());++j)if(peaks[i]==glyph[j].last){
        std::swap(glyph[i],glyph[j]);
        break;
      }
    }
  }
  // Invalidate before the first write. A failed stage forces a full rebuild
  // of both independent towers, even if the next bitmap is an exact repeat.
  template<typename Runner>
  void compute(const Map& image,Vec (&heads)[2],Runner together){
    bool fresh=!ready;
    ready=false;
#ifdef SW_VERIFY_DENSE
    fresh=true;
#endif
    Patches changed=fresh?Patches::dense(image.w,image.h):Patches::compare(input,image,3);
    together([&](size_t i){
      if(i<2)heads[i]=pages[i].read(image,i!=0,changed,fresh);
    });
    input=image;
    ready=true;
  }
};
} // namespace local_pixels
