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
 long long written=0;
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
 ~Sound(){if(client)client->Stop();}
 void send(const BYTE* data,int n){
  Ptr<IMFMediaBuffer> buf;HR(MFCreateMemoryBuffer(n*4,buf.put()));
  BYTE* dest;HR(buf->Lock(&dest,nullptr,nullptr));if(data)memcpy(dest,data,n*4);else memset(dest,0,n*4);
  HR(buf->Unlock());HR(buf->SetCurrentLength(n*4));
  Ptr<IMFSample> sample;HR(MFCreateSample(sample.put()));HR(sample->AddBuffer(buf.get()));
  HR(sample->SetSampleTime(ticks(written)));HR(sample->SetSampleDuration(ticks(written+n)-ticks(written)));
  HR(writer->WriteSample(stream,sample.get()));written+=n;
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
  pad(frames(now)-9600);
 }
 void finish(long long duration){if(capture)pad(frames(duration));}
};
