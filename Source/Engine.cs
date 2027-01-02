using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ScreenRecorderLib;

static class Engine {
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
 static volatile bool pause,mute;

 [UnmanagedFunctionPointer(CallingConvention.StdCall)]
 delegate int Report(int frames,int fresh,int black,int hidden);
 [DllImport("KajuPace.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
 static extern int RecordPaced(IntPtr hwnd,int pid,string audio,IntPtr pipe,Report progress,int fps,int height,string surface,int mbps);
 static Process FF(string exe,string args){
  return Process.Start(new ProcessStartInfo(exe,"-hide_banner -v error -nostats -n "+args){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true});
 }
 // Streaming Matroska carries NV12 buffers with individual timestamps.
 // No extra compression or disk I/O before the hardware encoder.
 static byte[] Join(params byte[][] parts){
  using(var m=new MemoryStream()){foreach(var part in parts)m.Write(part,0,part.Length);return m.ToArray();}
 }
 static byte[] Big(int n){return new byte[]{(byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n};}
 static byte[] Tag(int id,params byte[][] parts){
  var value=Join(parts);
  int size=id>0xffffff?4:id>65535?3:id>255?2:1;
  byte[] key=new byte[size];Array.Copy(Big(id),4-size,key,0,size);
  return Join(key,Big(0x10000000|value.Length),value);
 }
 static byte[] Ascii(string s){return System.Text.Encoding.ASCII.GetBytes(s);}
 static void ClockHeader(Stream output,int fps,int height){
  int width=height==480?854:height*16/9;
  var ebml=Tag(0x1a45dfa3,Tag(0x4282,Ascii("matroska")),Tag(0x4287,Big(4)),Tag(0x4285,Big(2)));
  var segment=new byte[]{0x18,0x53,0x80,0x67,1,255,255,255,255,255,255,255};
  var info=Tag(0x1549a966,Tag(0x2ad7b1,Big(1000000)),Tag(0x4d80,Ascii("Kaju")),Tag(0x5741,Ascii("Kaju")));
  var bitmap=Join(BitConverter.GetBytes(40),BitConverter.GetBytes(width),BitConverter.GetBytes(height),
   new byte[]{1,0,12,0},Ascii("NV12"),BitConverter.GetBytes(width*height*3/2),new byte[16]);
  var video=Tag(0xe0,Tag(0xb0,Big(width)),Tag(0xba,Big(height)));
  var tracks=Tag(0x1654ae6b,Tag(0xae,Tag(0xd7,Big(1)),Tag(0x73c5,Big(1)),Tag(0x83,Big(1)),
   Tag(0x23e383,Big((1000000000+fps/2)/fps)),Tag(0x86,Ascii("V_MS/VFW/FOURCC")),Tag(0x63a2,bitmap),video));
  var bytes=Join(ebml,segment,info,tracks);
  output.Write(bytes,0,bytes.Length);output.Flush();
 }
 // Push more than the encoder's async depth before opening WGC or
 // starting the audio clock. The first real picture is forced to an IDR.
 static void Prime(Stream output,int fps,int height){
  int width=height==480?854:height*16/9;
  var black=new byte[width*height*3/2];
  for(int i=0;i<black.Length;i++)black[i]=(byte)(i<width*height?16:128);
  var cluster=Tag(0x1f43b675,Tag(0xe7,Big(0)),Tag(0xa3,new byte[]{129,0,0,128},black));
  for(int i=0;i<12;i++){
   Big((i*1000+fps/2)/fps).CopyTo(cluster,13);
   output.Write(cluster,0,cluster.Length);
  }
  output.Flush();
 }
 // Frame indices are zero based. Rebuild presentation times after queue
 // evictions so that a gap holds the preceding picture without shifting audio.
 static string GapSum(List<string> terms,int start,int count){
  if(count==1)return terms[start];
  int half=count/2;
  return "("+GapSum(terms,start,half)+"+"+GapSum(terms,start+half,count-half)+")";
 }
 static bool Quick(IntPtr hwnd,int pid,string path,int height,int fps,int mbps,bool audio,ManualResetEvent stop,Storage.SpaceWatch space){
  string ff=Stats.Tool();if(ff==null)return false;
  string video=path+".video.mp4",sound=path+".audio.m4a";
  if(File.Exists(video)||File.Exists(sound))throw new IOException("Temporary filename already in use.");
  int count=0,real=0,away=0,prev=0,prevReal=0,prevBlack=0;bool held=false,hidden=false;
  Process current=null;bool direct=false;var gaps=new List<string>();
     Report progress=delegate(int n,int fresh,int black,int awayNow){
      try{
       if(awayNow==-1){gaps.Add(fresh+@"*gte(N\,"+n+")");return 0;}
       count=n;real=fresh;away=black;
       if(hidden!=(awayNow!=0)){hidden=awayNow!=0;Say(hidden?"BLACK":"ACTIVE");}
       if(n>0&&fresh>0)Say("N "+n);
       if(n-prev>=fps*3){
        int live=n-prev-(black-prevBlack);
        if(live>=fps&&awayNow==0)Say("RATE "+(int)Math.Round((fresh-prevReal)*(double)fps/live));
        prev=n;prevReal=fresh;prevBlack=black;
       }
       if(stop.WaitOne(0)||(current!=null&&current.HasExited))return 1;
       {
        long reserve=192L*1024*1024;
        reserve+=n*(long)(mbps*1000000+192000)/(8*fps);
        if(space.Low(reserve)){Say("LOW");return 1;}
       }
       if(held!=pause){held=pause;Say(held?"PAUSED":"RESUMED");}
       return held?2:0;
      }catch{return 1;}
     };
  if(height==720&&fps==30){
   int code=RecordPaced(hwnd,pid,audio?sound:null,IntPtr.Zero,progress,fps,height,video,mbps);
   if(code>0||real>0){
    direct=true;Say("SURFACE");
    if(code<=0)Say("NOTICE Surface capture interrupted ("+code.ToString("X8")+").");
   }else{
    Say("FALLBACK "+code.ToString("X8"));
    if(stop.WaitOne(0))throw new IOException("Capture cancelled before the first frame.");
    if(File.Exists(video)&&new FileInfo(video).Length>65536)
     throw new IOException("Surface recording interrupted. Intermediate tracks retained.");
    File.Delete(video);File.Delete(sound);
   }
  }
  if(!direct)try{
   using(var encoder=FF(ff,"-f matroska -probesize 2048 -analyzeduration 0 -i pipe:0 -an -enc_time_base 1:"+fps+" -fps_mode vfr -c:v h264_qsv -preset veryfast -force_key_frames expr:eq(n,12) -forced_idr 1 -async_depth 4 -bf 0 -g "+(2*fps)+" -movflags +frag_keyframe+empty_moov+default_base_moof -frag_duration 1000000 -flush_packets 1 -b:v "+mbps+"M -colorspace bt709 -color_primaries bt709 -color_trc bt709 \""+video+"\"")){
    int rc=0;
    try{
     var input=(FileStream)encoder.StandardInput.BaseStream;
     ClockHeader(input,fps,height);
     Prime(input,fps,height);
     current=encoder;
     rc=RecordPaced(hwnd,pid,audio?sound:null,input.SafeFileHandle.DangerousGetHandle(),progress,fps,height,null,mbps);
     GC.KeepAlive(input);
    }finally{
     try{encoder.StandardInput.Close();}catch(IOException){}
     if(!encoder.WaitForExit(15000)){encoder.Kill();throw new IOException("Hardware encoder timed out.");}
    }
    if(encoder.ExitCode!=0||rc<=0){
     if(!stop.WaitOne(0)&&real==0){
      File.Delete(video);File.Delete(sound);return false;
     }
     if(encoder.ExitCode==0&&real>0&&File.Exists(video)&&(!audio||File.Exists(sound)))
      Say("NOTICE Capture interrupted ("+rc.ToString("X8")+").");
     else throw new IOException("Quick Sync stopped ("+rc.ToString("X8")+"). Intermediate tracks kept.");
    }
   }
  }catch(DllNotFoundException){return false;}
  catch(IOException){
   // A driver or an FFmpeg build can reject Quick Sync during startup.
   // Never restart a capture after any game frames have been accepted.
   if(count>0||stop.WaitOne(0)||File.Exists(sound))throw;
   if(File.Exists(video))File.Delete(video);
   return false;
  }
  if(!stop.WaitOne(0))Say("AUTO");
  Say("FINISH");
  {
   string tracks=audio?" -i \""+sound+"\" -map 0:v:0 -map 1:a:0 -shortest":" -map 0:v:0";
   string timing="",filterPath=null;
   try{
   if(direct&&gaps.Count>0){
    string filter="setts=ts=round((N+"+GapSum(gaps,0,gaps.Count)+")/("+fps+"*TB))";
    if(filter.Length<20000)timing=" -bsf:v \""+filter+"\"";
    else{
     filterPath=Path.GetTempFileName();
     File.WriteAllText(filterPath,filter,System.Text.Encoding.ASCII);
     timing=" -/bsf:v \""+filterPath+"\"";
    }
    Say("RETIME "+gaps.Count);
   }
   using(var mux=FF(ff,(direct?"":"-ss "+(12.0/fps).ToString("0.########",System.Globalization.CultureInfo.InvariantCulture))+" -i \""+video+"\""+tracks+timing+" -c copy \""+path+"\"")){
    mux.StandardInput.Close();
    long last=-1;var idle=Stopwatch.StartNew();
    while(!mux.WaitForExit(1000)){
     long size=File.Exists(path)?new FileInfo(path).Length:0;
     if(size!=last){last=size;idle.Restart();Say("MUX "+size);}
     if(idle.ElapsedMilliseconds>60000){mux.Kill();throw new IOException("No mux progress for 60 seconds. Separate tracks kept.");}
    }
    if(mux.ExitCode!=0)throw new IOException("Could not combine tracks. Separate tracks kept.");
   }
   }finally{if(filterPath!=null)try{File.Delete(filterPath);}catch(IOException){}}
  }
  Say("PACE "+real+" "+(count-away)+" "+away);
  return true;
 }

 static void Say(string s){Console.WriteLine(s);}
 internal static int Capture(IntPtr hwnd,int pid,string path,int height,int fps,int mbps,bool audio,bool mic,bool hardware,bool cursor,ManualResetEvent stop){
  int width=height==480?854:height*16/9;
  bool val=hwnd!=IntPtr.Zero;
  using(var space=new Storage.SpaceWatch(path)){
  if(val&&hardware&&!mic){
   // The WinForms entry point is STA. WGC and WASAPI run on a separate MTA.
   Exception failurePaced=null;bool recorded=false;
   var captureThread=new Thread(delegate(){
    try{recorded=Quick(hwnd,pid,path,height,fps,mbps,audio,stop,space);}
    catch(Exception ex){failurePaced=ex;}
   });
   captureThread.SetApartmentState(ApartmentState.MTA);
   captureThread.Start();captureThread.Join();
   if(failurePaced!=null)throw failurePaced;
   if(recorded)return 0;
   if(stop.WaitOne(0)||GetForegroundWindow()!=hwnd)throw new IOException("Return to the game and try again.");
   Say("STANDARD");
  }
  RecordingSourceBase src=val?(RecordingSourceBase)new WindowRecordingSource{Handle=hwnd,IsCursorCaptureEnabled=false}:DisplayRecordingSource.MainMonitor;
  if(!val)((DisplayRecordingSource)src).IsCursorCaptureEnabled=cursor;
  var sources=new List<AudioSourceBase>();
  if(audio)sources.Add(val?(AudioSourceBase)new ProcessAudioSource(pid){IsAudioCaptureEnabled=true,Volume=1}:LoopbackAudioSource.Default);
  var input=mic?CaptureAudioSource.Default:null;
  if(mic)sources.Add(input);
  var opt=new RecorderOptions{
   SourceOptions=new SourceOptions{RecordingSources=new List<RecordingSourceBase>{src}},
   OutputOptions=new OutputOptions{RecorderMode=RecorderMode.Video,OutputFrameSize=new ScreenSize(width,height),Stretch=StretchMode.Uniform,IsVideoFramePreviewEnabled=false},
   VideoEncoderOptions=new VideoEncoderOptions{Framerate=fps,IsHardwareEncodingEnabled=hardware,IsFixedFramerate=true,IsLowLatencyEnabled=true,IsThrottlingDisabled=true,IsFragmentedMp4Enabled=false,IsMp4FastStartEnabled=false,Bitrate=mbps*1000000,Encoder=new H264VideoEncoder{BitrateMode=H264BitrateControlMode.CBR,EncoderProfile=H264Profile.Main}},
   AudioOptions=new AudioOptions{IsAudioEnabled=sources.Count>0,AudioSources=sources,Channels=AudioChannels.Stereo,Bitrate=AudioBitrate.bitrate_160kbps}
  };
  bool ok=false,held=false,muted=false,black=false;
  string failure=null;
  var done=new ManualResetEvent(false);
  var r=Recorder.CreateRecorder(opt);
  r.OnRecordingComplete+=(s,e)=>{ok=true;done.Set();};
  r.OnRecordingFailed+=(s,e)=>{Say("ERROR "+e.Error);done.Set();};
  r.Record(path);
  long next=0;var sw=Stopwatch.StartNew();
  while(!done.WaitOne(0)&&!stop.WaitOne(val?15:100)){
   if(val){
    int owner;
    if(!IsWindow(hwnd)||GetWindowThreadProcessId(hwnd,out owner)==0||owner!=pid){Say("NOTICE Game window closed or replaced.");break;}
    bool away=GetForegroundWindow()!=hwnd||IsIconic(hwnd)||!IsWindowVisible(hwnd);
    if(away!=black&&r.Status==RecorderStatus.Recording&&r.CurrentFrameNumber>0){
     src.IsVideoCaptureEnabled=!away;if(!r.GetDynamicOptionsBuilder().SetUpdatedRecordingSource(src).Apply()){failure="Could not change window visibility. Capture stopped.";break;}
     black=away;Say(black?"BLACK":"ACTIVE");
    }
   }
   if(pause!=held){if(held)r.Resume();else r.Pause();held=!held;Say(held?"PAUSED":"RESUMED");}
   if(input!=null&&mute!=muted){
    input.Volume=muted?1:0;
    if(r.GetDynamicOptionsBuilder().SetUpdatedAudioSource(input).Apply()){muted=!muted;Say(muted?"MUTED":"UNMUTED");}
    else mute=muted;
   }
   if(sw.ElapsedMilliseconds>=next){
    next=sw.ElapsedMilliseconds+500;
    if(r.CurrentFrameNumber>0)Say("N "+r.CurrentFrameNumber);
    if(sw.ElapsedMilliseconds>14000&&r.CurrentFrameNumber==0)break;
    if(space.Low(128L*1024*1024)){Say("LOW");break;}
   }
  }
  Say("FINISH");if(!done.WaitOne(0)){r.Stop();if(!done.WaitOne(30000))throw new IOException("The encoder did not finish. The partial file was kept.");}
  GC.KeepAlive(r);
  if(failure!=null)Say((ok?"NOTICE ":"ERROR ")+failure);
  return ok?0:1;
  }
 }

 internal static int Run(string[] a){
  Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new System.Text.UTF8Encoding(false)){AutoFlush=true});
  // The worker owns capture and never has access to the device report.
  int pid=int.Parse(a[1]),h=int.Parse(a[3]),fps=int.Parse(a[4]),mb=int.Parse(a[5]);
  if((h!=480&&h!=720&&h!=1080)||(fps!=30&&fps!=40&&fps!=50&&fps!=60)||mb<1||mb>50)throw new ArgumentException("Unsupported preset.");
  IntPtr target=IntPtr.Zero;
  if(pid!=0){
   target=KajuRecorder.Target(pid,false);
   if(GetForegroundWindow()!=target)throw new IOException("Focus Valorant and press Start again.");
  }
  var stop=new ManualResetEvent(false);
  var listener=new Thread(delegate(){
   try{string command;while((command=Console.ReadLine())!=null){
    if(command=="stop")break;
    if(command=="pause")pause=true;
    if(command=="resume")pause=false;
    if(command=="mute")mute=true;
    if(command=="unmute")mute=false;
   }}finally{stop.Set();}
  });listener.IsBackground=true;listener.Start();
  if(!File.Exists(a[2])&&Capture(target,pid,a[2],h,fps,mb,a[6]=="1",a[7]=="1",a[8]=="1",a[9]=="1",stop)==0){
   Say("DONE");return 0;
  }
  return 1;
 }
}
