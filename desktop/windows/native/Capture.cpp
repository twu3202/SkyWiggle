#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <dwmapi.h>
#include <d3d11_4.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <memory>

namespace {
namespace cap = winrt::Windows::Graphics::Capture;
namespace dx = winrt::Windows::Graphics::DirectX;
using Size = winrt::Windows::Graphics::SizeInt32;
using Access = ::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess;
using Clock = std::chrono::steady_clock;
using winrt::check_hresult;
using winrt::com_ptr;

void require(bool ok, HRESULT error = E_FAIL) {
    if (!ok) winrt::throw_hresult(error);
}

struct Apartment {
    Apartment() { winrt::init_apartment(winrt::apartment_type::multi_threaded); }
    ~Apartment() { winrt::uninit_apartment(); }
};

// Only this signal can be retained by a callback racing with Close(). No
// callback retains a frame, calls into managed code or touches the D3D context.
struct Signal {
    winrt::handle ready{ CreateEventW(nullptr, FALSE, FALSE, nullptr) };
    std::atomic<bool> closed{ false };
    Signal() { if (!ready) winrt::throw_last_error(); }
    void notify() noexcept { SetEvent(ready.get()); }
};

struct Capture {
    Apartment apartment; // must outlive every COM member
    HWND window;
    DWORD pid, tid;
    int x, y, width, height;
    UINT dpi;
    RECT outer{};
    Size size{};
    D3D11_BOX crop{};
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11Texture2D> staging;
    cap::GraphicsCaptureItem item{nullptr};
    cap::Direct3D11CaptureFramePool pool{nullptr};
    cap::GraphicsCaptureSession session{nullptr};
    std::shared_ptr<Signal> signal = std::make_shared<Signal>();
    winrt::event_token arrived{}, closed{};

    Capture(HWND hwnd, DWORD process, DWORD thread, int left, int top, int w, int h)
        : window(hwnd), pid(process), tid(thread), x(left), y(top), width(w), height(h),
          dpi(GetDpiForWindow(hwnd)) {
        require(w>0 && h>0 && int64_t(w)*h<=20000000 && dpi!=0, E_INVALIDARG);
        outer = geometry();
    }

    RECT geometry() const {
        // DWM and WGC report physical pixels. Never guess a scale factor or
        // silently clip a client rectangle that does not fit the captured frame.
        require(GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext())
                == DPI_AWARENESS_PER_MONITOR_AWARE);
        RECT client{}, frame{};
        POINT start{}, end{width,height};
        DWORD process=0, cloaked=0;
        require(!signal->closed && pid && tid && pid!=GetCurrentProcessId() &&
            GetWindowThreadProcessId(window,&process)==tid && process==pid &&
            GetAncestor(window,GA_ROOT)==window && IsWindowVisible(window) &&
            IsWindowEnabled(window) && !IsIconic(window) && GetDpiForWindow(window)==dpi &&
            GetClientRect(window,&client) && client.left==0 && client.top==0 &&
            client.right==width && client.bottom==height &&
            ClientToScreen(window,&start) && ClientToScreen(window,&end) &&
            start.x==x && start.y==y && end.x==int64_t(x)+width && end.y==int64_t(y)+height);
        check_hresult(DwmGetWindowAttribute(window,DWMWA_CLOAKED,&cloaked,sizeof(cloaked)));
        check_hresult(DwmGetWindowAttribute(window,DWMWA_EXTENDED_FRAME_BOUNDS,&frame,sizeof(frame)));
        require(!cloaked && frame.left<=x && frame.top<=y &&
                frame.right>=end.x && frame.bottom>=end.y);
        return frame;
    }

    void verify() const {
        RECT current=geometry();
        require(EqualRect(&current,&outer)!=FALSE);
        check_hresult(device->GetDeviceRemovedReason());
    }

    void start() {
        require(cap::GraphicsCaptureSession::IsSupported(), E_NOTIMPL);
        auto factory=winrt::get_activation_factory<cap::GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
        check_hresult(factory->CreateForWindow(window,winrt::guid_of<cap::GraphicsCaptureItem>(),
                                             winrt::put_abi(item)));
        closed=item.Closed([s=signal](auto const&,auto const&) noexcept {
            s->closed=true;
            s->notify();
        });
        size=item.Size();
        require(size.Width==int64_t(outer.right)-outer.left && size.Height==int64_t(outer.bottom)-outer.top &&
                size.Width<=16384 && size.Height<=16384 && int64_t(size.Width)*size.Height<=26000000);
        const UINT left=UINT(x-outer.left), top=UINT(y-outer.top);
        crop={left,top,0,left+UINT(width),top+UINT(height),1};

        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,
            device.put(),nullptr,context.put()));
        context.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
        com_ptr<::IInspectable> wrapped;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(device.as<IDXGIDevice>().get(),wrapped.put()));
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=width; desc.Height=height; desc.ArraySize=desc.MipLevels=desc.SampleDesc.Count=1;
        desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.Usage=D3D11_USAGE_STAGING;
        desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        check_hresult(device->CreateTexture2D(&desc,nullptr,staging.put()));
        pool=cap::Direct3D11CaptureFramePool::CreateFreeThreaded(
            wrapped.as<dx::Direct3D11::IDirect3DDevice>(),dx::DirectXPixelFormat::B8G8R8A8UIntNormalized,2,size);
        arrived=pool.FrameArrived([s=signal](auto const&,auto const&) noexcept { s->notify(); });
        session=pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled(false);
        // Leave the system's capture border and permissions unchanged.
        verify();
        session.StartCapture();
    }

    ~Capture() noexcept {
        if (arrived.value) pool.FrameArrived(arrived);
        if (closed.value) item.Closed(closed);
        if (context) { context->ClearState(); context->Flush(); }
        // Drain any outstanding textures prior to shutting down the free-threaded pool.
        try {
            if (pool) for (int n=0;n<2;n++) {
                auto frame=pool.TryGetNextFrame();
                if (!frame) break;
                frame.Close();
            }
        } catch (...) {}
        try { if (session) session.Close(); } catch (...) {}
        try { if (pool) pool.Close(); } catch (...) {}
    }

    void stage(cap::Direct3D11CaptureFrame const& frame) {
        const Size content=frame.ContentSize();
        require(content.Width==size.Width && content.Height==size.Height);
        auto access=frame.Surface().as<Access>();
        com_ptr<ID3D11Texture2D> texture;
        check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        require(desc.Format==DXGI_FORMAT_B8G8R8A8_UNORM && desc.SampleDesc.Count==1 &&
                desc.Width==UINT(size.Width) && desc.Height==UINT(size.Height) &&
                crop.right<=desc.Width && crop.bottom<=desc.Height);
        context->CopySubresourceRegion(staging.get(),0,0,0,0,texture.get(),0,&crop);
        context->Flush();
    }

    void copyPixels(uint8_t* dst, int stride) {
        // A stalled driver must not leave us waiting indefinitely on Map.
        D3D11_MAPPED_SUBRESOURCE map{};
        const auto limit=Clock::now()+std::chrono::milliseconds(100);
        for (;;) {
            HRESULT hr=context->Map(staging.get(),0,D3D11_MAP_READ,D3D11_MAP_FLAG_DO_NOT_WAIT,&map);
            if (hr!=DXGI_ERROR_WAS_STILL_DRAWING) { check_hresult(hr); break; }
            require(Clock::now()<limit,DXGI_ERROR_WAS_STILL_DRAWING);
            SwitchToThread();
        }
        const bool valid=map.pData && map.RowPitch>=UINT(stride);
        if (valid) {
            auto src=static_cast<const uint8_t*>(map.pData);
            for (size_t row=0; row<size_t(height); ++row)
                std::memcpy(dst+row*stride,src+row*map.RowPitch,stride);
        }
        context->Unmap(staging.get(),0);
        require(valid);
    }

    HRESULT read(int timeout, uint8_t* dst, int stride, int capacity, int64_t* timestamp) {
        require(timeout>=0 && dst && timestamp && stride==width*4 &&
                capacity==int64_t(stride)*height,E_INVALIDARG);
        auto until=Clock::now()+std::chrono::milliseconds(timeout);
        verify();
        for (;;) {
            auto frame=pool.TryGetNextFrame();
            if (frame) {
                // Drain at most the second pool slot, even with a busy producer.
                auto next=pool.TryGetNextFrame();
                if (next) { frame.Close(); frame=std::move(next); }
                auto time=frame.SystemRelativeTime().count();
                stage(frame);
                frame.Close();
                copyPixels(dst,stride);
                verify();
                *timestamp=time;
                return S_OK;
            }
            require(!signal->closed);
            const auto left=std::chrono::ceil<std::chrono::milliseconds>(until-Clock::now()).count();
            if (left<=0) { verify(); return S_FALSE; }
            DWORD result=WaitForSingleObject(signal->ready.get(),DWORD(left));
            if (result==WAIT_TIMEOUT) { verify(); return S_FALSE; }
            require(result==WAIT_OBJECT_0);
        }
    }
};
}

extern "C" __declspec(dllexport) HRESULT __cdecl sky_open(HWND hwnd, DWORD pid, DWORD tid,
        int x,int y,int width,int height,Capture** out) noexcept {
    if (!hwnd || !out) return E_INVALIDARG;
    *out=nullptr;
    try {
        auto capture=std::make_unique<Capture>(hwnd,pid,tid,x,y,width,height);
        capture->start();
        *out=capture.release();
        return S_OK;
    } catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) HRESULT __cdecl sky_read(Capture* capture,int timeout,
        uint8_t* dst,int stride,int capacity,int64_t* timestamp) noexcept {
    if (!capture || !timestamp) return E_INVALIDARG;
    *timestamp=0;
    try { return capture->read(timeout,dst,stride,capacity,timestamp); }
    catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) void __cdecl sky_close(Capture* capture) noexcept {
    delete capture;
}
