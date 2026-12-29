// Noninteractive test. Compile against a desktop sky.cpp with local_pixels.
// The dense comparator has no access to the retained convolution maps.
#include <sky.cpp>
#include <chrono>
#include <cstdio>
#include <random>
#include <stdexcept>
namespace {
long long tensors=0,entries=0,wrong=0;
int badTensors=0;
float peak=0;
void require(bool ok){if(!ok)throw std::runtime_error("sparse invariant");}
void compare(const Vec& a,const Vec& b){
  require(a.size()==b.size()&&!a.empty());
  ++tensors;entries+=a.size();
  if(!std::memcmp(a.data(),b.data(),a.size()*sizeof(float)))return;
  ++badTensors;
  for(size_t j=0;j<a.size();j++){
    if(std::memcmp(&a[j],&b[j],sizeof(float)))++wrong;
    peak=std::max(peak,std::abs(a[j]-b[j]));
  }
}
template<int I,const Layer* B>
Map baseline(const Map& x){
#ifdef __APPLE__
  return conv<false,I,B>(x,B[I]);
#else
  return conv<I,B,false>(x,B[I]);
#endif
}
template<auto& B,size_t... I>
void verify(const Map& src,const local_pixels::Tower& observed,std::index_sequence<I...>){
  Map x=src;
  ((x=baseline<int(I),B>(x),compare(x.a,observed.layer[I].a)),...);
}
template<typename F>
double elapsed(F run){
  auto start=std::chrono::steady_clock::now();
  run();
  return std::chrono::duration<double,std::micro>(std::chrono::steady_clock::now()-start).count();
}
float percentile(Vec x,size_t q){
  std::sort(x.begin(),x.end());
  return x.at(((x.size()*q+99)/100)-1);
}
void exercise(){
  std::mt19937 gen(92051);
  Map frame{100,160,Vec(100*160*3)};
  auto modify=[&](int y,int x,int h,int w){
    for(int r=y;r<std::min(frame.h,y+h);r++)
      for(int c=x;c<std::min(frame.w,x+w);c++)
        frame.a[3*(r*frame.w+c)+gen()%3]=(gen()%256)/255.f;
  };
  auto memory=std::make_unique<local_pixels::Evidence>();
  auto seq=[](auto job){job(0);job(1);};
  Vec a[2],b[2],sparse,normal;
  int empty=0,full=0;
  for(int it=0;it<256;it++){
    switch(it%16){
      case 0:modify(0,0,100,160);++full;break;
      case 1:modify(0,0,1,1);break;
      case 2:modify(99,0,1,1);break;
      case 3:modify(99,159,1,1);break;
      case 4:modify(0,159,1,1);break;
      case 5:modify(50,75,1,30);break;
      case 6:modify(1,157,96,2);break;
      case 7:modify(1,1,3,3);modify(20,6,3,3);break;
      case 8:modify(32,0,41,159);break;
      case 9:modify(80,100,19,60);break;
      case 10:++empty;break;
      case 11:modify(0,0,3,1);modify(98,158,2,2);break;
      case 12:for(int j=0;j<4;++j)modify(80-j*22,j*37,5,3);break;
      case 13:for(int j=0;j<5;++j)modify(41,12+j*31,1,1);break;
      default:modify(gen()%100,gen()%160,1+gen()%6,1+gen()%9);break;
    }
    auto before=[&]{for(int j=0;j<2;j++)b[j]=read(frame,j!=0);};
    auto after=[&]{memory->compute(frame,a,seq);};
    if(it%2){normal.push_back(float(elapsed(before)));sparse.push_back(float(elapsed(after)));}
    else{sparse.push_back(float(elapsed(after)));normal.push_back(float(elapsed(before)));}
    compare(a[0],b[0]);compare(a[1],b[1]);
    verify<p::page>(frame,memory->pages[0],std::make_index_sequence<5>{});
    verify<p::check>(frame,memory->pages[1],std::make_index_sequence<5>{});
  }
  // A computation that fails after mutating a map may not publish it.
  try{
    modify(8,12,2,6);
    memory->compute(frame,a,[](auto work){work(0);throw std::runtime_error("intentional");});
    require(false);
  }catch(const std::runtime_error&){require(!memory->ready);}
  modify(96,137,1,2);
  memory->compute(frame,a,seq);
  for(int j=0;j<2;j++)compare(a[j],read(frame,j!=0));
  Bytes gray(W*H,200);
  std::array<int,9> center={0,S-1,(R-1)*S,S*R-1,S+1,6*S+5,7*S+4,33*S+180,155*S+240};
  for(int k=0;k<180;k++){
    int pos=center[(k/4)%9];
    int x=pos%S*4,y=pos/S*4;
    if(k%2==0)gray[y*W+x]^=127;
    compare(memory->glyph[k%2].get(gray,pos),glyphScores(gray,pos));
  }
  Map low{56,90,Vec(56*90*2)};
  for(int i=0;i<128;i++){
    if(i%5==0){
      for(int k=0;k<4;++k)low.a[gen()%low.a.size()]=float(gen()%100)/100.f;
    }
    if(i%2==0)low.a[gen()%low.a.size()]=float(gen()%20)/20.f;
    Map copy=low;
    auto ref=features<p::layout>(low);
    auto prior=resize(linear(ref.a,p::layoutOut),ref.h,ref.w,56,90);
    for(float& v:prior)v=std::clamp(v,-6.f,6.f);
    compare(memory->layout.get(std::move(copy)),resize(prior,56,90,R,S));
    verify<p::layout>(low,memory->layout.layers,std::make_index_sequence<5>{});
  }
  size_t bytes=memory->input.a.capacity()*4+sizeof(*memory);
  for(auto* part:{&memory->pages[0],&memory->pages[1],&memory->layout.layers}){
    auto& t=*part;
    for(auto& m:t.layer)bytes+=m.a.capacity()*4;
    bytes+=(t.columns.capacity()+t.values.capacity())*4;
  }
  bytes+=(memory->layout.input.a.capacity()+memory->layout.prior.capacity()+48*10)*4;
  std::printf("{\"frames\":256,\"full\":%d,\"repeats\":%d,\"failureRecovery\":1,"
              "\"glyph\":180,\"layout\":128,\"tensors\":%lld,\"elements\":%lld,"
              "\"mismatchedTensors\":%d,\"different\":%lld,\"maxAbs\":%.9g,"
              "\"approxBytes\":%zu,\"denseUs\":[%.3f,%.3f],\"sparseUs\":[%.3f,%.3f]}\n",
    full,empty,tensors,entries,badTensors,wrong,peak,bytes,percentile(normal,50),percentile(normal,95),
    percentile(sparse,50),percentile(sparse,95));
  require(!wrong&&!badTensors);
}
} // namespace
int main(){
  try{exercise();}catch(const std::exception& e){std::fprintf(stderr,"%s\n",e.what());return 1;}
  return 0;
}
