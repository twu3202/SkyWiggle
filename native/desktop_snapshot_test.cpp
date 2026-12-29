// Link against the desktop model and run without OS input or capture.
#include "desktop_snapshot.h"
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <stdexcept>
#include <vector>

extern "C" int sw_digit_supported(const void *, int32_t);

static void invariant(bool ok, int line) {
  if (!ok) {
    std::fprintf(stderr,"snapshot invariant at line %d\n",line);
    throw std::runtime_error("snapshot invariant");
  }
}
#define require(test) invariant((test), __LINE__)
struct Instance {
  void *p = sw_create();
  ~Instance() { sw_destroy(p); }
  Instance() { require(p != nullptr); }
  Instance(const Instance &) = delete;
  Instance &operator=(const Instance &) = delete;
};

int main() {
  Instance first, second;
  std::vector<uint8_t> image(1440 * 900 * 4, 255);
  for (int y = 202; y < 460; y++)
    for (int x = 200; x < 480; x++)
      if ((x/11 + y/19)%2 == 1)
        std::memset(image.data() + (y*1440+x)*4, 32, 3);
  SWAction a{}, b{};
  uint32_t initial[] = {U'点',U'击',U'1',U'键'};
  require(!sw_snapshot(first.p) && !sw_snapshot(nullptr));
  require(sw_retarget(first.p,0,initial,4,&a) < 0);
  require(sw_prepare_recent(first.p,0) < 0);
  int pairs=0;
  auto equal=[&]() {
    require(std::memcmp(&a,&b,sizeof(a))==0);
    for(int q=0;q<10;++q)require(sw_digit_supported(first.p,q)==sw_digit_supported(second.p,q));
    ++pairs;
  };
  auto submit=[&](bool cont) {
    uint64_t old=sw_snapshot(first.p);
    auto send=[&](Instance& m,SWAction& answer){
      require(sw_step(m.p,image.data(),image.size(),cont?nullptr:initial,cont?0:4,&answer)==0);
    };
    send(first,a);send(second,b);
    equal();
    uint64_t ticket=sw_snapshot(first.p);
    require(ticket && ticket!=old && ticket!=sw_snapshot(second.p));
    require(sw_retarget(first.p,old,initial,4,&a)<0);
    require(sw_retarget(second.p,ticket,initial,4,&a)<0);
    require(sw_retarget(first.p,ticket,nullptr,0,&a)<0);
    require(sw_retarget(first.p,ticket,initial,45,&a)<0);
    require(sw_prepare_recent(second.p,ticket)<0);
    require(sw_prepare_recent(first.p,old)<0);
    return ticket;
  };
  for(int phase=0;phase<5;phase++){
    // One allocation reused across captures, including one-channel changes.
    image[image.size()-1-phase]^=0x7f;
    auto key=submit(phase!=0);
    int n=0,rc;
    while((rc=sw_prepare_recent(first.p,key))==1)require(++n<=16);
    require(rc==0 && n>0);
    for(int i=0;i<40;i++){
      // Exceed the size of the speculative cache, include a 44-scalar goal.
      uint32_t goal[44]={U'点',U'击',uint32_t(U'0'+i%10),U'键'};
      if(i>=12)goal[4]=uint32_t(i+0x4e00);
      size_t len=i<12?4:(i==39?44:5);
      require(sw_retarget(first.p,key,goal,len,&a)==0);
      require(sw_step(second.p,image.data(),image.size(),goal,len,&b)==0);
      equal();
      require(sw_snapshot(first.p)==key);
    }
    submit(true);
  }
  // A malformed replacement is a failed observation, not permission to
  // continue on the last accepted frame. The caller must start a fresh goal.
  auto prior = sw_snapshot(first.p);
  require(prior && sw_step(first.p,image.data(),image.size()-1,initial,4,&a)<0);
  require(!sw_snapshot(first.p));
  require(sw_retarget(first.p,prior,initial,4,&a)<0);
  require(sw_prepare_recent(first.p,prior)<0);
  for(int q=0;q<10;++q)require(!sw_digit_supported(first.p,q));
  require(sw_step(first.p,image.data(),image.size(),nullptr,0,&a)<0);
  // Both engines here start with empty image caches. A still-warm engine
  // would legitimately report fewer tiles even for the same prediction.
  Instance clean;
  require(sw_step(first.p,image.data(),image.size(),initial,4,&a)==0);
  require(sw_step(clean.p,image.data(),image.size(),initial,4,&b)==0);
  require(std::memcmp(&a,&b,sizeof(a))==0);
  for(int q=0;q<10;++q)require(sw_digit_supported(first.p,q)==sw_digit_supported(clean.p,q));
  require(sw_snapshot(first.p) && sw_snapshot(first.p)!=prior);
  std::printf("PASS %d raw, ticket and continuation pairs. Stale and foreign tickets rejected.\n",pairs);
}
