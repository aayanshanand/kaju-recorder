#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <d3d11_4.h>
#include <dxgi1_2.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mferror.h>
#include <avrt.h>
#pragma comment(lib,"avrt.lib")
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
#include <thread>
#include <future>
#include <atomic>
#include <mutex>
#include <condition_variable>
#include <deque>
#include <array>
namespace {
constexpr int ring=6;
thread_local int W=1280,H=720;
thread_local int FPS=60;
thread_local int bytes=1280*720*3/2;
using Buffer=std::shared_ptr<std::vector<BYTE>>;
long long now100(){
 LARGE_INTEGER q;QueryPerformanceCounter(&q);
 static const double scale=[](){LARGE_INTEGER f;QueryPerformanceFrequency(&f);return 10000000.0/f.QuadPart;}();
 return (long long)(q.QuadPart*scale);
}
struct GPU {
 Ptr<ID3D11Device> dev;
 Ptr<ID3D11DeviceContext> ctx;
 Ptr<ID3D11VideoDevice> vd;
 Ptr<ID3D11VideoContext> vc;
 Ptr<ID3D11VideoProcessorEnumerator> en;
 Ptr<ID3D11VideoProcessor> vp;
 IDirect3DDevice device{nullptr};
 Ptr<ID3D11Texture2D> converted,stage[ring];
 Ptr<ID3D11VideoProcessorOutputView> targetView;
 GPU(bool surface){
  HR(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT|D3D11_CREATE_DEVICE_VIDEO_SUPPORT,nullptr,0,D3D11_SDK_VERSION,dev.put(),nullptr,ctx.put()));
  ctx.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
  HR(CreateDirect3D11DeviceFromDXGIDevice(dev.as<IDXGIDevice>().get(),reinterpret_cast<::IInspectable**>(put_abi(device))));
  D3D11_TEXTURE2D_DESC d{};d.Width=W;d.Height=H;d.Format=DXGI_FORMAT_NV12;
  d.ArraySize=d.MipLevels=d.SampleDesc.Count=1;d.BindFlags=D3D11_BIND_RENDER_TARGET;
  HR(dev->CreateTexture2D(&d,nullptr,converted.put()));
  d.BindFlags=0;d.Usage=D3D11_USAGE_STAGING;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
  if(!surface)for(auto& t:stage)HR(dev->CreateTexture2D(&d,nullptr,t.put()));
  vd=dev.as<ID3D11VideoDevice>();vc=ctx.as<ID3D11VideoContext>();
 }
 void configure(UINT width,UINT height){
  targetView=nullptr;vp=nullptr;en=nullptr;
  if(!width||!height)throw hresult_invalid_argument();
  D3D11_VIDEO_PROCESSOR_CONTENT_DESC d{};
  d.InputFrameFormat=D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;d.InputWidth=width;d.InputHeight=height;
  d.OutputWidth=W;d.OutputHeight=H;d.InputFrameRate=d.OutputFrameRate={UINT(FPS),1};d.Usage=D3D11_VIDEO_USAGE_OPTIMAL_SPEED;
  HR(vd->CreateVideoProcessorEnumerator(&d,en.put()));HR(vd->CreateVideoProcessor(en.get(),0,vp.put()));
  vc->VideoProcessorSetStreamAutoProcessingMode(vp.get(),0,FALSE);
  // Fit the whole window with even chroma boundaries and neutral bars.
  RECT source{0,0,LONG(width),LONG(height)},dest{0,0,LONG(d.OutputWidth),LONG(d.OutputHeight)};
  int fitW=W,fitH=H;
  if(1LL*width*H>1LL*height*W)fitH=max(2,int(1LL*height*W/width)&~1);
  else fitW=max(2,int(1LL*width*H/height)&~1);
  dest.left=((W-fitW)/2)&~1;dest.top=((H-fitH)/2)&~1;
  dest.right=dest.left+fitW;dest.bottom=dest.top+fitH;
  D3D11_VIDEO_COLOR bg{};bg.RGBA.A=1.f;
  vc->VideoProcessorSetOutputBackgroundColor(vp.get(),FALSE,&bg);
  vc->VideoProcessorSetStreamSourceRect(vp.get(),0,TRUE,&source);
  vc->VideoProcessorSetStreamDestRect(vp.get(),0,TRUE,&dest);
  vc->VideoProcessorSetStreamFrameFormat(vp.get(),0,D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
  D3D11_VIDEO_PROCESSOR_COLOR_SPACE rgb{},yuv{};yuv.YCbCr_Matrix=1;yuv.Nominal_Range=1;
  vc->VideoProcessorSetStreamColorSpace(vp.get(),0,&rgb);
  vc->VideoProcessorSetOutputColorSpace(vp.get(),&yuv);

  D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC o{};o.ViewDimension=D3D11_VPOV_DIMENSION_TEXTURE2D;
  HR(vd->CreateVideoProcessorOutputView(converted.get(),en.get(),&o,targetView.put()));
 }
 void submit(Direct3D11CaptureFrame const& frame,int index){
  Ptr<ID3D11Texture2D> src;
  HR(frame.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(IID_PPV_ARGS(src.put())));
  D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC i{};i.ViewDimension=D3D11_VPIV_DIMENSION_TEXTURE2D;
  Ptr<ID3D11VideoProcessorInputView> in;
  HR(vd->CreateVideoProcessorInputView(src.get(),en.get(),&i,in.put()));
  D3D11_VIDEO_PROCESSOR_STREAM stream{};stream.Enable=TRUE;stream.pInputSurface=in.get();
  HR(vc->VideoProcessorBlt(vp.get(),targetView.get(),0,1,&stream));
  if(!stage[index])return;
  ctx->CopyResource(stage[index].get(),converted.get());
  ctx->Flush();
 }
 bool read(int index,Buffer& dest,bool wait){
  D3D11_MAPPED_SUBRESOURCE m{};
  auto hr=ctx->Map(stage[index].get(),0,D3D11_MAP_READ,wait?0:D3D11_MAP_FLAG_DO_NOT_WAIT,&m);
  if(hr==DXGI_ERROR_WAS_STILL_DRAWING)return false;
  HR(hr);
  if(m.RowPitch==W)memcpy(dest->data(),m.pData,bytes);
  else for(int y=0;y<H*3/2;y++)memcpy(dest->data()+y*W,(BYTE*)m.pData+y*m.RowPitch,W);
  ctx->Unmap(stage[index].get(),0);return true;
 }
};
// WASAPI process loopback. No desktop audio device is opened.
struct Activation:winrt::implements<Activation,IActivateAudioInterfaceCompletionHandler>{
 winrt::handle ready{CreateEvent(nullptr,TRUE,FALSE,nullptr)};
 HRESULT status=E_FAIL;
 Ptr<IAudioClient> client;
 HRESULT __stdcall ActivateCompleted(IActivateAudioInterfaceAsyncOperation* op) noexcept override{
  Ptr<IUnknown> obj;HRESULT hr=op->GetActivateResult(&status,obj.put());
  if(FAILED(hr))status=hr;
  if(SUCCEEDED(status)&&obj)status=obj->QueryInterface(IID_PPV_ARGS(client.put()));
  SetEvent(ready.get());return S_OK;
 }
};
struct Sound {
 IMFSinkWriter* writer;
 DWORD stream=0;
 Ptr<IAudioClient> client;
 Ptr<IAudioCaptureClient> capture;
 long long written=0,padded=0;
 static long long ticks(long long n){return n*10000000/48000;}
 static long long frames(long long t){return t*48000/10000000;}
 Sound(IMFSinkWriter* w,DWORD pid,int audio):writer(w){
  if(!audio)return;
  AUDIOCLIENT_ACTIVATION_PARAMS ap{};ap.ActivationType=AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
  ap.ProcessLoopbackParams.TargetProcessId=pid;
  ap.ProcessLoopbackParams.ProcessLoopbackMode=PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
  PROPVARIANT pv{};pv.vt=VT_BLOB;pv.blob.cbSize=sizeof ap;pv.blob.pBlobData=(BYTE*)&ap;
  auto cb=make_self<Activation>();Ptr<IActivateAudioInterfaceAsyncOperation> operation;
  HR(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,__uuidof(IAudioClient),&pv,cb.get(),operation.put()));
  if(WaitForSingleObject(cb->ready.get(),3000)!=WAIT_OBJECT_0)throw hresult_error(E_FAIL);
  HR(cb->status);client=cb->client;if(!client)throw hresult_error(E_FAIL);
  WAVEFORMATEX fmt{WAVE_FORMAT_PCM,2,48000,192000,4,16,0};
  HR(client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,10000000,0,&fmt,nullptr));
  HR(client->GetService(IID_PPV_ARGS(capture.put())));
  Ptr<IMFMediaType> aac,pcm;HR(MFCreateMediaType(aac.put()));
  HR(aac->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Audio));HR(aac->SetGUID(MF_MT_SUBTYPE,MFAudioFormat_AAC));
  HR(aac->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE,16));HR(aac->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND,48000));
  HR(aac->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS,2));HR(aac->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND,20000));
  HR(writer->AddStream(aac.get(),&stream));HR(MFCreateMediaType(pcm.put()));HR(MFInitMediaTypeFromWaveFormatEx(pcm.get(),&fmt,sizeof fmt));
  HR(writer->SetInputMediaType(stream,pcm.get(),nullptr));HR(client->Start());
 }
 // Release WASAPI packets immediately even when AAC or disk IO stalls.
 struct Packet {long long at;vector<BYTE> data;};
 std::mutex gate;
 std::condition_variable wake;
 std::deque<Packet> pending;
 long long queued=0;
 bool ending=false;
 std::atomic<HRESULT> failed{S_OK};
 std::thread encoder;
 void begin(){
  encoder=std::thread([this]{
   HRESULT hr=RoInitialize(RO_INIT_MULTITHREADED);
   try{
    HR(hr);
    for(;;){
     Packet pkt;
     {
      std::unique_lock lk(gate);
      wake.wait(lk,[&]{return ending||!pending.empty();});
      if(pending.empty())break;
      pkt=std::move(pending.front());pending.pop_front();
      queued-=pkt.data.size()/4;
     }
     encode(pkt.data.data(),int(pkt.data.size()/4),pkt.at);
    }
   }catch(...){failed=to_hresult();}
   if(SUCCEEDED(hr))RoUninitialize();
  });
 }
 void drain(){
  if(!encoder.joinable())return;
  {std::lock_guard lk(gate);ending=true;}
  wake.notify_one();encoder.join();
 }
 ~Sound(){if(client)client->Stop();drain();}
 void send(const BYTE* data,int n){
  if(!data)padded+=n;
  HR(failed.load());
  Packet pkt{written,vector<BYTE>(size_t(n)*4)};
  if(data)memcpy(pkt.data.data(),data,n*4);
  {
   std::lock_guard lk(gate);
   // Bound the audio backlog to 15 seconds (less than 3 MiB).
   if(queued+n>15*48000)throw hresult_error(HRESULT_FROM_WIN32(ERROR_TIMEOUT));
   pending.push_back(std::move(pkt));queued+=n;
  }
  written+=n;wake.notify_one();
 }
 void encode(const BYTE* data,int n,long long at){
  Ptr<IMFMediaBuffer> buf;HR(MFCreateMemoryBuffer(n*4,buf.put()));
  BYTE* dest;HR(buf->Lock(&dest,nullptr,nullptr));if(data)memcpy(dest,data,n*4);else memset(dest,0,n*4);
  HR(buf->Unlock());HR(buf->SetCurrentLength(n*4));
  Ptr<IMFSample> sample;HR(MFCreateSample(sample.put()));HR(sample->AddBuffer(buf.get()));
  HR(sample->SetSampleTime(ticks(at)));HR(sample->SetSampleDuration(ticks(at+n)-ticks(at)));
  HR(writer->WriteSample(stream,sample.get()));
 }
 void pad(long long target){while(target>written)send(nullptr,(int)min(4800LL,target-written));}
 void discard(){
  if(!capture)return;
  for(int k=0;k<100;k++){
   UINT32 n=0;BYTE* data=nullptr;DWORD flags=0;
   HRESULT hr=capture->GetBuffer(&data,&n,&flags,nullptr,nullptr);
   if(hr==AUDCLNT_S_BUFFER_EMPTY)break;
   HR(hr);HR(capture->ReleaseBuffer(n));
  }
 }
 void pump(long long base){
  if(!capture)return;
  LARGE_INTEGER q,f;QueryPerformanceCounter(&q);QueryPerformanceFrequency(&f);
  auto now=(long long)(q.QuadPart*(10000000.0/f.QuadPart))-base;
  for(int k=0;k<100;k++){
   UINT32 n=0;DWORD flags=0;UINT64 pos=0;BYTE* data=nullptr;
   HRESULT hr=capture->GetBuffer(&data,&n,&flags,nullptr,&pos);
   if(hr==AUDCLNT_S_BUFFER_EMPTY)break;HR(hr);
   long long start=frames((long long)pos-base);
   if(!pos||(flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)||start>frames(now)+4800)start=written;
   if(start>written+240)pad(start);
   int skip=(int)clamp(written-start,0LL,(long long)n);
   if(skip<static_cast<int>(n))send((flags&AUDCLNT_BUFFERFLAGS_SILENT)||!data?nullptr:data+skip*4,n-skip);
   HR(capture->ReleaseBuffer(n));
  }
  pad(frames(now)-48000);
 }
 void finish(long long duration){if(capture)pad(frames(duration));}
};



// WASAPI and the AAC sink are created, driven and released in one MTA.
// Only the QPC origin and control flags cross the capture-thread boundary.
struct AudioPump {
 std::atomic<long long> origin{0}, padded{0};
 std::atomic<int> peak{0};
 std::atomic<HRESULT> error{S_OK};
 std::atomic<bool> closing{false};
 long long duration=0;
 std::thread thread;
 void start(LPCWSTR path,DWORD pid){
  if(!path)return;
  std::promise<void> ready;
  auto began=ready.get_future();
  thread=std::thread([this,path,pid,signal=std::move(ready)]()mutable{
   bool started=false;
   auto hr=RoInitialize(RO_INIT_MULTITHREADED);
   try{
    HR(hr);
    Ptr<IMFSinkWriter> writer;
    HR(MFCreateSinkWriterFromURL(path,nullptr,nullptr,writer.put()));
    Sound sound(writer.get(),pid,true);
    HR(writer->BeginWriting());
    sound.begin();
    DWORD avIndex=0;
    HANDLE av=AvSetMmThreadCharacteristicsW(L"Audio",&avIndex);
    struct Revert {HANDLE task;~Revert(){if(task)AvRevertMmThreadCharacteristics(task);}} revert{av};
    signal.set_value();started=true;
    while(!closing.load()){
     auto base=origin.load();
     auto t=now100();
     if(base>0)sound.pump(base);
     else if(base<0)sound.discard();
     padded=sound.padded;
     int ms=int((now100()-t)/10000);
     if(ms>peak.load())peak=ms;
     HR(sound.failed.load());Sleep(10);
    }
    if(duration>0){
     auto base=origin.load();if(base>0)sound.pump(base);
     sound.finish(duration);padded=sound.padded;
     sound.drain();HR(sound.failed.load());
     HR(writer->Finalize());
    }
   }catch(...){error=to_hresult();if(!started)signal.set_value();}
   if(SUCCEEDED(hr))RoUninitialize();
  });
  began.wait();HR(error.load());
 }
 void finish(long long ticks){
  if(!thread.joinable())return;
  duration=ticks;closing=true;thread.join();
 }
 ~AudioPump(){finish(0);}
};

// Pipe IO runs off the GPU thread. Never let a slow encoder grow the queue
// indefinitely or overwrite a frame that's still in use.
struct Pipe {
 HANDLE file;
 std::mutex guard;
 std::condition_variable wake;
 struct Job{Buffer data;int slot;};
 std::deque<Job> jobs;
 bool ending=false,broken=false;
 std::thread worker;
 explicit Pipe(HANDLE h):file(h),worker([this]{
  for(;;){
   Job job;
   {
    std::unique_lock lk(guard);
    wake.wait(lk,[&]{return ending||!jobs.empty();});
    if(jobs.empty())return;
    job=std::move(jobs.front());jobs.pop_front();
   }
   wake.notify_one();
   DWORD n;
   // One Matroska cluster with an absolute millisecond clock and a
   // keyframe SimpleBlock. Frame times survive dropped input slots.
   const DWORD t=job.slot;
   const DWORD len=DWORD(job.data->size());
   const DWORD cluster=len+18,block=len+4;
   BYTE header[]={0x1f,0x43,0xb6,0x75,0x10,BYTE(cluster>>16),BYTE(cluster>>8),BYTE(cluster),
     0xe7,0x10,0,0,4,BYTE(t>>24),BYTE(t>>16),BYTE(t>>8),BYTE(t),
     0xa3,0x10,BYTE(block>>16),BYTE(block>>8),BYTE(block),0x81,0,0,0x80};

   if(!WriteFile(file,header,sizeof header,&n,nullptr)||n!=sizeof header||
      !WriteFile(file,job.data->data(),len,&n,nullptr)||n!=len){
    {std::lock_guard lk(guard);broken=true;}
    wake.notify_all();return;
   }
  }
 }){}
 void push(Buffer b,int frame,int slot){
  std::unique_lock lk(guard);
  if(!wake.wait_for(lk,std::chrono::seconds(frame<120?12:6),[&]{return jobs.size()<(frame<120&&H<=720?24u:5u)||broken;})||broken)
   throw hresult_error(HRESULT_FROM_WIN32(broken?ERROR_BROKEN_PIPE:ERROR_TIMEOUT));
  jobs.push_back({std::move(b),int((1000LL*(slot+12)+FPS/2)/FPS)});lk.unlock();wake.notify_one();
 }
 void finish(){
  if(!worker.joinable())return;
  {std::lock_guard lk(guard);ending=true;}
  wake.notify_all();worker.join();
 }
 ~Pipe(){finish();}
};
struct Inbox {
 std::mutex guard;
 std::deque<Direct3D11CaptureFrame> frames;
 bool closed=false;
 int overflow=0;
 HRESULT error=S_OK;
 void arrive(Direct3D11CaptureFramePool const& source) noexcept {
  std::lock_guard lk(guard);
  if(closed)return;
  try{
   for(int i=0;i<8;i++){
    auto f=source.TryGetNextFrame();if(!f)break;
    if(frames.size()>=14){frames.pop_front();++overflow;}
    frames.push_back(std::move(f));
   }
  }catch(...){error=to_hresult();}
 }
 int available(){std::lock_guard lk(guard);return int(frames.size());}
 Direct3D11CaptureFrame pop(){
  std::lock_guard lk(guard);HR(error);
  if(frames.empty())return nullptr;
  auto frame=std::move(frames.front());frames.pop_front();return frame;
 }
 void clear(bool stop=false){
  std::lock_guard lk(guard);closed=stop;frames.clear();
 }
};
using Report=int(__stdcall*)(int,int,int,int);
long long stamp(long long frame){return (frame*10000000+FPS/2)/FPS;}
// The selected adapter scales and encodes the frame without staging it on the CPU.
// Only the recorder thread joins the Windows multimedia Capture task.
// No process-wide priority or system policy changes.
struct CaptureTask {
 HANDLE task=nullptr;
 explicit CaptureTask(bool active){
  DWORD index=0;
  if(active)task=AvSetMmThreadCharacteristicsW(L"Capture",&index);
 }
 ~CaptureTask(){if(task)AvRevertMmThreadCharacteristics(task);}
};
struct SurfaceWriter {
 Ptr<IMFDXGIDeviceManager> manager;
 Ptr<IMFByteStream> stream;
 Ptr<IMFMediaSink> sink;
 Ptr<IMFSinkWriter> writer;
 Ptr<IMFVideoSampleAllocatorEx> alloc;
 Ptr<ID3D11Texture2D> black;
 bool hardware=false; GUID encoder{};
 std::atomic<int> allocPeak{0};
 Ptr<IMFSample> pending;
 int pendingSlot=0;
 void flush(int nextSlot){
  if(!pending)return;
  // Fragmented MP4 uses sample durations. Include elapsed time even
  // when Windows stalls long enough for the scheduler to skip a slot.
  HR(pending->SetSampleDuration(stamp(nextSlot)-stamp(pendingSlot)));
  HR(writer->WriteSample(0,pending.get()));
  pending=nullptr;
 }
 ~SurfaceWriter(){writer=nullptr;if(sink)sink->Shutdown();if(stream)stream->Close();}
 void open(GPU& gpu,LPCWSTR file,int bitrate){
  UINT token;HR(MFCreateDXGIDeviceManager(&token,manager.put()));
  HR(manager->ResetDevice(gpu.dev.get(),token));
  Ptr<IMFAttributes> attr;HR(MFCreateAttributes(attr.put(),5));
  HR(attr->SetUnknown(MF_SINK_WRITER_D3D_MANAGER,manager.get()));
  HR(attr->SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS,TRUE));
  HR(attr->SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING,TRUE));
  HR(attr->SetUINT32(MF_LOW_LATENCY,TRUE));
  auto format=[](GUID codec){
   Ptr<IMFMediaType> f;HR(MFCreateMediaType(f.put()));
   HR(f->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));HR(f->SetGUID(MF_MT_SUBTYPE,codec));
   HR(f->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive));
   HR(MFSetAttributeSize(f.get(),MF_MT_FRAME_SIZE,W,H));
   HR(MFSetAttributeRatio(f.get(),MF_MT_FRAME_RATE,FPS,1));
   HR(MFSetAttributeRatio(f.get(),MF_MT_PIXEL_ASPECT_RATIO,1,1));
   HR(f->SetUINT32(MF_MT_YUV_MATRIX,MFVideoTransferMatrix_BT709));
   return f;
  };
  auto out=format(MFVideoFormat_H264),in=format(MFVideoFormat_NV12);
  HR(out->SetUINT32(MF_MT_AVG_BITRATE,bitrate*1000000));
  HR(out->SetUINT32(MF_MT_MPEG2_PROFILE,eAVEncH264VProfile_Main));
  HR(MFCreateFile(MF_ACCESSMODE_WRITE,MF_OPENMODE_FAIL_IF_EXIST,MF_FILEFLAGS_NONE,file,stream.put()));
  HR(MFCreateFMPEG4MediaSink(stream.get(),out.get(),nullptr,sink.put()));
  HR(MFCreateSinkWriterFromMediaSink(sink.get(),attr.get(),writer.put()));
  Ptr<IMFAttributes> enc;HR(MFCreateAttributes(enc.put(),4));
  HR(enc->SetUINT32(CODECAPI_AVEncMPVGOPSize,FPS));
  HR(enc->SetUINT32(CODECAPI_AVEncMPVDefaultBPictureCount,0));
  HR(enc->SetUINT32(CODECAPI_AVEncCommonQualityVsSpeed,0));
  HR(writer->SetInputMediaType(0,in.get(),enc.get()));
  Ptr<IMFTransform> transform;GUID category;
  HR(writer.as<IMFSinkWriterEx>()->GetTransformForStream(0,0,&category,transform.put()));
  Ptr<IMFAttributes> caps;HR(transform->GetAttributes(caps.put()));
  UINT32 aware=0;HR(caps->GetUINT32(MF_SA_D3D11_AWARE,&aware));
  if(!aware)throw hresult_error(MF_E_INVALIDMEDIATYPE);
  UINT32 chars=0;
  hardware=SUCCEEDED(caps->GetStringLength(MFT_ENUM_HARDWARE_URL_Attribute,&chars))&&chars!=0;
  caps->GetGUID(MFT_TRANSFORM_CLSID_Attribute,&encoder);
  HR(MFCreateVideoSampleAllocatorEx(IID_PPV_ARGS(alloc.put())));
  HR(alloc->SetDirectXManager(manager.get()));
  HR(alloc->InitializeSampleAllocatorEx(12,48,nullptr,in.get()));
  D3D11_TEXTURE2D_DESC desc;gpu.converted->GetDesc(&desc);
  vector<BYTE> dark(bytes,128);fill_n(dark.data(),W*H,16);
  D3D11_SUBRESOURCE_DATA init{dark.data(),UINT(W),UINT(bytes)};
  HR(gpu.dev->CreateTexture2D(&desc,&init,black.put()));
  HR(writer->BeginWriting());
 }
 void send(GPU& gpu,int slot,ID3D11Texture2D* source){
  flush(slot);
  auto began=now100();
  Ptr<IMFSample> sample;
  auto result=alloc->AllocateSample(sample.put());
  while(result==MF_E_SAMPLEALLOCATOR_EMPTY&&now100()-began<100000000){
   Sleep(3);result=alloc->AllocateSample(sample.put());
  }
  HR(result);
  int ms=int((now100()-began)/10000);
  if(ms>allocPeak.load())allocPeak=ms;
  Ptr<IMFMediaBuffer> buffer;HR(sample->GetBufferByIndex(0,buffer.put()));
  Ptr<ID3D11Texture2D> dest;
  HR(buffer.as<IMFDXGIBuffer>()->GetResource(IID_PPV_ARGS(dest.put())));
  gpu.ctx->CopyResource(dest.get(),source?source:black.get());
  HR(buffer->SetCurrentLength(bytes));
  HR(sample->SetSampleTime(stamp(slot)));
  pending=std::move(sample);pendingSlot=slot;
 }
};


// A D3D11 immediate context is multithread-protected at device setup.
// Capture never waits for the encoder. Initially buffer 800 ms of transient
// starvation on the 30 Hz surface path, plus one in-flight copy.
// At 1280x720 this uses about 33 MiB of NV12 textures.
struct SurfaceQueue {
 int capacity=24;
 static constexpr int limit=210;
 struct Job {int slot; bool hidden,fresh; Ptr<ID3D11Texture2D> texture;};
 std::mutex lock;
 std::condition_variable signal;
 std::deque<Job> pending;
 std::vector<Ptr<ID3D11Texture2D>> idle;
 std::thread worker;
 bool ending=false,hasPicture=false;
 std::atomic<HRESULT> error{S_OK};
 std::atomic<int> peak{0},encoded{0};
 int dropped=0;
 vector<pair<int,int>> gaps;
 int depth(){std::lock_guard guard(lock);return int(pending.size());}
 void start(GPU& gpu,SurfaceWriter& writer){
  D3D11_TEXTURE2D_DESC d{};gpu.converted->GetDesc(&d);
  idle.reserve(limit+1);
  for(int i=0;i<=capacity;i++){
   Ptr<ID3D11Texture2D> texture;
   HR(gpu.dev->CreateTexture2D(&d,nullptr,texture.put()));
   idle.push_back(std::move(texture));
  }
  worker=std::thread([this,&gpu,&writer,w=W,h=H,rate=FPS]{
   auto hr=RoInitialize(RO_INIT_MULTITHREADED);
   try{
    HR(hr);W=w;H=h;FPS=rate;bytes=w*h*3/2;
    CaptureTask encoderSchedule(true);
    int expectedSlot=0;
    for(;;){
     Job job{};
     {
      std::unique_lock guard(lock);
      signal.wait(guard,[&]{return ending||!pending.empty();});
      if(pending.empty())break;
      job=std::move(pending.front());pending.pop_front();
     }
     auto t=now100();
     writer.send(gpu,job.slot,job.texture.get());
     int ms=int((now100()-t)/10000);
     if(ms>peak.load())peak=ms;
     if(job.slot>expectedSlot)gaps.emplace_back(encoded.load(),job.slot-expectedSlot);
     expectedSlot=job.slot+1;
     ++encoded;
     if(job.texture){
      std::lock_guard guard(lock);
      idle.push_back(std::move(job.texture));
     }
    }
   }catch(...){error=to_hresult();}
   if(SUCCEEDED(hr))RoUninitialize();
  });
 }
 void push(GPU& gpu,int slot,bool hidden,bool picture,int& fresh){
  HR(error.load());
  if(hidden)hasPicture=false;
  else if(picture)hasPicture=true;
  Job job{slot,hidden,picture,nullptr};
  // Allocate one extra converted frame only during a backlog. Keep the
  // frame pool bounded and fall back to eviction if memory is tight.
  if(capacity<limit&&depth()>=capacity){
   MEMORYSTATUSEX ram{sizeof(MEMORYSTATUSEX)};
   if(GlobalMemoryStatusEx(&ram)&&ram.ullAvailPhys>=(capacity<72?1280ULL:capacity<120?2048ULL:3072ULL)*1024*1024){
    D3D11_TEXTURE2D_DESC desc{};gpu.converted->GetDesc(&desc);
    Ptr<ID3D11Texture2D> extra;
    if(SUCCEEDED(gpu.dev->CreateTexture2D(&desc,nullptr,extra.put()))){
     std::lock_guard guard(lock);idle.push_back(std::move(extra));++capacity;
    }
   }
  }
  {
   std::lock_guard guard(lock);
   if(pending.size()>=capacity){
    // Removing the head repeatedly makes one long freeze. Thin the
    // densest intervals instead, keeping both ends of the time window.
    // Prefer redundant pictures on ties and protect focus transitions.
    auto victim=pending.begin()+1;
    int best=INT_MAX;
    for(auto it=victim;it!=pending.end()-1;++it){
     const auto& left=*(it-1);
     const auto& right=*(it+1);
     const int span=right.slot-left.slot;
     const int score=span*2+int(it->fresh)
       +(it->hidden!=left.hidden?1000000:0);
     if(score<best){best=score;victim=it;}
    }
    if(victim->fresh)--fresh;
    if(victim->texture)idle.push_back(std::move(victim->texture));
    pending.erase(victim);++dropped;
   }
   if(hasPicture){
    job.texture=std::move(idle.back());
    idle.pop_back();
   }
  }
  if(job.texture)gpu.ctx->CopyResource(job.texture.get(),gpu.converted.get());
  {std::lock_guard guard(lock);pending.push_back(std::move(job));}
  signal.notify_one();
 }
 void finish(){
  if(!worker.joinable())return;
  {std::lock_guard guard(lock);ending=true;}
  signal.notify_one();worker.join();
 }
 ~SurfaceQueue(){finish();}
};

int run(HWND w,DWORD pid,LPCWSTR audio,HANDLE pipe,Report report,LPCWSTR file,int mbps){
 GraphicsCaptureItem item{nullptr};
 HR(get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>()->CreateForWindow(w,guid_of<GraphicsCaptureItem>(),put_abi(item)));
 auto size=item.Size();
 GPU gpu(file!=nullptr);gpu.configure(size.Width,size.Height);
 SurfaceWriter direct;if(file)direct.open(gpu,file,mbps);
 auto pool=Direct3D11CaptureFramePool::CreateFreeThreaded(gpu.device,DirectXPixelFormat::B8G8R8A8UIntNormalized,16,size);
 auto session=pool.CreateCaptureSession(item);session.IsCursorCaptureEnabled(false);
 if(auto pace=session.try_as<IGraphicsCaptureSession5>()){
  try{pace.MinUpdateInterval(TimeSpan{file?150000LL:0LL});}catch(hresult_error const&){}
 }
 auto event=std::make_shared<winrt::handle>(CreateEvent(nullptr,FALSE,FALSE,nullptr));
 auto incoming=std::make_shared<Inbox>();
 auto token=pool.FrameArrived([event,incoming](auto const& src,auto const&){incoming->arrive(src);SetEvent(event->get());});
 AudioPump sound;sound.start(audio,pid);
 SurfaceQueue video;if(file)video.start(gpu,direct);
 std::unique_ptr<Pipe> sink;if(!file)sink=std::make_unique<Pipe>(pipe);
 Buffer dark=std::make_shared<vector<BYTE>>(bytes,128);
 fill_n(dark->data(),W*H,16);
 std::array<Buffer,10> buffers;
 if(!file)for(auto& b:buffers)b=std::make_shared<vector<BYTE>>(bytes);
 Buffer last=dark;
 int raw=0,stale=0,notReady=0,backlog=0;
 int submitted=0,written=0,fresh=0,awayCount=0;
 int timeline=0,delivered=0,times[ring]={};
 // Allow extra time for GPU readback under contention at high rates.
 const int depth=file?1:(FPS>=50?ring:4);
 enum Slot{Absent,Picture,Black};
 Slot slots[ring]={};
 auto emit=[&](bool drain){
  int k=written%depth;
  if(file){
   video.push(gpu,times[k],slots[k]==Black,slots[k]==Picture,fresh);
   if(slots[k]==Picture)++fresh;
   if(slots[k]==Black)++awayCount;
   delivered=times[k]+1;++written;return;
  }
  const auto before=fresh,blackBefore=awayCount;
  if(slots[k]==Black){last=dark;++awayCount;}
  else if(slots[k]==Picture){
   // Quick Sync can spend several hundred milliseconds opening its first
   // stream. Allocate extra space only while starting, and free it as the
   // encoder drains the queue. Normal operation recycles the fixed pool.
   Buffer spare;
   for(auto& b:buffers)if(b.use_count()==1){spare=b;break;}
   if(!spare&&written<120&&H<=720)spare=std::make_shared<vector<BYTE>>(bytes);
   if(spare){
    auto& b=spare;
    if(gpu.read(k,b,drain)){last=b;++fresh;}
    else{
     // A just-completing GPU copy can miss the first poll by microseconds.
     SwitchToThread();
     if(gpu.read(k,b,false)){last=b;++fresh;}else ++notReady;
    }
   }
  }
  try{sink->push(last,written,times[k]);delivered=times[k]+1;}catch(...){fresh=before;awayCount=blackBefore;throw;}
  ++written;
 };
 CaptureTask schedule(file!=nullptr);
 session.StartCapture();
 // A few frames of lookahead allow variable display delivery without
 // blocking the game. This changes record processing delay, not PTS.
 const long long slack=file?1550000LL:(FPS>=50?450000LL:310000LL);
 long long base=0,started=now100(),acceptAfter=0,lastReport=0,latest=0;
 bool away=false;int fault=0;
 DXGI_ADAPTER_DESC adapter{};Ptr<IDXGIAdapter> adapterPtr;
 if(SUCCEEDED(gpu.dev.as<IDXGIDevice>()->GetAdapter(adapterPtr.put())))
  adapterPtr->GetDesc(&adapter);
 long long lastMetric=started;
 auto metric=[&](bool final){
  char msg[480];DWORD bytesSent;
  auto now=now100();
  auto age=latest&&!away?max(0LL,(now-latest)/10000):0LL;
  int len=sprintf_s(msg,"METRIC mode=%s fresh=%d encoded=%d queued=%d dropped=%d sendMs=%d allocMs=%d ageMs=%lld audioMs=%d pad=%lld skipped=%d hardware=%d vendor=%04X encoder=%08X final=%d\n",
   file?"surface":"pipe",fresh,file?video.encoded.load():written,video.depth(),video.dropped,
   video.peak.exchange(0),direct.allocPeak.exchange(0),age,sound.peak.exchange(0),sound.padded.load(),
   timeline-submitted,int(direct.hardware),adapter.VendorId,unsigned(direct.encoder.Data1),int(final));
  if(len>0)WriteFile(GetStdHandle(STD_OUTPUT_HANDLE),msg,len,&bytesSent,nullptr);
  lastMetric=now;
 };
 Direct3D11CaptureFrame next{nullptr};
 winrt::handle timer(CreateWaitableTimerExW(nullptr,nullptr,0x2,TIMER_ALL_ACCESS));
 try{for(;;){
  auto now=now100();
  HR(sound.error.load());HR(video.error.load());
  if(now-lastMetric>=10000000)metric(false);
  DWORD owner=0;GetWindowThreadProcessId(w,&owner);
  if(owner!=pid){fault=HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);break;}
  if(!base&&now-started>60000000){fault=HRESULT_FROM_WIN32(ERROR_TIMEOUT);break;}
  bool hidden=GetForegroundWindow()!=w||IsIconic(w)||!IsWindowVisible(w);
  bool changed=hidden!=away;
  if(changed){away=hidden;if(!away)acceptAfter=now;}
  if(changed||now-lastReport>=1000000){
   auto cmd=report(delivered,fresh,awayCount,away);
   lastReport=now;
   if(cmd==1)break;
   if(cmd==2){
    sound.origin=-1;next=nullptr;incoming->clear();
    do{Sleep(40);cmd=report(delivered,fresh,awayCount,away);}while(cmd==2);
    if(cmd==1)break;
    incoming->clear();acceptAfter=now100();if(base)base+=acceptAfter-now;sound.origin=base;continue;
   }
  }
  if(base){
   auto wait=base+stamp(timeline)+slack-now;
   if(wait>0){
    LARGE_INTEGER t;t.QuadPart=-wait;
    if(timer&&SetWaitableTimer(timer.get(),&t,0,nullptr,nullptr,FALSE))WaitForSingleObject(timer.get(),40);
    else Sleep(DWORD((wait+9999)/10000));
    continue;
   }
   // Avoid an endless queue of stale pictures if encoding falls behind.
   // Skip elapsed slots, retaining their duration on the preceding sample.
   // For direct 30 fps capture the input pool has room to absorb short
   // scheduling delays. Use those pictures in time order before skipping.
   if(submitted&&wait < -stamp(file?12:2)){
    auto elapsed=now-base-slack;
    timeline=max(timeline,int(elapsed*FPS/10000000));
   }
  }
  // When the producer is late, allow a short event-driven catch-up
  // within the current slot. Never delay a focus change or a backlog.
  // Under sustained encoder pressure discard obsolete captures before
  // conversion and move the output clock forward instead of queuing work.
  bool pressure=file&&video.depth()>=video.capacity-2;
  if(pressure&&base&&video.capacity>=SurfaceQueue::limit){
   auto elapsed=now-base-slack;
   timeline=max(timeline,int(elapsed*FPS/10000000));
  }
  if(!next)next=incoming->pop();
  if(!next&&base&&!away&&(file||FPS>=50)&&now<base+stamp(timeline)+slack+20000){
   ResetEvent(event->get());
   next=incoming->pop();
   if(!next){WaitForSingleObject(event->get(),2);next=incoming->pop();}
  }
  // WGC can deliver several frames at once. Keep a small reserve when
  // delivery thins out, and drain toward the target when it recovers.
  int supply=file?incoming->available()+(next?1:0):0;
  long long pickOffset=supply>=6?450000LL:supply>=4?180000LL:supply>=3?-100000LL:-500000LL;
  Direct3D11CaptureFrame selected{nullptr};
  for(int i=0;next&&i<16;i++){
   auto time=next.SystemRelativeTime().count();
   // WGC can hand us a cached frame timestamped before the audio client
   // started. Never turn that stale timestamp into leading silence.
   if(!base&&time>=max(acceptAfter,started)&&!away){
    base=time;sound.origin=base;
   }
   if(base&&time>base+stamp(timeline)+(file?920000:(FPS>=50?160000:5000000/FPS)))break;
   if(file&&selected&&latest>=base+stamp(timeline)+pickOffset)break;
   if(!file&&!pressure&&FPS>=50&&selected&&latest>=base+stamp(timeline)-stamp(1)-65000)break;
   ++raw;
   if(base&&time>=acceptAfter&&time>latest&&!away){
    latest=time;
    if(selected){selected.Close();++backlog;}
    selected=std::move(next);
   }else {next.Close();++stale;}
   next=incoming->pop();
  }
  if(!base){WaitForSingleObject(event->get(),15);continue;}
  auto k=submitted%depth;
  slots[k]=away?Black:Absent;
  if(selected){
   auto sz=selected.ContentSize();
   if(sz.Width>=320&&sz.Height>=200){
    if(sz.Width!=size.Width||sz.Height!=size.Height){
     selected.Close();if(next){next.Close();next=nullptr;}
     size=sz;gpu.configure(sz.Width,sz.Height);
     {
      std::lock_guard lk(incoming->guard);
      incoming->frames.clear();
      pool.Recreate(gpu.device,DirectXPixelFormat::B8G8R8A8UIntNormalized,16,size);
     }
    }else{
     try{gpu.submit(selected,k);slots[k]=Picture;}
     catch(hresult_error const& e){
      // The first WGC surface during restore can still have the minimized
      // texture dimensions. Do not send an old picture for a bad surface.
      if(e.code()!=E_INVALIDARG)throw;
      slots[k]=Black;
     }
     selected.Close();
    }
   }
  }
  times[k]=timeline++;
  ++submitted;
  if(submitted-written>=depth)emit(false);
  if(!sound.origin.load())sound.origin=base;
 }
 }catch(...){fault=to_hresult();}
 pool.FrameArrived(token);incoming->clear(true);next=nullptr;
 sound.finish(stamp(timeline));
 session.Close();pool.Close();
 if(!file)while(written<submitted)emit(true);
 video.finish();
 metric(true);
 if(sink)sink->finish();
 if(file){
  if(SUCCEEDED(video.error.load()))direct.flush(delivered);
  HR(direct.writer->Finalize());
  HR(video.error.load());
  // Pass the original presentation slots to the muxer. Some hardware
  // transforms replace discontinuous timestamps with a uniform clock.
  for(auto const& g:video.gaps){
   report(g.first,g.second,0,-1);
  }
 }
 char msg[180];DWORD sent;
 int len=sprintf_s(msg,"INPUT %d discarded=%d gpuBusy=%d backlog=%d overflow=%d skipped=%d\n",raw,stale,notReady,backlog,incoming->overflow,timeline-submitted);
 WriteFile(GetStdHandle(STD_OUTPUT_HANDLE),msg,len,&sent,nullptr);
 if((sink&&sink->broken)||!fresh)return -1;
 HR(sound.error.load());
 report(delivered,fresh,awayCount,away);
 return fault?fault:written;
}
}
extern "C" __declspec(dllexport) int __stdcall RecordPaced(HWND w,DWORD pid,LPCWSTR audio,HANDLE pipe,Report report,int fps,int height,LPCWSTR file,int mbps){
 if(height!=480&&height!=720&&height!=1080)return E_INVALIDARG;
 H=height;W=(height==480?854:height*16/9);bytes=W*H*3/2;
 if(fps!=30&&fps!=40&&fps!=50&&fps!=60)return E_INVALIDARG;
 FPS=fps;
 auto hr=RoInitialize(RO_INIT_MULTITHREADED);if(FAILED(hr))return hr;
 hr=MFStartup(MF_VERSION);if(FAILED(hr)){RoUninitialize();return hr;}
 int result;
 try{result=run(w,pid,audio,pipe,report,file,mbps);}catch(...){result=to_hresult();}
 MFShutdown();RoUninitialize();return result;
}
