using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ScreenRecorderLib;
static class Engine {
 public static RecorderOptions Options(int h,int fps,int pid,bool mic,RecordingSourceBase src){
  var sources=new List<AudioSourceBase>();
  if(pid>0)sources.Add(new ProcessAudioSource(pid){IsAudioCaptureEnabled=true,Volume=1});
  if(mic)sources.Add(CaptureAudioSource.Default);
  return new RecorderOptions {
   SourceOptions=new SourceOptions{RecordingSources=new List<RecordingSourceBase>{src}},
   OutputOptions=new OutputOptions{RecorderMode=RecorderMode.Video,OutputFrameSize=new ScreenSize(h*16/9,h),Stretch=StretchMode.Uniform,IsVideoFramePreviewEnabled=false},
   VideoEncoderOptions=new VideoEncoderOptions{Quality=h==720&&fps==60?48:60,Framerate=fps,IsLowLatencyEnabled=false,IsFixedFramerate=!(h==720&&fps==60),IsHardwareEncodingEnabled=true,IsMp4FastStartEnabled=false,Bitrate=(h==720?8000000:h==900?11000000:15000000)*fps/60,Encoder=new H264VideoEncoder{BitrateMode=H264BitrateControlMode.Quality,EncoderProfile=H264Profile.Main}},
   AudioOptions=new AudioOptions{IsAudioEnabled=sources.Count>0,AudioSources=sources,Channels=AudioChannels.Stereo,Bitrate=AudioBitrate.bitrate_160kbps}
  };
 }
}





