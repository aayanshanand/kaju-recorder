using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// A recording has one owner until the final file has been verified and published.
// No startup scan is allowed to delete, move or overwrite old recordings.
internal static class Storage {
 internal const string CacheDirectory=@"H:\Kaju Recorder Cache";
 const long MiB=1024L*1024;
 static readonly string Session=Guid.NewGuid().ToString("N");

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool DeviceIoControl(SafeFileHandle handle,uint code,byte[] input,int inputSize,
                                    [Out] byte[] output,int outputSize,out int count,IntPtr overlapped);

 // IOCTL_STORAGE_QUERY_PROPERTY, StorageDeviceSeekPenaltyProperty. A volume
 // with unknown capabilities is never assumed to be a suitable cache device.
 static bool MatchesDrive(string root,bool seekPenalty){
  if(root.Length!=3||new DriveInfo(root).DriveType!=DriveType.Fixed)return false;
  using(var h=CreateFile(@"\\.\"+root.Substring(0,2),0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
   if(h.IsInvalid)return false;
   byte[] query=new byte[12],result=new byte[12];query[0]=7;
   int count;
   return DeviceIoControl(h,0x2d1400,query,query.Length,result,result.Length,out count,IntPtr.Zero)
    &&count>=9&&(result[8]!=0)==seekPenalty;
  }
 }
 static bool LocalCache(){
  return Directory.Exists(CacheDirectory)&&(File.GetAttributes(CacheDirectory)&FileAttributes.ReparsePoint)==0;
 }
 internal static bool HasRecovery(){
  try{
   if(LocalCache())foreach(string name in Directory.EnumerateFiles(CacheDirectory,"*.partial.mp4*"))return true;
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return false;
 }
 static string CachedName(string file){
  return Path.Combine(CacheDirectory,Path.GetFileNameWithoutExtension(file)+"."+Session+".partial.mp4");
 }
 internal static bool IsCached(string temp){
  return !String.IsNullOrEmpty(temp)&&String.Equals(Path.GetDirectoryName(temp),CacheDirectory,StringComparison.OrdinalIgnoreCase)
    &&temp.EndsWith("."+Session+".partial.mp4",StringComparison.OrdinalIgnoreCase);
 }
 internal static string Prepare(string file,bool enabled){
  string local=Path.ChangeExtension(file,"partial.mp4");
  if(File.Exists(file)||File.Exists(local))throw new IOException("This recording name is already in use.");
  if(!enabled)return local;
  try{
   string root=Path.GetPathRoot(CacheDirectory);
   if(!MatchesDrive(Path.GetPathRoot(file),true)||!MatchesDrive(root,false))return local;
   if(new DriveInfo(root).AvailableFreeSpace<2048*MiB)return local;
   Directory.CreateDirectory(CacheDirectory);
   if(!LocalCache())return local;
   // Probe write access without leaving a marker if worker startup fails.
   using(var test=new FileStream(Path.Combine(CacheDirectory,Guid.NewGuid().ToString("N")+".probe"),
          FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
   string temp=CachedName(file);
   if(!File.Exists(temp)&&!File.Exists(temp+".video.mp4")&&!File.Exists(temp+".audio.m4a"))return temp;
  }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
  return local;
 }

 // Called on a background task, after Stats.Verify has validated the muxed
 // recording. A failed copy leaves the complete source in the recovery folder.
 internal static void Publish(string temp,string file,IProgress<int> progress){
  if(!IsCached(temp)){
   if(!String.Equals(temp,Path.ChangeExtension(file,"partial.mp4"),StringComparison.OrdinalIgnoreCase))
    throw new IOException("Recording and destination do not match.");
   File.Move(temp,file);
   return;
  }
  if(!LocalCache()||!String.Equals(temp,CachedName(file),StringComparison.OrdinalIgnoreCase)
      ||(File.GetAttributes(temp)&FileAttributes.ReparsePoint)!=0)throw new IOException("Check the recording cache path.");
  if(File.Exists(file))throw new IOException("The destination exists. Your recording remains in the cache.");
  string staging=file+"."+Guid.NewGuid().ToString("N")+".copying";
  using(var src=new FileStream(temp,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan)){
   long size=src.Length;
   if(size<=0)throw new IOException("The recording is empty.");
   if(new DriveInfo(Path.GetPathRoot(file)).AvailableFreeSpace<size+128*MiB)
    throw new IOException("Destination drive is low on space. Your recording remains in the cache.");
   using(var dst=new FileStream(staging,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.SequentialScan))
   using(var sourceHash=SHA256.Create())
   using(var destHash=SHA256.Create()){
    byte[] block=new byte[1024*1024];
    int n,last=-1;
    for(int pass=0;pass<2;pass++){
     Stream input=pass==0?src:dst;
     SHA256 digest=pass==0?sourceHash:destHash;
     while((n=input.Read(block,0,block.Length))>0){
      if(pass==0)dst.Write(block,0,n);
      digest.TransformBlock(block,0,n,null,0);
      int percent=Math.Min(99,pass*50+(int)(input.Position*50/size));
      if(progress!=null&&percent!=last){last=percent;progress.Report(percent);}
     }
     digest.TransformFinalBlock(block,0,0);
     if(pass==0){dst.Flush(true);dst.Position=0;}
    }
    if(dst.Length!=size||!String.Equals(BitConverter.ToString(sourceHash.Hash),BitConverter.ToString(destHash.Hash),StringComparison.Ordinal))
     throw new IOException("Copy verification failed. Your recording remains in the cache.");
   }
   // Both paths are in the user's destination folder, so this is a rename.
   File.Move(staging,file);
  }
  try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
  if(progress!=null)progress.Report(100);
 }

 // No disk queries, file access or waits from the timing callback.
 internal sealed class SpaceWatch:IDisposable {
  readonly DriveInfo drive;
  readonly Timer timer;
  long available=long.MaxValue;
  int checking;
  internal SpaceWatch(string path){
   drive=new DriveInfo(Path.GetPathRoot(path));
   timer=new Timer(Check,null,0,1000);
  }
  void Check(object unused){
   if(Interlocked.Exchange(ref checking,1)!=0)return;
   try{Interlocked.Exchange(ref available,drive.AvailableFreeSpace);}
   catch(IOException){Interlocked.Exchange(ref available,0);}
   catch(UnauthorizedAccessException){Interlocked.Exchange(ref available,0);}
   finally{Interlocked.Exchange(ref checking,0);}
  }
  internal bool Low(long reserve){return Interlocked.Read(ref available)<reserve;}
  public void Dispose(){timer.Dispose();}
 }
}
