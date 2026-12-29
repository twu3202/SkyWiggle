// Windows offline differential. The reference is a separately compiled
// nonincremental engine using the same model, preprocessor, and flags.
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <sky.cpp>
#include "desktop_snapshot.h"
#include <chrono>
#include <cstdio>
#include <stdexcept>
#include <random>
namespace {
void require(bool check){if(!check)throw std::runtime_error("image differential failed");}
template<typename T>T symbol(HMODULE library,const char* name){
  T result=reinterpret_cast<T>(GetProcAddress(library,name));
  require(result!=nullptr);return result;
}
template<class F> double timed(F f){
  auto t=std::chrono::steady_clock::now();
  f();
  return std::chrono::duration<double,std::micro>(std::chrono::steady_clock::now()-t).count();
}
float q(Vec a,int p){
  std::sort(a.begin(),a.end());return a[(a.size()*p+99)/100-1];
}
void trial(){
  DWORD id=1;
  require(ProcessIdToSessionId(GetCurrentProcessId(),&id)&&id==0);
  wchar_t dir[MAX_PATH];
  DWORD len=GetModuleFileNameW(nullptr,dir,MAX_PATH);
  require(len>0&&len<MAX_PATH);
  const auto ref=std::filesystem::path(dir).parent_path()/L"original.dll";
  auto module=LoadLibraryExW(ref.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
  require(module!=nullptr);
#define SYM(f) symbol<decltype(&f)>(module,#f)
  auto denseStep=SYM(sw_step);
  auto check=SYM(sw_digit_supported);
  auto previous=SYM(sw_snapshot);
  auto retarget=SYM(sw_retarget);
  auto prior=SYM(sw_prepare_recent);
  void* control=SYM(sw_create)();
  void* candidate=sw_create();
  require(control&&candidate);
  std::mt19937 rng(12269804u);
  Bytes image(W*H*4,255),scratch;
  Vec base[6],update[6];
  int comparisons=0,wrong=0,actions=0,guards=0,badGuard=0,pixels=0,error=0;
  int first=-1,rawBoxes=0,elided=0,retargets=0,prepared=0,full=0;
  auto flip=[&](int x,int y,int ww,int hh,int channel,int value){
    for(int r=std::max(0,y);r<std::min(H,y+hh);r++)
      for(int c=std::max(0,x);c<std::min(W,x+ww);c++){
        if(channel<0)for(int j=0;j<3;j++)image[4*(r*W+c)+j]^=uint8_t(value);
        else image[4*(r*W+c)+channel]^=uint8_t(value);
      }
  };
  auto texture=[&](int left,int top){
    for(int j=0;j<24;j++)flip(left+int(rng()%180),top+int(rng()%90),
                                      1+int(rng()%23),1+int(rng()%45),-1,50+int(rng()%205));
  };
  texture(0,0);texture(612,298);texture(1211,740);
  for(int i=0;i<576;i++){
    int group=0;
    switch(i%24){
      case 0: texture(20+rng()%1160,30+rng()%726);group=4;break;
      case 1: flip(0,0,1,1,-1,219);break;
      case 2: flip(1439,899,1,1,-1,228);break;
      case 3: flip(728,648,1,2,3,255);group=1;break;
      case 4: flip(700,340,4,7,2,85);group=1;break;
      case 5: flip(710,331,8,18,-1,249);group=2;break;
      case 6: flip(703,330,64,41,-1,210);group=2;break;
      case 7: flip(517,691,6,14,1,176);break;
      case 8: flip(716,780,3,16,-1,255);break;
      case 9: flip(440,615,12,14,-1,255);break;
      case 10: flip(20,0,1,1,1,132);flip(1401,899,1,1,1,181);group=5;break;
      case 11: flip(631,447,16,3,1,217);break;
      case 12: flip(718,214,1,23,-1,132);break;
      case 13: flip(1343,828,21,56,-1,135);group=2;break;
      case 14: flip(309,448,19,16,-1,254);break;
      case 15: flip(95,54,1,1,0,242);group=1;break;
      case 16: flip(rng()%W,rng()%H,1+rng()%45,1+rng()%26,-1,rng()%255);break;
      case 17: flip(200+rng()%940,128+rng()%390,3,16,-1,255);break;
      case 18: group=3;break;
      case 19: flip(31,223,2,4,-1,97);flip(1280,223,3,5,-1,119);group=5;break;
      case 20: for(int j=0;j<4;++j)flip(90+j*400,76+201*j,17,19,-1,222);group=5;break;
      case 21: for(int j=0;j<5;++j)flip(j*310,452,5,2,-1,219);group=4;break;
      case 22: flip(80,224,32,1,-1,100);flip(240,224,3,4,-1,250);
               flip(70,225,177,1,-1,90);group=2;break; // coalescing during a lane merge
      default: flip(0,0,W,H,-1,12+rng()%176);group=4;++full;break;
    }
    uint32_t digits[]={U'点',U'击',uint32_t(U'0'+rng()%10),U'键'};
    uint32_t scroll[]={U'向',U'下',U'滚',U'动'};
    uint32_t menu[]={U'点',U'击',U'文',U'件'};
    auto goal=i%11==4?nullptr:i%11==3?scroll:i%11==7?menu:digits;
    auto old=sw_snapshot(candidate);
    if(i%3==1)scratch=image;
    const auto input=i%3==1?scratch.data():image.data();
    auto& e=*static_cast<Engine*>(candidate);
    local_pixels::DirtyFrame rect;
    if(i>0){
      rect.segment(e.raw.data(),input,0,H);
      rawBoxes+=rect.small();
      if(group==5)require(rect.small()&&rect.patches.count>=2);
      if(i%24==21)require(!rect.small());
    }
    SWAction a{},b{};
    auto score=[&]{
      ++comparisons;
      bool unequal=std::memcmp(&a,&b,sizeof(a))!=0;
      if(unequal&&first<0)first=i;
      wrong+=unequal;
      actions+=std::memcmp(&a,&b,8*sizeof(int))!=0;
      if(a.query>=0&&a.query<10)for(int k=0;k<10;k++){
        guards++;badGuard+=check(control,k)!=sw_digit_supported(candidate,k);
      }
    };
    auto before=[&]{require(!denseStep(control,input,image.size(),goal,goal?4:0,&a));};
    auto after=[&]{require(!sw_step(candidate,input,image.size(),goal,goal?4:0,&b));};
    double x,y;
    if(i%2==0){x=timed(before);y=timed(after);}
    else{y=timed(after);x=timed(before);}
    if(i>0){base[group].push_back(float(x));update[group].push_back(float(y));}
    score();
    elided+=rect.small()&&e.previousMatchesCache&&!b.tiles;
    require(sw_snapshot(candidate)&&old!=sw_snapshot(candidate));
    require(sw_retarget(candidate,old,digits,4,&b)<0);
    require(e.rawValid&&e.raw==image&&e.previous.size()==size_t(W*H));
    for(int loc=0;loc<W*H;loc++)error+=e.previous[loc]!=image[4*loc+1];
    pixels++;
    if(i%3!=1){
      if(i%5==0){
        int count=0;
        while(true){
          int z=sw_prepare_recent(candidate,sw_snapshot(candidate));
          require(z==prior(control,previous(control))&&z>=0);
          if(z==0)break;
          require(++count<=16);prepared++;
        }
      }
      require(!retarget(control,previous(control),digits,4,&a));
      require(!sw_retarget(candidate,sw_snapshot(candidate),digits,4,&b));
      retargets++;score();
    }
  }
  sw_destroy(candidate);SYM(sw_destroy)(control);FreeLibrary(module);
  std::printf("{\"session\":0,\"frames\":%d,\"rawBoxes\":%d,\"emptyOrCached\":%d,"
              "\"retargets\":%d,\"prepared\":%d,\"checks\":%d,\"different\":%d,"
              "\"differentActions\":%d,\"first\":%d,\"guards\":%d,\"differentGuards\":%d,"
              "\"differentGreen\":%d,\"timings_us\":[",pixels,rawBoxes,elided,retargets,prepared,
              comparisons,wrong,actions,first,guards,badGuard,error);
  const char* names[]={"local","red-blue-alpha","active","repeat","broad","separated"};
  for(int i=0;i<6;i++){
    std::printf("%s{\"mode\":\"%s\",\"n\":%d,\"dense\":[%.2f,%.2f],\"candidate\":[%.2f,%.2f]}",
      i?",":"",names[i],int(base[i].size()),q(base[i],50),q(base[i],95),q(update[i],50),q(update[i],95));
  }
  std::printf("]}\n");
  require(!wrong&&!badGuard&&!error&&prepared>0&&guards>0&&elided>0);
}
} // namespace
int main(){try{trial();}catch(const std::exception& ex){std::fprintf(stderr,"%s\n",ex.what());return 1;}return 0;}
