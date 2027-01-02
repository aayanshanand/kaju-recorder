using System;
using System.IO;
using System.Diagnostics;
using System.Text;

static class Stats {
 class Track {public double duration,scale;public uint longest;public uint count;public string type;}
 static uint U(BinaryReader r){uint n=0;for(int i=0;i<4;i++)n=n*256+r.ReadByte();return n;}
 static long Wide(BinaryReader r){return ((long)U(r)<<32)+U(r);}
 static string Tag(BinaryReader r){return Encoding.ASCII.GetString(r.ReadBytes(4));}
 static void Walk(BinaryReader r,long end,Track t,Track video,Track audio,int depth){
  if(depth>8)throw new InvalidDataException();
  var s=r.BaseStream;
  while(s.Position+8<=end){
   long start=s.Position,len=U(r);string kind=Tag(r);
   if(len==1)len=Wide(r);if(len==0)len=end-start;
   if(len<s.Position-start||len>end-start)throw new InvalidDataException("Incomplete MP4 data.");
   long next=start+len;
   if(kind=="trak"){
    var tr=new Track();Walk(r,next,tr,video,audio,depth+1);
    var dest=tr.type=="vide"?video:tr.type=="soun"?audio:null;
    if(dest!=null){dest.duration=tr.duration;dest.count=tr.count;dest.scale=tr.scale;dest.longest=tr.longest;}
   }else if(kind=="moov"||kind=="mdia"||kind=="minf"||kind=="stbl")Walk(r,next,t,video,audio,depth+1);
   else if(t!=null&&kind=="mdhd"){
    bool wide=r.ReadByte()==1;s.Position+=wide?19:11;double scale=U(r);t.scale=scale;
    if(scale>0)t.duration=(wide?Wide(r):U(r))/scale;
   }else if(t!=null&&kind=="hdlr"){s.Position+=8;t.type=Tag(r);}
   else if(t!=null&&kind=="stsz"){s.Position+=8;t.count=U(r);}
   else if(t!=null&&kind=="stts"){
    s.Position+=4;uint entries=U(r);
    if(entries>(next-s.Position)/8)throw new InvalidDataException("Invalid timing data.");
    for(uint j=0;j<entries;j++){U(r);t.longest=Math.Max(t.longest,U(r));}
   }
   s.Position=next;
  }
 }
 internal static string Tool(){
  foreach(var dir in (AppDomain.CurrentDomain.BaseDirectory+";"+Environment.GetEnvironmentVariable("PATH")).Split(';')){
   try{if(dir.Length<3||dir[1]!=':'||!Path.IsPathRooted(dir))continue;
    string file=Path.Combine(dir,"ffmpeg.exe");if(File.Exists(file))return file;
   }catch(ArgumentException){}
  }
  return null;
 }
 static void Decode(string exe,string file,string seek){
  var psi=new ProcessStartInfo(exe,"-nostdin -v error -xerror -threads 2 "+seek+" -i \""+file+"\" -map 0:v:0 -frames:v 2 -an -f null -"){CreateNoWindow=true,UseShellExecute=false};
  using(var p=Process.Start(psi)){
   if(!p.WaitForExit(18000)){p.Kill();throw new IOException("Playback check timed out.");}
   if(p.ExitCode!=0)throw new IOException("Video could not be decoded.");
  }
 }
 public static double Verify(string file,bool audio){int ignored;return Verify(file,audio,out ignored);}
 public static double Verify(string file,bool audio,out int gap){
  double ignored;return Verify(file,audio,out gap,out ignored);
 }
 public static double Verify(string file,bool audio,out int gap,out double duration){
  var v=new Track();var a=new Track();
  using(var r=new BinaryReader(File.OpenRead(file)))Walk(r,r.BaseStream.Length,null,v,a,0);
  if(v.duration<=0||v.count<2)throw new IOException("No usable video frames arrived.");
  if(audio&&(a.count==0||a.duration<=0))throw new IOException("Missing audio track.");
  if(a.count>0&&Math.Abs(v.duration-a.duration)>.35)throw new IOException("Audio and video lengths disagree.");
  string exe=Tool();
  if(exe!=null){Decode(exe,file,"");if(v.duration>2)Decode(exe,file,"-sseof -1");}
  gap=(int)Math.Round(v.longest*1000.0/v.scale);
  duration=v.duration;
  return v.count/v.duration;
 }
}
