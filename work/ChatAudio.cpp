#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <mmdeviceapi.h>
#include <audiopolicy.h>
#include <endpointvolume.h>
#include <wrl/client.h>
#include <vector>
using Microsoft::WRL::ComPtr;

// MinGW only forward-declares the endpoint meter in this SDK.
struct SessionMeter : IUnknown { virtual HRESULT STDMETHODCALLTYPE GetPeakValue(float*)=0; };
static const GUID meterId={0xc02216f6,0x8c67,0x4b5b,{0x9d,0x00,0xd0,0x08,0xe7,0x3e,0x00,0x64}};
struct Meter { ComPtr<SessionMeter> meter; int app; };
static int messenger(DWORD pid){
    HANDLE process=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
    if(!process)return 0;
    wchar_t path[1024];DWORD length=1024;
    BOOL found=QueryFullProcessImageNameW(process,0,path,&length);CloseHandle(process);
    if(!found)return 0;
    const wchar_t *leaf=wcsrchr(path,L'\\');leaf=leaf?leaf+1:path;
    if(!_wcsicmp(leaf,L"Weixin.exe")||!_wcsicmp(leaf,L"WeChat.exe"))return 1;
    return !_wcsicmp(leaf,L"QQ.exe")||!_wcsicmp(leaf,L"QQNT.exe")?2:0;
}
class NewSessions final : public IAudioSessionNotification {
    LONG refs=1;
    SRWLOCK lock=SRWLOCK_INIT;
    std::vector<ComPtr<IAudioSessionControl>> pending;
public:
    HANDLE event=CreateEventW(nullptr,FALSE,FALSE,nullptr);
    ~NewSessions(){if(event)CloseHandle(event);}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override{
        if(!out)return E_POINTER;
        if(id!=__uuidof(IUnknown)&&id!=__uuidof(IAudioSessionNotification)){*out=nullptr;return E_NOINTERFACE;}
        *out=this;AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release() override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE OnSessionCreated(IAudioSessionControl* session) override{
        AcquireSRWLockExclusive(&lock);
        pending.emplace_back(session);
        ReleaseSRWLockExclusive(&lock);
        SetEvent(event);return S_OK;
    }
    void drain(std::vector<Meter>& meters){
        std::vector<ComPtr<IAudioSessionControl>> queue;
        AcquireSRWLockExclusive(&lock);queue.swap(pending);ReleaseSRWLockExclusive(&lock);
        for(auto& control:queue){
            ComPtr<IAudioSessionControl2> meta;DWORD pid=0;
            if(FAILED(control.As(&meta))||FAILED(meta->GetProcessId(&pid))||!pid)continue;
            Meter m;m.app=messenger(pid);
            if(m.app&&SUCCEEDED(control->QueryInterface(meterId,(void**)m.meter.GetAddressOf()))){
                bool exists=false;for(auto& known:meters)if(known.meter.Get()==m.meter.Get())exists=true;
                if(!exists)meters.push_back(m);
            }
        }
    }
};
static void subscribe(IMMDeviceEnumerator* devices,NewSessions* sink,std::vector<ComPtr<IAudioSessionManager2>>& managers){
    ComPtr<IMMDeviceCollection> endpoints;UINT total=0;
    if(FAILED(devices->EnumAudioEndpoints(eRender,DEVICE_STATE_ACTIVE,&endpoints))||FAILED(endpoints->GetCount(&total)))return;
    for(UINT j=0;j<total;j++){
        ComPtr<IMMDevice> endpoint;ComPtr<IAudioSessionManager2> mgr;ComPtr<IAudioSessionEnumerator> list;int count=0;
        if(FAILED(endpoints->Item(j,&endpoint))||FAILED(endpoint->Activate(__uuidof(IAudioSessionManager2),CLSCTX_ALL,nullptr,(void**)mgr.GetAddressOf())))continue;
        if(SUCCEEDED(mgr->RegisterSessionNotification(sink)))managers.push_back(mgr);
        if(FAILED(mgr->GetSessionEnumerator(&list))||FAILED(list->GetCount(&count)))continue;
        for(int i=0;i<count;i++){ComPtr<IAudioSessionControl> control;if(SUCCEEDED(list->GetSession(i,&control)))sink->OnSessionCreated(control.Get());}
    }
}
// Report short bursts in the two clients' output meters. No audio samples are copied.
extern "C" __declspec(dllexport) void WatchChatAudio(volatile LONG* stop, void (WINAPI *notify)(int)){
    if(FAILED(CoInitializeEx(nullptr,COINIT_MULTITHREADED)))return;
    {
        ComPtr<IMMDeviceEnumerator> devices;
        if(SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&devices)))){
            ComPtr<NewSessions> sink;sink.Attach(new NewSessions);
            std::vector<ComPtr<IAudioSessionManager2>> managers;
            std::vector<Meter> meters;ULONGLONG refresh=0,start[3]={},last[3]={};
            while(!InterlockedCompareExchange(stop,0,0)){
                auto now=GetTickCount64();
                if(now>=refresh){
                    for(auto& m:managers)m->UnregisterSessionNotification(sink.Get());
                    managers.clear();meters.clear();subscribe(devices.Get(),sink.Get(),managers);refresh=now+30000;
                }
                sink->drain(meters);
                bool active[3]={};
                for(auto &m:meters){float peak=0;if(SUCCEEDED(m.meter->GetPeakValue(&peak))&&peak>.009f)active[m.app]=true;}
                for(int app=1;app<=2;app++){
                    if(active[app]){if(!start[app])start[app]=now;last[app]=now;}
                    else if(start[app]&&now-last[app]>=320){
                        if(last[app]-start[app]<=1450)notify(app);
                        start[app]=0;
                    }
                }
                WaitForSingleObject(sink->event,meters.empty()?1000:60);
            }
            for(auto& m:managers)m->UnregisterSessionNotification(sink.Get());
        }
    }
    CoUninitialize();
}
