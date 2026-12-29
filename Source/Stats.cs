using System;
using System.IO;
using System.Text;
static class Stats {
 static uint U(BinaryReader r){uint n=0;for(int i=0;i<4;i++)n=n*256+r.ReadByte();return n;}
 static long Wide(BinaryReader r){return ((long)U(r)<<32)+U(r);}
 static double Read(BinaryReader r,long end,int depth){
  var s=r.BaseStream;bool video=false;double seconds=0;uint count=0;
  while(s.Position+8<=end && depth<9){
   long start=s.Position,len=U(r);string type=Encoding.ASCII.GetString(r.ReadBytes(4));
   if(len==1)len=Wide(r);if(len==0)len=end-start;
   if(len<s.Position-start||len>end-start)break;
   long next=start+len;
   if(type=="moov"||type=="trak"||type=="mdia"){
    double result=Read(r,next,depth+1);if(result>0)return result;
   }else if(type=="mdhd"){
    bool wide=r.ReadByte()==1;s.Position+=wide?19:11;double scale=U(r);seconds=(wide?Wide(r):U(r))/scale;
   }else if(type=="hdlr"){s.Position+=8;video=U(r)==0x76696465;}
   else if(type=="minf"||type=="stbl"){count=(uint)Read(r,next,depth+1);}
   else if(type=="stsz"){s.Position+=8;return U(r);}
   s.Position=next;
  }
  if(depth>=4)return count;
  return video&&seconds>0?count/seconds:0;
 }
 public static double Average(string path){try{using(var r=new BinaryReader(File.OpenRead(path)))return Read(r,r.BaseStream.Length,0);}catch{return 0;}}
}
