// Compare every BGRA byte and patch a bounded set of small regions. A wide
// change or an uncertain dependency triggers a full rebuild. Image equality
// never grants permission to execute an action.
namespace local_pixels {
struct DirtyFrame {
  static constexpr int span=H*W*4;
  static constexpr int stride=W*4;
  static constexpr int block=32;
  static_assert(W%block==0);
  Patches patches;
  bool clean()const{return patches.empty();}
  bool small()const{
#ifdef SW_VERIFY_DENSE
    return false;
#else
    if(clean()||patches.size()>256*144)return false;
    for(const auto& r:patches)
      if(r.x1-r.x0>256||r.y1-r.y0>144)return false;
    return true;
#endif
  }
  void full(){patches=Patches::dense(W,H);}
  bool meets(int x,int y,int w,int h)const{
    for(const auto& r:patches)
      if(x<r.x1&&x+w>r.x0&&y<r.y1&&y+h>r.y0)return true;
    return false;
  }
  // Coarse groups are safe supersets of all differing pixels.
  void segment(const uint8_t* a,const uint8_t* b,int start,int end){
    for(int y=start;y<end;y+=12){
      int last=std::min(end,y+12);
      if(!std::memcmp(a+y*stride,b+y*stride,(last-y)*stride))continue;
      for(int i=y;i<last;++i){
        const auto p=a+i*stride,q=b+i*stride;
        if(!std::memcmp(p,q,stride))continue;
        int lo=-1;
        for(int x=0;x<W;x+=block){
          bool diff=std::memcmp(p+4*x,q+4*x,block*4)!=0;
          if(diff&&lo<0)lo=x;
          if(lo>=0&&(!diff||x+block==W)){
            if(!patches.add({lo,i,x+(diff?block:0),i+1})||!small()){
              full();
              return;
            }
            lo=-1;
          }
        }
      }
    }
  }
  template<int parts,typename Together,typename Start>
  bool scan(const Bytes& raw,const uint8_t* input,Together workers,Start predict){
    if(raw.size()!=span){full();return true;}
    static_assert(H%parts==0);
    std::array<DirtyFrame,parts> sections{};
    workers([&](size_t i){
      if(i==0)predict();
      else sections[i-1].segment(raw.data(),input,int(i-1)*(H/parts),int(i)*(H/parts));
    });
    for(const auto& section:sections)
      for(const auto& b:section.patches)
        if(!patches.add(b)){full();return true;}
    return !clean();
  }
  void publish(Bytes& raw,const uint8_t* pixels)const{
    for(const auto& r:patches)for(int y=r.y0;y<r.y1;++y){
      int offset=y*stride+r.x0*4;
      std::memcpy(raw.data()+offset,pixels+offset,(r.x1-r.x0)*4);
    }
  }
  // Extract and score the identical 9x9 integer bins as the dense path.
  bool apply(const uint8_t* pixels,Bytes& plane,Map& reduced,bool continuation,int& delta)const{
    bool different=false;
    for(const auto& b:patches)different|=patch(b,pixels,plane,reduced,continuation,delta);
    return different;
  }
  static bool patch(Damage area,const uint8_t* pixels,Bytes& plane,Map& reduced,
                    bool continuation,int& delta){
    auto [left,top,right,bottom]=area;
    bool different=false;
    for(int y=top;y<bottom;y++)for(int j=y*W+left;j<y*W+right;j++){
      uint8_t value=pixels[4*j+1];
      int change=std::abs(int(value)-int(plane[j]));
      if(continuation)delta+=change>=36;
      different|=change!=0;
      plane[j]=value;
    }
    for(int i=top/9;i<=(bottom-1)/9;i++)
      for(int j=left/9;j<=(right-1)/9;j++){
        int sums[3]={};
        for(int y=0;y<9;y++)
          for(int x=0;x<9;x++){
            auto b=pixels+((i*9+y)*W+j*9+x)*4;
            for(int c=0;c<3;c++)sums[c]+=b[2-c];
          }
        for(int c=0;c<3;c++)
          reduced.a[(i*160+j)*3+c]=((sums[c]+40)/81)/255.f;
      }
    return different;
  }
};

// An image may pass through several non-locator actions before it is queried.
// Accumulate affected tile IDs until the corresponding features are refreshed.
struct TileChanges {
  std::array<bool,270> pending{};
  void note(const DirtyFrame& frame){
    if(!frame.small()){pending.fill(true);return;}
    for(int i=0;i<270;++i)
      if(frame.meets(i%18*80-20,i/18*60-20,120,100))pending[i]=true;
  }
  void reset(){pending.fill(false);}
};

// A locator tile covers the central 80x60 plus 20 pixels of halo. An
// unchanged, empty tile remains empty only after checking the new center
// with the same corner predicate. Nonempty tiles always go back to the CNN.
struct EmptyArea {
  int cells[48]={},n=0;
  void mark(const std::vector<int>& peaks,int count){
    n=count;std::copy_n(peaks.begin(),n,cells);
  }
  bool reuse(const DirtyFrame& r,const std::array<Tile,270>& tiles,
             const Bytes& plane,Bytes& cache,int id)const{
    if(id<0||plane.size()!=size_t(W*H)||cache.size()!=plane.size())return false;
    if(id<10){
      if(!n)return false;
      for(int k=0;k<n;k++){
        int pos=cells[k];
        if(r.meets((pos%S)*4-12,(pos/S)*4-12,24,24))return false;
      }
    }
    for(int i=0;i<270;i++){
      int x=i%18*80,y=i/18*60;
      if(!r.meets(x-20,y-20,120,100))continue;
      const auto& cell=tiles[i];
      if(!cell.data.empty()||cell.pixels.empty()||Tile::eligible(plane.data()+y*W+x,W))
        return false;
    }
    // Keep the source bytes for digit_guard current even if every
    // classifier input was empty. Never re-use an earlier guard decision.
    for(const auto& b:r.patches)for(int y=b.y0;y<b.y1;++y){
      int offset=y*W+b.x0;
      std::memcpy(cache.data()+offset,plane.data()+offset,b.x1-b.x0);
    }
    return true;
  }
};
}  // namespace local_pixels
