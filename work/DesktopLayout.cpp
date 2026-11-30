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

extern "C" __declspec(dllexport) HRESULT LayoutDesktop(LayoutPlan plan) {
    ComPtr<IShellWindows> windows;
    TRY(CoCreateInstance(CLSID_ShellWindows,nullptr,CLSCTX_LOCAL_SERVER,IID_PPV_ARGS(&windows)));
    VARIANT location={},empty={};location.vt=VT_I4;location.lVal=CSIDL_DESKTOP;
    long hwnd=0;
    ComPtr<IDispatch> dispatch;
    TRY(windows->FindWindowSW(&location,&empty,SWC_DESKTOP,&hwnd,SWFO_NEEDDISPATCH,&dispatch));
    if(!dispatch)return E_PENDING;
    ComPtr<IServiceProvider> services;TRY(dispatch.As(&services));
    ComPtr<IShellBrowser> browser;TRY(services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser)));
    ComPtr<IShellView> shellView;TRY(browser->QueryActiveShellView(&shellView));
    ComPtr<IFolderView2> view;TRY(shellView.As(&view));
    DWORD flags;POINT spacing;TRY(view->GetCurrentFolderFlags(&flags));TRY(view->GetSpacing(&spacing));
    ComPtr<IEnumIDList> enumerator;TRY(view->Items(SVGIO_ALLVIEW,IID_PPV_ARGS(&enumerator)));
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
    if(items.empty())return S_FALSE;
    auto old=items;
    int desired=plan(items.data(),(int)items.size(),flags,spacing);
    if(desired<0)return S_FALSE;
    std::vector<PCUITEMID_CHILD> ids;
    std::vector<POINT> positions;
    for(size_t i=0;i<items.size();++i){
        if(items[i].position.x==old[i].position.x && items[i].position.y==old[i].position.y)continue;
        ids.push_back(owned[i].get());positions.push_back(items[i].position);
    }
    const DWORD mask=FWF_AUTOARRANGE|FWF_SNAPTOGRID;
    if(!ids.empty()){
        if(flags&mask)TRY(view->SetCurrentFolderFlags(mask,0));
        HRESULT hr=view->SelectAndPositionItems((UINT)ids.size(),ids.data(),positions.data(),SVSI_POSITIONITEM);
        if(FAILED(hr)){view->SetCurrentFolderFlags(mask,flags&mask);return hr;}
    }
    if(ids.empty() && (flags&mask)==((DWORD)desired&mask))return S_OK;
    if(!ids.empty() && !((DWORD)desired&mask))return S_OK;
    return view->SetCurrentFolderFlags(mask,(DWORD)desired&mask);
}
