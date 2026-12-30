// Opt-in fullscreen mode. Drop the acquired surface before handling a focus change.
struct Fullscreen {
 HWND window; DWORD pid; HMONITOR monitor;
 Ptr<IDXGIOutputDuplication> dup;
 DXGI_OUTDUPL_DESC surface{};
 LARGE_INTEGER freq{},armed{};
 bool active() const {
  DWORD owner=0;GetWindowThreadProcessId(window,&owner);
  if(owner!=pid||GetForegroundWindow()!=window||IsIconic(window)||!IsWindowVisible(window))return false;
  RECT r{};MONITORINFO mi{sizeof mi};POINT p{};
  if(!GetMonitorInfoW(monitor,&mi)||!GetClientRect(window,&r)||!ClientToScreen(window,&p))return false;
  OffsetRect(&r,p.x,p.y);
  return !IsRectEmpty(&r)&&EqualRect(&r,&mi.rcMonitor);
 }
 Fullscreen(HWND w,DWORD id):window(w),pid(id),monitor(MonitorFromWindow(w,MONITOR_DEFAULTTONULL)){}
 void start(GPU& gpu){
  Ptr<IDXGIAdapter> adapter;
  HR(gpu.dev.as<IDXGIDevice>()->GetAdapter(adapter.put()));
  for(UINT index=0;;index++){
   Ptr<IDXGIOutput> output;HR(adapter->EnumOutputs(index,output.put()));
   DXGI_OUTPUT_DESC desc{};HR(output->GetDesc(&desc));
   if(desc.Monitor!=monitor)continue;
   HR(output.as<IDXGIOutput1>()->DuplicateOutput(gpu.dev.get(),dup.put()));
   dup->GetDesc(&surface);
   gpu.configure(surface.ModeDesc.Width,surface.ModeDesc.Height);
   QueryPerformanceFrequency(&freq);QueryPerformanceCounter(&armed);
   return;
  }
 }
 // -1: lost focus or display, 0: no fresh frame, 1: converted frame.
 int next(GPU& gpu,Ptr<IMFSample>& sample,long long& at,long long due){
  if(!active())return -1;
  DXGI_OUTDUPL_FRAME_INFO info{};Ptr<IDXGIResource> res;
  auto hr=dup->AcquireNextFrame(35,&info,res.put());
  if(hr==DXGI_ERROR_WAIT_TIMEOUT)return 0;
  if(hr==DXGI_ERROR_ACCESS_LOST||hr==DXGI_ERROR_SESSION_DISCONNECTED)return -1;
  HR(hr);
  struct Release {IDXGIOutputDuplication* d;~Release(){d->ReleaseFrame();}} guard{dup.get()};
  if(!active())return -1;
  if(info.LastPresentTime.QuadPart<=armed.QuadPart)return 0;
  at=(long long)(info.LastPresentTime.QuadPart*(10000000.0/freq.QuadPart));
  if(at+tolerance<due)return 0;
  auto tex=res.as<ID3D11Texture2D>();D3D11_TEXTURE2D_DESC desc{};tex->GetDesc(&desc);
  if(desc.Width!=surface.ModeDesc.Width||desc.Height!=surface.ModeDesc.Height||
     desc.Format!=DXGI_FORMAT_B8G8R8A8_UNORM)return -1;
  sample=gpu.convertTexture(tex);
  return active()?1:-1;
 }
};
