using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ScreenRecorderLib;
// FFmpeg is an optional, separately installed program. Only converted frames enter stdin.
sealed class HybridEncoder : IDisposable {
 Process encoder;
 readonly string exe,output,video,audio;
 readonly int frameSize;
 readonly bool hasAudio;
 readonly List<string> parts=new List<string>();
 readonly string encode;
 bool split;
 public void ResumeVideo(){split=true;}
 [System.Runtime.InteropServices.DllImport("kernel32.dll")]
 static extern bool WriteFile(Microsoft.Win32.SafeHandles.SafeFileHandle handle,IntPtr data,int count,out int written,IntPtr overlapped);
 public static string Find(){
  string local=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ffmpeg.exe");
  if(File.Exists(local))return local;
  foreach(var target in new[]{EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine,EnvironmentVariableTarget.Process})
   foreach(var dir in (Environment.GetEnvironmentVariable("PATH",target)??"").Split(';')){
    try{
     string root=Environment.ExpandEnvironmentVariables(dir.Trim('"'));
     if(!Path.IsPathRooted(root)||root.StartsWith(@"\\"))continue;
     string path=Path.Combine(root,"ffmpeg.exe");
     if(File.Exists(path))return path;
    }catch(ArgumentException){}
   }
  return null;
 }
 public string AudioPath {get{return audio;}}
 Process Start(string args){
  var p=Process.Start(new ProcessStartInfo(exe,"-hide_banner -loglevel error -nostats -n "+args){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true});
  try{p.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
  return p;
 }
 public HybridEncoder(string path,int w,int h,bool game){
  exe=Find();if(exe==null)throw new IOException("Install FFmpeg or choose Hardware in Custom.");
  output=path;hasAudio=game;video=path+".video.mp4";parts.Add(video);audio=path+".audio.m4a";
  frameSize=w*h*3/2;
  encode="-f rawvideo -pixel_format nv12 -video_size "+w+"x"+h+
   " -probesize 32 -analyzeduration 0 -framerate 1000 -use_wallclock_as_timestamps 1 -i pipe:0 -an -fps_mode vfr -enc_time_base 1:1000 -c:v libx264 -preset ultrafast -tune zerolatency -threads 2 -crf 23 -g 120 -colorspace bt709 ";
  encoder=Start(encode+"\""+video+"\"");
 }
 public int Push(IntPtr p,int n){
  try{
   if(n!=frameSize)return 0;
   if(split){
    Finish(encoder);encoder.Dispose();
    string next=output+".part"+parts.Count+".mp4";
    encoder=Start(encode+"\""+next+"\"");parts.Add(next);split=false;
   }
   var pipe=(FileStream)encoder.StandardInput.BaseStream;int written;
   if(!WriteFile(pipe.SafeFileHandle,p,n,out written,IntPtr.Zero)||written!=n)return 0;
   return 1;
  }catch(Exception){return 0;}
 }
 static void Finish(Process p){
  p.StandardInput.Close();
  if(!p.WaitForExit(25000)){p.Kill();throw new IOException("FFmpeg timed out.");}
  if(p.ExitCode!=0)throw new IOException("FFmpeg failed. Check free disk space or use Hardware.");
 }
 public void Save(){
  Finish(encoder);
  if(!hasAudio&&parts.Count==1){File.Move(video,output);return;}
  string list=output+".segments.txt";
  string input="-i \""+video+"\"";
  if(parts.Count>1){
   using(var stream=new FileStream(list,FileMode.CreateNew,FileAccess.Write))
   using(var text=new StreamWriter(stream,new System.Text.UTF8Encoding(false)))
    foreach(string part in parts)text.WriteLine("file '"+Path.GetFileName(part)+"'");
   input="-f concat -safe 1 -i \""+list+"\"";
  }
  using(var mux=Start(input+(hasAudio?" -i \""+audio+"\" -map 0:v -map 1:a":" -map 0:v")+" -c copy \""+output+"\""))Finish(mux);
  if(Stats.Average(output)>0)try{
   foreach(string part in parts)File.Delete(part);
   if(hasAudio)File.Delete(audio);
   if(parts.Count>1)File.Delete(list);
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 public void Dispose(){
  try{if(!encoder.HasExited)Finish(encoder);}catch{}finally{encoder.Dispose();}
 }
}
static class Engine {
 public static RecorderOptions Options(int width,int h,int fps,int pid,bool mic,RecordingSourceBase src){
  var sources=new List<AudioSourceBase>();
  if(pid>0)sources.Add(new ProcessAudioSource(pid){IsAudioCaptureEnabled=true,Volume=1});
  if(mic)sources.Add(CaptureAudioSource.Default);
  return new RecorderOptions {
   SourceOptions=new SourceOptions{RecordingSources=new List<RecordingSourceBase>{src}},
   OutputOptions=new OutputOptions{RecorderMode=RecorderMode.Video,OutputFrameSize=new ScreenSize(width,h),Stretch=StretchMode.Uniform,IsVideoFramePreviewEnabled=false},
   VideoEncoderOptions=new VideoEncoderOptions{Quality=h==720&&fps==60?48:60,Framerate=fps,IsLowLatencyEnabled=false,IsFixedFramerate=!(h==720&&fps==60),IsHardwareEncodingEnabled=true,IsMp4FastStartEnabled=false,Bitrate=(h==720?8000000:h==900?11000000:15000000)/60*fps,Encoder=new H264VideoEncoder{BitrateMode=H264BitrateControlMode.Quality,EncoderProfile=H264Profile.Main}},
   AudioOptions=new AudioOptions{IsAudioEnabled=sources.Count>0,AudioSources=sources,Channels=AudioChannels.Stereo,Bitrate=AudioBitrate.bitrate_160kbps}
  };
 }
}





