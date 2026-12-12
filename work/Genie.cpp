#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_3.h>
#include <dcomp.h>
#include <dwmapi.h>
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <algorithm>
#include <cmath>
using Microsoft::WRL::ComPtr;
#define CHECK(call) do { HRESULT checked = (call); if (FAILED(checked)) return checked; } while (0)

struct Engine {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGIFactory2> factory;
    ComPtr<IDCompositionDevice> composition;
    ComPtr<ID3D11VertexShader> vertex;
    ComPtr<ID3D11PixelShader> pixel;
    ComPtr<ID3D11SamplerState> sampler;
    ComPtr<ID3D11Buffer> constants;

    HRESULT init(const char* shader, int length, D3D_DRIVER_TYPE driver) {
        D3D_FEATURE_LEVEL requested = D3D_FEATURE_LEVEL_11_0;
        CHECK(D3D11CreateDevice(nullptr,driver,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            &requested,1,D3D11_SDK_VERSION,&device,nullptr,&context));
        ComPtr<IDXGIDevice> dx;
        ComPtr<IDXGIAdapter> adapter;
        CHECK(device.As(&dx));
        CHECK(dx->GetAdapter(&adapter));
        CHECK(adapter->GetParent(IID_PPV_ARGS(&factory)));
        CHECK(DCompositionCreateDevice(dx.Get(),IID_PPV_ARGS(&composition)));
        ComPtr<ID3DBlob> vs,ps;
        CHECK(D3DCompile(shader,length,nullptr,nullptr,nullptr,"vertex","vs_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&vs,nullptr));
        CHECK(D3DCompile(shader,length,nullptr,nullptr,nullptr,"pixel","ps_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&ps,nullptr));
        CHECK(device->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,&vertex));
        CHECK(device->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,&pixel));
        D3D11_SAMPLER_DESC s = {};
        s.Filter=D3D11_FILTER_ANISOTROPIC; s.MaxAnisotropy=8;
        s.AddressU=s.AddressV=s.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;
        s.MaxLOD=D3D11_FLOAT32_MAX; s.ComparisonFunc=D3D11_COMPARISON_NEVER;
        CHECK(device->CreateSamplerState(&s,&sampler));
        D3D11_BUFFER_DESC b={};
        b.ByteWidth=32; b.BindFlags=D3D11_BIND_CONSTANT_BUFFER;
        return device->CreateBuffer(&b,nullptr,&constants);
    }
};
static Engine gpu;
static SRWLOCK gate=SRWLOCK_INIT;
struct Lock { Lock(){AcquireSRWLockExclusive(&gate);} ~Lock(){ReleaseSRWLockExclusive(&gate);} };
struct Host { HWND h=nullptr; ~Host(){if(h) DestroyWindow(h);} };
struct Event { HANDLE h=nullptr; ~Event(){if(h) CloseHandle(h);} };
struct Unbind { ~Unbind(){gpu.context->ClearState();gpu.context->Flush();} };
static LRESULT CALLBACK overlayProc(HWND h,UINT m,WPARAM w,LPARAM l) {
    if(m==WM_NCHITTEST)return HTTRANSPARENT;
    if(m==WM_MOUSEACTIVATE)return MA_NOACTIVATE;
    if(m==WM_ERASEBKGND)return 1;
    return DefWindowProcW(h,m,w,l);
}
extern "C" __declspec(dllexport) HRESULT WarmGenie(const char* shader,int length) {
    Lock lock;
    if(gpu.constants && SUCCEEDED(gpu.device->GetDeviceRemovedReason()))return S_OK;
    gpu=Engine{};
    WNDCLASSW wc={};
    wc.lpfnWndProc=overlayProc; wc.hInstance=GetModuleHandleW(nullptr); wc.lpszClassName=L"LumaGenieSurface";
    if(!RegisterClassW(&wc) && GetLastError()!=ERROR_CLASS_ALREADY_EXISTS)return HRESULT_FROM_WIN32(GetLastError());
    Engine next;
    HRESULT result=next.init(shader,length,D3D_DRIVER_TYPE_HARDWARE);
    if(FAILED(result)){
        next=Engine{};
        result=next.init(shader,length,D3D_DRIVER_TYPE_WARP);
    }
    if(SUCCEEDED(result))gpu=std::move(next);
    return result;
}
struct Metrics { int frames; float median,p95,worst; int refreshes,missed; };
typedef void (WINAPI *Notify)();
static double seconds() {
    static const double rate=[](){LARGE_INTEGER f;QueryPerformanceFrequency(&f);return double(f.QuadPart);}();
    LARGE_INTEGER now;QueryPerformanceCounter(&now);return now.QuadPart/rate;
}
extern "C" __declspec(dllexport) HRESULT DrawGenie(const BYTE* bgra,int width,int height,RECT src,POINT dock,
    volatile LONG* direction, Metrics* metrics, HWND app, Notify prepared, Notify expanded) {
    Lock lock;
    if(metrics)*metrics={};
    if(!gpu.constants || *direction==2)return S_FALSE;
    Unbind unbind;
    RECT area={std::min(src.left,dock.x-6)-1,std::min(src.top,dock.y-3)-1,
               std::max(src.right,dock.x+6)+1,std::max(src.bottom,dock.y+3)+1};
    const int w=area.right-area.left,h=area.bottom-area.top;
    Host host;
    host.h=CreateWindowExW(WS_EX_TOPMOST|WS_EX_TOOLWINDOW|WS_EX_TRANSPARENT|WS_EX_NOACTIVATE|WS_EX_NOREDIRECTIONBITMAP|WS_EX_LAYERED,
        L"LumaGenieSurface",*direction==1?L"Luma 窗口展开":L"Luma 窗口收拢",WS_POPUP,
        area.left,area.top,w,h,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    if(!host.h)return HRESULT_FROM_WIN32(GetLastError());
    // This window already renders the complete transition. The compositor
    // must present its first frame at full opacity before we minimize the app.
    const BOOL disableSystemTransition=TRUE;
    DwmSetWindowAttribute(host.h,DWMWA_TRANSITIONS_FORCEDISABLED,&disableSystemTransition,sizeof(disableSystemTransition));
    if(!SetLayeredWindowAttributes(host.h,0,255,LWA_ALPHA) && *direction==1)return E_FAIL;

    DXGI_SWAP_CHAIN_DESC1 desc={};
    desc.Width=w;desc.Height=h;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
    desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.BufferCount=2;desc.Scaling=DXGI_SCALING_STRETCH;
    desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;desc.AlphaMode=DXGI_ALPHA_MODE_PREMULTIPLIED;
    desc.Flags=DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
    ComPtr<IDXGISwapChain1> chain;
    if(FAILED(gpu.factory->CreateSwapChainForComposition(gpu.device.Get(),&desc,nullptr,&chain))){
        desc.Flags=0;
        CHECK(gpu.factory->CreateSwapChainForComposition(gpu.device.Get(),&desc,nullptr,&chain));
    }
    ComPtr<IDXGISwapChain2> paced;
    Event available;
    if(desc.Flags&&SUCCEEDED(chain.As(&paced))&&SUCCEEDED(paced->SetMaximumFrameLatency(1)))
        available.h=paced->GetFrameLatencyWaitableObject();
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> visual;
    CHECK(gpu.composition->CreateTargetForHwnd(host.h,TRUE,&target));
    CHECK(gpu.composition->CreateVisual(&visual));
    CHECK(visual->SetContent(chain.Get()));CHECK(target->SetRoot(visual.Get()));

    ComPtr<ID3D11Texture2D> back,texture;
    ComPtr<ID3D11RenderTargetView> out;
    ComPtr<ID3D11ShaderResourceView> input;
    CHECK(chain->GetBuffer(0,IID_PPV_ARGS(&back)));
    CHECK(gpu.device->CreateRenderTargetView(back.Get(),nullptr,&out));
    D3D11_TEXTURE2D_DESC image={};
    image.Width=width;image.Height=height;image.ArraySize=1;image.SampleDesc.Count=1;
    image.Format=DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
    image.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;image.MiscFlags=D3D11_RESOURCE_MISC_GENERATE_MIPS;
    CHECK(gpu.device->CreateTexture2D(&image,nullptr,&texture));
    CHECK(gpu.device->CreateShaderResourceView(texture.Get(),nullptr,&input));
    auto ctx=gpu.context.Get();
    ctx->UpdateSubresource(texture.Get(),0,nullptr,bgra,width*4,0);
    ctx->GenerateMips(input.Get());
    ctx->VSSetShader(gpu.vertex.Get(),nullptr,0);ctx->PSSetShader(gpu.pixel.Get(),nullptr,0);
    ctx->PSSetConstantBuffers(0,1,gpu.constants.GetAddressOf());
    ctx->PSSetShaderResources(0,1,input.GetAddressOf());ctx->PSSetSamplers(0,1,gpu.sampler.GetAddressOf());
    ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    D3D11_VIEWPORT viewport={0,0,float(w),float(h),0,1};ctx->RSSetViewports(1,&viewport);
    float data[8]={float(src.left-area.left),float(src.top-area.top),float(src.right-area.left),
        float(src.bottom-area.top),float(dock.x-area.left),float(dock.y-area.top),0,0};
    double phase=*direction==1?1:0,last=0;
    double typicalStep=1.0/60;
    float samples[512]={};int count=0;
    const float clear[4]={};
    DXGI_FRAME_STATISTICS prev={};
    while(*direction!=2) {
        if(available.h&&WaitForSingleObject(available.h,500)!=WAIT_OBJECT_0)return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
        MSG msg;
        while(PeekMessageW(&msg,host.h,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessageW(&msg);}
        int mode=InterlockedCompareExchange(direction,0,0);
        if(mode==2)break;
        double now=seconds();
        if(last) {
            double dt=now-last;
            if(metrics && count<512)samples[count++]=float(dt*1000);
            // The first expansion frame is transparent. A delayed next
            // present must not jump straight from that frame to full size.
            if(mode==1){
                // Track actual presentation cadence. On a high-refresh panel
                // a single 30 ms scheduling stall must not jump 7 frames.
                dt=std::min(dt,std::min(.040,typicalStep*1.8));
                typicalStep+=.20*(std::clamp(dt,1.0/360,.040)-typicalStep);
            }
            phase=std::clamp(phase+(mode?-1:1)*dt/.36,0.,1.);
        }
        data[6]=float(phase);
        ctx->UpdateSubresource(gpu.constants.Get(),0,nullptr,data,0,0);
        ctx->OMSetRenderTargets(1,out.GetAddressOf(),nullptr);
        ctx->ClearRenderTargetView(out.Get(),clear);ctx->Draw(3,0);
        // The host is deliberately hidden at the initial Present. A success
        // status such as DXGI_STATUS_OCCLUDED is not a device failure.
        CHECK(chain->Present(1,0));
        if(!last){
            CHECK(gpu.composition->Commit());CHECK(gpu.composition->WaitForCommitCompletion());
            if(*direction==2)break;
            const BOOL shown=SetWindowPos(host.h,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOOWNERZORDER|SWP_SHOWWINDOW);
            if(mode==1){
                // Leave the backdrop for the live-thumbnail fallback if the
                // overlay never appeared. Start timing after its first commit.
                if(!shown || !IsWindowVisible(host.h))return E_FAIL;
                DwmFlush();
            }
            if(prepared){
                DwmFlush();DwmFlush();
                if(*direction==2)break;
                prepared();
                double deadline=seconds()+.45;
                while(*direction==0 && !IsIconic(app) && seconds()<deadline)Sleep(1);
            }
            last=seconds();
        } else {
            last=now;
            if(mode==1 && phase<=0){
                if(*direction==2)break;
                if(expanded)expanded();
                if(app){
                    // Keep the final texture on screen until the restored window has a composed frame.
                    double deadline=seconds()+.45;
                    while(*direction!=2 && IsWindow(app) && seconds()<deadline){
                        DWORD cloak=0;
                        DwmGetWindowAttribute(app,DWMWA_CLOAKED,&cloak,sizeof(cloak));
                        if(!IsIconic(app) && !cloak && GetForegroundWindow()==app)break;
                        Sleep(1);
                    }
                    if(*direction!=2 && IsWindow(app)){
                        // Allow the target's restore/activation messages to finish
                        // before retiring the last fully opaque composition frame.
                        DWORD_PTR ignored;
                        SendMessageTimeoutW(app,WM_NULL,0,0,SMTO_ABORTIFHUNG|SMTO_BLOCK,50,&ignored);
                        // An idle message queue can precede the first client paint
                        // (especially for GPU-backed and maximized windows).
                        const double ready=seconds();
                        do {
                            DwmFlush();
                            if(*direction==2 || !IsWindow(app) || IsIconic(app))break;
                        } while(seconds()-ready<.09 ||
                            (seconds()-ready<.28 && GetUpdateRect(app,nullptr,FALSE)));
                        ComPtr<IDCompositionEffectGroup> blend;
                        if(*direction!=2 && SUCCEEDED(gpu.composition->CreateEffectGroup(&blend)) &&
                                SUCCEEDED(visual->SetEffect(blend.Get()))){
                            const double start=seconds();
                            float t;
                            do {
                                t=(float)std::min(1.0,(seconds()-start)/.10);
                                blend->SetOpacity(1.f-t*t*(3.f-2.f*t));
                                gpu.composition->Commit();DwmFlush();
                            } while(t<1 && *direction!=2);
                        }
                    }
                }
                break;
            }
            if(mode==0 && phase>=1)break;
        }
        DXGI_FRAME_STATISTICS current={};
        if(metrics && SUCCEEDED(chain->GetFrameStatistics(&current)) && current.PresentCount!=prev.PresentCount){
            if(count>4 && prev.PresentCount && current.PresentRefreshCount>prev.PresentRefreshCount){
                int refresh=current.PresentRefreshCount-prev.PresentRefreshCount;
                metrics->refreshes+=refresh;
                metrics->missed+=std::max(0,refresh-int(current.PresentCount-prev.PresentCount));
            }
            prev=current;
        }
    }
    if(!metrics)return S_OK;
    std::sort(samples,samples+count);
    metrics->frames=count+1;
    if(count){metrics->median=samples[count/2];metrics->p95=samples[(count-1)*95/100];metrics->worst=samples[count-1];}
    return S_OK;
}
