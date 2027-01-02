using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class Package {
 internal const string App="Kaju Recorder.exe";
 internal static readonly string[] Files={
  "KajuPace.dll","Source/Pace.cpp","ScreenRecorderLib.dll","LICENSE","Readme.txt",
  "Source/Brand.png","Source/Build.cmd","Source/Controls.cs","Source/Engine.cs",
  "Source/Kaju.ico","Source/KajuRecorder.cs",
  "Source/Saved.wav","Source/Start.wav","Source/Stats.cs",
  "Source/Storage.cs","Source/Telemetry.cs","Source/Updates.cs","Source/Package.cs",App
 };
 static void Local(string path){
  if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
    throw new IOException("Linked update paths are not supported.");
 }
 internal static string Hash(byte[] bytes){
  using(var sha=SHA256.Create())return "sha256:"+BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
 }
 internal static void Stage(string dir,byte[] bytes,string digest,Version version){
  if(!String.Equals(Hash(bytes),digest,StringComparison.OrdinalIgnoreCase))
   throw new InvalidDataException("The download failed verification.");
  Directory.CreateDirectory(dir);Local(dir);
  Directory.CreateDirectory(Path.Combine(dir,"Source"));Local(Path.Combine(dir,"Source"));
  using(var z=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read)){
   long total=0;
   foreach(var name in Files){
    var e=z.GetEntry("Kaju Recorder/"+name);
    if(e==null||e.Length<=0||(total+=e.Length)>64*1024*1024)
     throw new InvalidDataException("Incomplete or oversized update.");
    using(var input=e.Open())
    using(var output=new FileStream(Path.Combine(dir,name),FileMode.CreateNew,FileAccess.Write)){
     input.CopyTo(output);
     if(output.Length!=e.Length)throw new InvalidDataException("Incomplete download.");
    }
   }
  }
  if(AssemblyName.GetAssemblyName(Path.Combine(dir,App)).Version!=version)
    throw new InvalidDataException("The program version does not match the release.");
 }
 // Touch only exact package files. Never enumerate the user's folder or replace settings.
 internal static void ReplaceFiles(string home,string stage,Action launch){
  Local(home);Local(stage);
  var source=Path.Combine(home,"Source");Directory.CreateDirectory(source);Local(source);
  var backup=Path.Combine(stage,"previous");Directory.CreateDirectory(backup);Local(backup);
  Directory.CreateDirectory(Path.Combine(backup,"Source"));Local(Path.Combine(backup,"Source"));
  var done=new List<string>();
  try{
   foreach(var name in Files){
    string dest=Path.Combine(home,name),from=Path.Combine(stage,name),old=Path.Combine(backup,name);
    Local(from);
    if(File.Exists(dest)){Local(dest);File.Move(dest,old);}
    done.Add(name);
    File.Copy(from,dest,false);
   }
   launch();
  }catch{
   bool broken=false;
   done.Reverse();
   foreach(string name in done){
    try{
     string dest=Path.Combine(home,name),old=Path.Combine(backup,name);
     if(File.Exists(dest))File.Delete(dest);
     if(File.Exists(old))File.Move(old,dest);
    }catch{broken=true;}
   }
   if(broken)throw new IOException("Recovery files were kept in "+backup);
   throw;
  }
 }
 internal static void Clear(string stage){
  // Only remove known payloads from our own uniquely named staging directory.
  try{
   if(!Directory.Exists(stage))return;
   Local(stage);
   var source=Path.Combine(stage,"Source");if(Directory.Exists(source))Local(source);
   foreach(string name in Files)File.Delete(Path.Combine(stage,name));
   if(Directory.Exists(source))Directory.Delete(source);
   Directory.Delete(stage);
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 internal static string Folder(string home,Guid id){return Path.Combine(home,".kaju-update-"+id.ToString("N"));}
 internal static int Finish(string[] args){
  Guid id;int pid;
  if(args.Length!=3||!Guid.TryParseExact(args[1],"N",out id)||!int.TryParse(args[2],out pid))return 1;
  string stage=Application.StartupPath,home=Directory.GetParent(stage).FullName;
  if(!String.Equals(stage,Folder(home,id),StringComparison.OrdinalIgnoreCase))return 1;
  string exe=Path.Combine(home,App);
  try{
   using(var parent=Process.GetProcessById(pid)){
    if(!String.Equals(parent.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))return 1;
    if(AssemblyName.GetAssemblyName(exe).Version>=Assembly.GetExecutingAssembly().GetName().Version)return 1;
    using(var ready=EventWaitHandle.OpenExisting("KajuReady"+id.ToString("N"))){ready.Set();}
    if(!parent.WaitForExit(30000))return 1;
   }
   ReplaceFiles(home,stage,delegate{
    var psi=new ProcessStartInfo(exe,"--updated "+id.ToString("N")+" "+Process.GetCurrentProcess().Id);
    psi.WorkingDirectory=home;psi.UseShellExecute=false;
    using(var process=Process.Start(psi)){
     if(process==null||process.WaitForExit(1200))throw new IOException("The new version could not start.");
    }
   });
   return 0;
  }catch(Exception e){
   MessageBox.Show("The update could not finish. "+e.Message,"Kaju Recorder");
   return 1;
  }
 }
 internal static void AfterRestart(string[] args){
  Guid id;int pid;
  if(args.Length!=3||!Guid.TryParseExact(args[1],"N",out id)||!int.TryParse(args[2],out pid))return;
  string dir=Folder(Application.StartupPath,id);
  ThreadPool.QueueUserWorkItem(delegate{
   try{
    using(var helper=Process.GetProcessById(pid)){
     if(!String.Equals(helper.MainModule.FileName,Path.Combine(dir,App),StringComparison.OrdinalIgnoreCase))return;
     // Keep the process handle open so ExitCode remains available after exit.
     var handle=helper.Handle;
     if(!helper.WaitForExit(30000)||helper.ExitCode!=0)return;
    }
    Local(dir);Clear(Path.Combine(dir,"previous"));Clear(dir);
   }catch(Exception){}
  });
 }
}
