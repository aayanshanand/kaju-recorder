#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <d3d11_4.h>
#include <dxgi1_2.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <strmif.h>
#include <codecapi.h>
#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <algorithm>
#include <vector>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <mmdeviceapi.h>
using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;
using namespace winrt::Windows::Graphics;
using namespace winrt::Windows::Foundation;
using ::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess;
using namespace std;
#define HR(...) winrt::check_hresult(__VA_ARGS__)
template<class T>using Ptr=winrt::com_ptr<T>;
// Each recording worker owns one capture session.
static thread_local int outW,outH,rate;
static thread_local long long interval,tolerance;
typedef int (__stdcall *Consume)(const BYTE*,int);
static thread_local Consume consume;
Ptr<IMFMediaType> video(bool compressed);
struct GPU {
 Ptr<IMFVideoSampleAllocatorEx> allocator;
 Ptr<ID3D11Device> dev;
 Ptr<ID3D11DeviceContext> ctx;
 Ptr<ID3D11VideoDevice> vd;
 Ptr<ID3D11VideoContext> vc;
 Ptr<ID3D11VideoProcessorEnumerator> en;
 Ptr<ID3D11VideoProcessor> vp;
 Ptr<IMFDXGIDeviceManager> mgr;
 IDirect3DDevice device{nullptr};
 GPU(HMONITOR target=nullptr){
  Ptr<IDXGIAdapter1> selected;
  if(target){
   Ptr<IDXGIFactory1> factory;HR(CreateDXGIFactory1(IID_PPV_ARGS(factory.put())));
   for(UINT i=0;!selected;i++){
    Ptr<IDXGIAdapter1> adapter;HR(factory->EnumAdapters1(i,adapter.put()));
    for(UINT j=0;;j++){
     Ptr<IDXGIOutput> output;HRESULT hr=adapter->EnumOutputs(j,output.put());
     if(hr==DXGI_ERROR_NOT_FOUND)break;HR(hr);
     DXGI_OUTPUT_DESC desc{};HR(output->GetDesc(&desc));
     if(desc.Monitor==target){selected=adapter;break;}
    }
   }
  }
  HR(D3D11CreateDevice(selected.get(),selected?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT|D3D11_CREATE_DEVICE_VIDEO_SUPPORT,nullptr,0,D3D11_SDK_VERSION,dev.put(),nullptr,ctx.put()));
  ctx.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
  HR(CreateDirect3D11DeviceFromDXGIDevice(dev.as<IDXGIDevice>().get(),reinterpret_cast<::IInspectable**>(put_abi(device))));
  UINT token;HR(MFCreateDXGIDeviceManager(&token,mgr.put()));HR(mgr->ResetDevice(dev.get(),token));
  HR(MFCreateVideoSampleAllocatorEx(IID_PPV_ARGS(allocator.put())));
  HR(allocator->SetDirectXManager(mgr.get()));
  Ptr<IMFAttributes> bind;HR(MFCreateAttributes(bind.put(),1));HR(bind->SetUINT32(MF_SA_D3D11_BINDFLAGS,D3D11_BIND_RENDER_TARGET));
  HR(allocator->InitializeSampleAllocatorEx(6,16,bind.get(),video(false).get()));
  vd=dev.as<ID3D11VideoDevice>();vc=ctx.as<ID3D11VideoContext>();
 }
 void configure(UINT width,UINT height){
  if(!width||!height)throw hresult_invalid_argument();
  D3D11_VIDEO_PROCESSOR_CONTENT_DESC d{};
  d.InputFrameFormat=D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;d.InputWidth=width;d.InputHeight=height;
  d.OutputWidth=outW;d.OutputHeight=outH;d.InputFrameRate=d.OutputFrameRate={UINT(rate),1};d.Usage=D3D11_VIDEO_USAGE_OPTIMAL_SPEED;
  HR(vd->CreateVideoProcessorEnumerator(&d,en.put()));HR(vd->CreateVideoProcessor(en.get(),0,vp.put()));
  vc->VideoProcessorSetStreamAutoProcessingMode(vp.get(),0,FALSE);
  // Map the entire game frame to the output, including stretched fullscreen modes.
  RECT source{0,0,LONG(width),LONG(height)},dest{0,0,LONG(d.OutputWidth),LONG(d.OutputHeight)};
  vc->VideoProcessorSetStreamSourceRect(vp.get(),0,TRUE,&source);
  vc->VideoProcessorSetStreamDestRect(vp.get(),0,TRUE,&dest);
  vc->VideoProcessorSetStreamFrameFormat(vp.get(),0,D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
  D3D11_VIDEO_PROCESSOR_COLOR_SPACE rgb{},yuv{};yuv.YCbCr_Matrix=1;yuv.Nominal_Range=1;
  vc->VideoProcessorSetStreamColorSpace(vp.get(),0,&rgb);
  vc->VideoProcessorSetOutputColorSpace(vp.get(),&yuv);
 }
 Ptr<IMFSample> convert(Direct3D11CaptureFrame const& frame){
  Ptr<ID3D11Texture2D> src;
  HR(frame.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(IID_PPV_ARGS(src.put())));
  return convertTexture(src);
 }
 Ptr<IMFSample> convertTexture(Ptr<ID3D11Texture2D> const& src){
  D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC i{};i.ViewDimension=D3D11_VPIV_DIMENSION_TEXTURE2D;
  Ptr<ID3D11VideoProcessorInputView> in;
  HR(vd->CreateVideoProcessorInputView(src.get(),en.get(),&i,in.put()));
  Ptr<IMFSample> sample;HR(allocator->AllocateSample(sample.put()));
  Ptr<IMFMediaBuffer> buf;HR(sample->GetBufferByIndex(0,buf.put()));
  Ptr<ID3D11Texture2D> dst;HR(buf.as<IMFDXGIBuffer>()->GetResource(IID_PPV_ARGS(dst.put())));
  D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC o{};o.ViewDimension=D3D11_VPOV_DIMENSION_TEXTURE2D;
  Ptr<ID3D11VideoProcessorOutputView> out;HR(vd->CreateVideoProcessorOutputView(dst.get(),en.get(),&o,out.put()));
  D3D11_VIDEO_PROCESSOR_STREAM stream{};stream.Enable=TRUE;stream.pInputSurface=in.get();
  HR(vc->VideoProcessorBlt(vp.get(),out.get(),0,1,&stream));
  HR(buf->SetCurrentLength(outW*outH*3/2));return sample;
 }
};
Ptr<IMFMediaType> video(bool compressed){
 Ptr<IMFMediaType> t;HR(MFCreateMediaType(t.put()));
 HR(t->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));HR(t->SetGUID(MF_MT_SUBTYPE,compressed?MFVideoFormat_H264:MFVideoFormat_NV12));
 HR(MFSetAttributeSize(t.get(),MF_MT_FRAME_SIZE,outW,outH));HR(MFSetAttributeRatio(t.get(),MF_MT_FRAME_RATE,rate,1));
 HR(MFSetAttributeRatio(t.get(),MF_MT_PIXEL_ASPECT_RATIO,1,1));HR(t->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive));
 HR(t->SetUINT32(MF_MT_YUV_MATRIX,MFVideoTransferMatrix_BT709));
 if(compressed)HR(t->SetUINT32(MF_MT_AVG_BITRATE,UINT(clamp(8LL*outW*outH*rate/55,1000000LL,60000000LL))));return t;
}
// Request speed over compression on the D3D11 path. Some drivers expose only
// a subset of the codec controls, so each tuning hint is optional.
static void tune(IMFSinkWriter* writer,DWORD stream){
 auto extended=winrt::com_ptr<IMFSinkWriterEx>{};
 if(FAILED(writer->QueryInterface(IID_PPV_ARGS(extended.put()))))return;
 for(DWORD i=0;i<8;i++){
  Ptr<IMFTransform> transform;GUID category{};
  if(FAILED(extended->GetTransformForStream(stream,i,&category,transform.put())))break;
  if(category!=MFT_CATEGORY_VIDEO_ENCODER)continue;
  auto codec=transform.try_as<ICodecAPI>();if(!codec)return;
  VARIANT v{};v.vt=VT_UI4;v.ulVal=0;
  codec->SetValue(&CODECAPI_AVEncCommonQualityVsSpeed,&v);
  codec->SetValue(&CODECAPI_AVEncMPVDefaultBPictureCount,&v);
  v.vt=VT_BOOL;v.boolVal=VARIANT_TRUE;
  codec->SetValue(&CODECAPI_AVLowLatencyMode,&v);
  codec->SetValue(&CODECAPI_AVEncCommonRealTime,&v);
  return;
 }
}
#include "Sound.h"
#include "Fullscreen.h"
typedef int (__stdcall *Progress)(int);
static int run(HWND w,DWORD pid,LPCWSTR file,int audio,int mode,Progress progress,int& phase){
 phase=1;
 Fullscreen full(w,pid);
 if(mode&&!full.active())return -3;
 GraphicsCaptureItem item{nullptr};SizeInt32 size{};
 if(!mode){
 HR(get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>()->CreateForWindow(w,guid_of<GraphicsCaptureItem>(),put_abi(item)));
 size=item.Size();if(size.Width<=0||size.Height<=0)return -2;
 }
 phase=2;GPU gpu(full.monitor);
 Direct3D11CaptureFramePool pool{nullptr};GraphicsCaptureSession session{nullptr};
 winrt::event_token token{};auto ev=make_shared<winrt::handle>(CreateEvent(nullptr,FALSE,FALSE,nullptr));
 if(mode){full.start(gpu);}else{
 gpu.configure(size.Width,size.Height);
 pool=Direct3D11CaptureFramePool::CreateFreeThreaded(gpu.device,DirectXPixelFormat::B8G8R8A8UIntNormalized,3,size);
 session=pool.CreateCaptureSession(item);session.IsCursorCaptureEnabled(false);
 if(auto pacing=session.try_as<IGraphicsCaptureSession5>()){try{pacing.MinUpdateInterval(TimeSpan{0});}catch(hresult_error const&){}}


 token=pool.FrameArrived([ev](auto const&,auto const&){SetEvent(ev->get());});
 }
 phase=3;Ptr<IMFAttributes> a;HR(MFCreateAttributes(a.put(),4));
 if(!consume)HR(a->SetUINT32(MF_LOW_LATENCY,TRUE));
 HR(a->SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS,TRUE));HR(a->SetUnknown(MF_SINK_WRITER_D3D_MANAGER,gpu.mgr.get()));
 Ptr<IMFSinkWriter> writer;DWORD vid=0;if(!consume||audio)HR(MFCreateSinkWriterFromURL(file,nullptr,a.get(),writer.put()));
 if(!consume){HR(writer->AddStream(video(true).get(),&vid));HR(writer->SetInputMediaType(vid,video(false).get(),nullptr));tune(writer.get(),vid);}
 phase=4;Sound sound(writer.get(),pid,audio);
 phase=5;if(writer)HR(writer->BeginWriting());
 vector<BYTE> pixels;
 if(consume)pixels.resize(outW*outH*3/2);if(session)session.StartCapture();
 int count=0;long long resumeAfter=0,base=0,last=0,due=0,lastTick=0;Ptr<IMFSample> prev;
 ULONGLONG tick=GetTickCount64(),initial=tick;
 for(;;){
  auto now=GetTickCount64();
  if(now-tick>=150){DWORD owner=0;GetWindowThreadProcessId(w,&owner);
   if(owner!=pid||IsIconic(w)||!IsWindowVisible(w)||(!count&&now-initial>5000))break;
   // Keep checking focus while paused. Exclude the gap from both media clocks.
   int command=progress(count);
   if(command==2){
    auto before=GetTickCount64();
    do{
     Sleep(50);
     if(!IsWindowVisible(w)||IsIconic(w)||(mode&&!full.active())){command=1;break;}
     sound.discard();
     command=progress(count);
    }while(command==2);
    if(command!=1){
     long long gap=(GetTickCount64()-before)*10000LL;
     base+=gap;last+=gap;lastTick+=gap;due=last+interval;
     LARGE_INTEGER q,f;QueryPerformanceCounter(&q);QueryPerformanceFrequency(&f);
     resumeAfter=(long long)(q.QuadPart*(10000000.0/f.QuadPart));
     tick=GetTickCount64();continue;
    }
   }
   if(command>0)break;
   if(command<=-30&&command>=-rate){
    int cap=-command;
    interval=(10000000LL+cap/2)/cap;tolerance=min(30000LL,interval/5);
    if(last)due=last+interval;
   }
   tick=now;
  }
  Direct3D11CaptureFrame frame{nullptr};Ptr<IMFSample> sample;long long at=0;
  if(mode){
   phase=6;int status=full.next(gpu,sample,at,due);
   if(status<0)break;
  }else{
   frame=pool.TryGetNextFrame();
   // When the encoder has fallen behind, release queued stale frames before scaling.
   for(int skip=0;frame&&skip<2;++skip){
    auto newer=pool.TryGetNextFrame();if(!newer)break;
    frame.Close();frame=std::move(newer);
   }
  }
  if(!frame&&!sample){
   if((mode||WaitForSingleObject(ev->get(),40)==WAIT_TIMEOUT)&&prev){
    // Keep audio moving during a static menu without submitting repeated video frames.
    LARGE_INTEGER q,f;QueryPerformanceCounter(&q);QueryPerformanceFrequency(&f);
    auto t=(long long)(q.QuadPart*(10000000.0/f.QuadPart));
    if(t-last>1500000){
     HR(prev->SetSampleDuration(t-last));HR(writer->WriteSample(vid,prev.get()));prev=nullptr;lastTick=t;
    }
    sound.pump(base);
   }else if(!prev&&count){
    LARGE_INTEGER q,f;QueryPerformanceCounter(&q);QueryPerformanceFrequency(&f);
    auto t=(long long)(q.QuadPart*(10000000.0/f.QuadPart));
    if(t-lastTick>1500000){if(!consume)HR(writer->SendStreamTick(vid,t-base));lastTick=t;}
    sound.pump(base);
   }
   continue;
  }
  if(frame){
  auto sz=frame.ContentSize();if(sz.Width!=size.Width||sz.Height!=size.Height)break;
  at=frame.SystemRelativeTime().count();
  }
  if(at<resumeAfter)continue;
  if(!base)base=at;
  if(at<last||at+tolerance<due)continue;
  // Keep the sampling clock independent of refresh rate. Skip missed slots.
  if(!due)due=at;
  due+=((at+tolerance-due)/interval+1)*interval;
  phase=6;if(frame){sample=gpu.convert(frame);frame.Close();}
  if(consume){
   Ptr<IMFMediaBuffer> buf;HR(sample->GetBufferByIndex(0,buf.put()));
   HR(buf.as<IMF2DBuffer>()->ContiguousCopyTo(pixels.data(),DWORD(pixels.size())));
   if(!consume(pixels.data(),int(pixels.size())))throw hresult_error(E_FAIL);
   last=lastTick=at;++count;if(count==1&&progress(count)==1)break;sound.pump(base);continue;
  }
  if(prev){phase=7;HR(prev->SetSampleDuration(at-last));HR(writer->WriteSample(vid,prev.get()));}
  HR(sample->SetSampleTime(at-base));prev=sample;last=at;++count;
  if(count==1&&progress(count)==1)break;
  phase=8;sound.pump(base);
 }
 if(pool){pool.FrameArrived(token);session.Close();pool.Close();}
 phase=9;if(prev){HR(prev->SetSampleDuration(interval));HR(writer->WriteSample(vid,prev.get()));sound.finish(last-base+interval);}
 else if(count){sound.finish(max(last,lastTick)-base);}
 if(writer)HR(writer->Finalize());return count;
}
extern "C" __declspec(dllexport) int __stdcall CaptureV2(HWND w,DWORD pid,LPCWSTR path,int audio,int mode,Progress progress,int* phase,int width,int height,int fps,Consume sink){
 if(width<160||height<120||width>4096||height>4096||(width|height)&1||fps<1||fps>240)return E_INVALIDARG;
 outW=width;outH=height;rate=fps;consume=sink;
 interval=(10000000LL+fps/2)/fps;tolerance=min(30000LL,interval/5);
 HRESULT co=RoInitialize(RO_INIT_MULTITHREADED);if(FAILED(co))return co;
 HRESULT hr=MFStartup(MF_VERSION);if(FAILED(hr)){RoUninitialize();return hr;}
 int result;try{result=run(w,pid,path,audio,mode,progress,*phase);}catch(...){result=to_hresult();}
 MFShutdown();RoUninitialize();return result;
}









