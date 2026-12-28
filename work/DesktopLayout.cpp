#include <windows.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <exdisp.h>
#include <shlguid.h>
#include <wrl/client.h>
#include <vector>
#include <memory>
using Microsoft::WRL::ComPtr;

struct DesktopItem { const wchar_t* name; POINT position; };
typedef int (WINAPI *LayoutPlan)(DesktopItem*, int, DWORD, POINT);
struct FreeItem { void operator()(ITEMIDLIST* p) const {CoTaskMemFree(p);} };
struct FreeName { void operator()(wchar_t* p) const {CoTaskMemFree(p);} };
#define TRY(call) do { HRESULT status=(call); if(FAILED(status))return status; } while(0)

static constexpr DWORD layoutMask=(DWORD)FWF_AUTOARRANGE|(DWORD)FWF_SNAPTOGRID;

static HRESULT OpenDesktop(ComPtr<IShellView>& shellView, ComPtr<IFolderView2>& view) {
    ComPtr<IShellWindows> windows;
    TRY(CoCreateInstance(CLSID_ShellWindows,nullptr,CLSCTX_LOCAL_SERVER,IID_PPV_ARGS(&windows)));
    VARIANT location={},empty={};location.vt=VT_I4;location.lVal=CSIDL_DESKTOP;
    long hwnd=0;
    ComPtr<IDispatch> dispatch;
    TRY(windows->FindWindowSW(&location,&empty,SWC_DESKTOP,&hwnd,SWFO_NEEDDISPATCH,&dispatch));
    if(!dispatch)return E_PENDING;
    ComPtr<IServiceProvider> services;TRY(dispatch.As(&services));
    ComPtr<IShellBrowser> browser;TRY(services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser)));
    TRY(browser->QueryActiveShellView(&shellView));
    if(!shellView)return E_PENDING;
    return shellView.As(&view);
}

// Only these two options belong to the temporary Dock layout. Never replace
// the complete FOLDERFLAGS value, the user's icon size or Windows metrics.
static HRESULT CheckFlags(IFolderView2* view, DWORD expected) {
    DWORD actual=0;
    TRY(view->GetCurrentFolderFlags(&actual));
    return (actual&layoutMask)==expected ? S_OK : E_PENDING;
}
static HRESULT SetFlags(IFolderView2* view, DWORD desired) {
    if(desired & ~layoutMask)return E_INVALIDARG;
    DWORD current=0;
    TRY(view->GetCurrentFolderFlags(&current));
    if((current&layoutMask)==desired)return S_OK;
    TRY(view->SetCurrentFolderFlags(layoutMask,desired));
    return CheckFlags(view,desired);
}

// A missing namespace extension, an empty desktop or a failed position write
// must never prevent Explorer from getting its original behaviour back.
extern "C" __declspec(dllexport) HRESULT RestoreDesktopFlags(DWORD desired) {
    ComPtr<IShellView> shellView;
    ComPtr<IFolderView2> view;
    TRY(OpenDesktop(shellView,view));
    return SetFlags(view.Get(),desired);
}

// Called only after the managed position check on this very same view.
// A live SetCurrentFolderFlags alone can leave the stored desktop state stale.
static HRESULT SaveVerifiedView(IShellView* shellView, IFolderView2* view, DWORD expected, int count) {
    TRY(CheckFlags(view,expected));
    HRESULT automatic=view->GetAutoArrange();
    TRY(automatic);
    if((automatic==S_OK)!=((expected&FWF_AUTOARRANGE)!=0))return E_PENDING;
    int total=-1;
    TRY(view->ItemCount(SVGIO_ALLVIEW,&total));
    if(total!=count)return E_PENDING;
    HRESULT saved=shellView->SaveViewState();
    if(saved!=S_OK)return saved;
    return CheckFlags(view,expected);
}

extern "C" __declspec(dllexport) HRESULT UpdateDesktop(LayoutPlan plan, BOOL restoring, BOOL save) {
    if(!plan)return E_INVALIDARG;
    ComPtr<IShellView> shellView;
    ComPtr<IFolderView2> view;
    TRY(OpenDesktop(shellView,view));
    DWORD flags;POINT spacing;TRY(view->GetCurrentFolderFlags(&flags));TRY(view->GetSpacing(&spacing));
    ComPtr<IEnumIDList> enumerator;TRY(view->Items(SVGIO_ALLVIEW,IID_PPV_ARGS(&enumerator)));
    if(!enumerator)return E_PENDING;
    ComPtr<IShellFolder> folder;TRY(view->GetFolder(IID_PPV_ARGS(&folder)));
    std::vector<std::unique_ptr<ITEMIDLIST,FreeItem>> owned;
    std::vector<std::unique_ptr<wchar_t,FreeName>> names;
    std::vector<DesktopItem> items;
    PITEMID_CHILD id;
    HRESULT next;
    while((next=enumerator->Next(1,&id,nullptr))==S_OK){
        owned.emplace_back(id);
        ComPtr<IShellItem> entry;
        TRY(SHCreateItemWithParent(nullptr,folder.Get(),id,IID_PPV_ARGS(&entry)));
        wchar_t* name=nullptr;TRY(entry->GetDisplayName(SIGDN_DESKTOPABSOLUTEPARSING,&name));
        names.emplace_back(name);
        DesktopItem item={name,{}};
        TRY(view->GetItemPosition(id,&item.position));
        items.push_back(item);
    }
    TRY(next);
    if(items.empty()&&!restoring&&!save)return S_FALSE;
    auto old=items;
    int desired=plan(items.data(),(int)items.size(),flags,spacing);
    if(desired<0)return S_FALSE;
    if((DWORD)desired & ~layoutMask)return E_INVALIDARG;
    if(save)return SaveVerifiedView(shellView.Get(),view.Get(),(DWORD)desired,(int)items.size());
    TRY(CheckFlags(view.Get(),flags&layoutMask));
    std::vector<PCUITEMID_CHILD> ids;
    std::vector<POINT> positions;
    for(size_t i=0;i<items.size();++i){
        if(items[i].position.x==old[i].position.x && items[i].position.y==old[i].position.y)continue;
        ids.push_back(owned[i].get());positions.push_back(items[i].position);
    }
    if(ids.empty()&&(flags&layoutMask)==(DWORD)desired)return S_OK;
    if(!ids.empty()){
        HRESULT hr=SetFlags(view.Get(),0);
        if(hr==S_OK)hr=view->SelectAndPositionItems((UINT)ids.size(),ids.data(),positions.data(),SVSI_POSITIONITEM);
        if(hr!=S_OK){
            SetFlags(view.Get(),restoring?(DWORD)desired:(flags&layoutMask));
            return hr;
        }
    }
    return SetFlags(view.Get(),(DWORD)desired);
}

// The shortcut overlay uses the original, read-only entry point.
extern "C" __declspec(dllexport) HRESULT LayoutDesktop(LayoutPlan plan) {
    return UpdateDesktop(plan,FALSE,FALSE);
}
