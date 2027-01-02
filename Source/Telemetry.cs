using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

// Only this background thread touches native telemetry. No driver installation,
// elevation, overlay, frame hook, process memory access or system setting change.
internal sealed class Telemetry : IDisposable {
 readonly int pid;
 readonly ManualResetEvent stop=new ManualResetEvent(false);
 int disposed;
 readonly Stopwatch clock=Stopwatch.StartNew();
 sealed class Reading {
  internal int cpu=-1,gpu=-1;
  internal double fps=-1;
  internal string summary="Measuring...",details="Measuring system load...",log="Measuring";
  internal long time;
 }
 volatile Reading latest=new Reading();
 static readonly Reading stale=new Reading{summary="Metrics unavailable",details="Live metrics unavailable",log="unavailable"};
 Reading Sample{get{Reading x=latest;return clock.ElapsedMilliseconds-x.time>4500?stale:x;}}
 internal string Summary{get{return Sample.summary;}}
 internal string Details{get{return Sample.details;}}
 internal string LogLine{get{return Sample.log;}}
 internal int CpuPercent{get{return Sample.cpu;}}
 internal int GpuPercent{get{return Sample.gpu;}}
 internal double GameFps{get{return Sample.fps;}}
 internal Telemetry(int gamePid){
  pid=gamePid;
  new Thread(Run){IsBackground=true,Name="Kaju metrics",Priority=ThreadPriority.BelowNormal}.Start();
 }
 public void Dispose(){lock(stop){if(disposed==0){disposed=1;stop.Set();}}}
 [StructLayout(LayoutKind.Sequential)] struct Memory {
  public uint Size,Load; public ulong Total,Free,TotalPage,FreePage,Virtual,FreeVirtual,Extended;
 }
 [StructLayout(LayoutKind.Sequential)] struct Battery {
  public byte Ac,Flags,Percent,Saver;public int Remaining,Full;
 }
 [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
 [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Memory m);
 [DllImport("kernel32.dll")]static extern bool GetSystemPowerStatus(out Battery b);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
 [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]static extern IntPtr GetProcAddress(IntPtr lib,string name);
 [DllImport("kernel32.dll")]static extern bool FreeLibrary(IntPtr lib);
 abstract class Native : IDisposable {
  IntPtr lib;
  protected void Open(string absolutePath){
   if(!Path.IsPathRooted(absolutePath)||!File.Exists(absolutePath))throw new FileNotFoundException();
   lib=LoadLibraryEx(absolutePath,IntPtr.Zero,0x900); // module directory and System32 only
   if(lib==IntPtr.Zero)throw new DllNotFoundException();
  }
  protected T Fn<T>(string name) where T:class{
   IntPtr proc=GetProcAddress(lib,name);
   return proc==IntPtr.Zero?null:Marshal.GetDelegateForFunctionPointer(proc,typeof(T)) as T;
  }
  protected abstract void Close();
  public void Dispose(){
   if(lib!=IntPtr.Zero){try{Close();}catch{}finally{FreeLibrary(lib);lib=IntPtr.Zero;}}
  }
 }
 // Optional Intel PresentMon API 2.x via an already installed shared service.
 // Dynamic query = PM_METRIC_PRESENTED_FPS / PM_STAT_AVG for the selected PID.
 // Count the busiest swap chain, never sum menus with rendered game frames.
 sealed class Presents : Native {
  [StructLayout(LayoutKind.Sequential)] struct Element{
   public uint Metric,Statistic,Device,Index;public ulong Offset,Size;
  }
  delegate int OpenSession(out IntPtr session);
  delegate int CloseHandle(IntPtr h);
  delegate int Track(IntPtr session,int target);
  delegate int Register(IntPtr session,out IntPtr query,ref Element e,ulong count,double window,double offset);
  delegate int Poll(IntPtr query,int target,[Out] double[] data,ref uint count);
  IntPtr session,query;
  Track untrack;
  CloseHandle end,free;
  Poll poll;
  int target;
  readonly double[] values=new double[16];
  internal void Begin(int gamePid){
   if(gamePid<=0)return;
   string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Intel","PresentMonSharedService","PresentMonAPI2.dll");
   if(!File.Exists(path)||FileVersionInfo.GetVersionInfo(path).FileMajorPart!=2)return;
   Open(path);
   end=Fn<CloseHandle>("pmCloseSession");untrack=Fn<Track>("pmStopTrackingProcess");
   free=Fn<CloseHandle>("pmFreeDynamicQuery");poll=Fn<Poll>("pmPollDynamicQuery");
   var start=Fn<OpenSession>("pmOpenSession");var track=Fn<Track>("pmStartTrackingProcess");
   var register=Fn<Register>("pmRegisterDynamicQuery");
   if(end==null||untrack==null||free==null||poll==null||start==null||track==null||register==null)return;
   IntPtr s;if(start(out s)!=0)return;session=s;
   if(track(session,gamePid)!=0)return;target=gamePid;
   var e=new Element{Metric=12,Statistic=1};
   IntPtr q;if(register(session,out q,ref e,1,1000,0)!=0)return;
   query=q;
   if(e.Size!=8||e.Offset!=0)poll=null;
  }
  internal double Read(){
   if(query==IntPtr.Zero||poll==null)return -1;
   uint n=(uint)values.Length;
   if(poll(query,target,values,ref n)!=0||n>values.Length)return -1;
   double peak=-1;
   for(int i=0;i<n;i++)if(values[i]>0&&values[i]<5000)peak=Math.Max(peak,values[i]);
   return peak;
  }
  protected override void Close(){
   if(query!=IntPtr.Zero)free(query);
   if(target>0)untrack(session,target);
   if(session!=IntPtr.Zero)end(session);
  }
 }
 sealed class Nvidia : Native {
  delegate int Command();
  delegate int Adapter(uint index,out IntPtr device);
  delegate int Util(IntPtr device,out ulong value); // two consecutive unsigned 32-bit percentages
  delegate int Temp(IntPtr device,uint sensor,out uint value);
  delegate int Power(IntPtr device,out uint milliwatts);
  IntPtr device;Command shutdown;Util activity,limits;Temp temp;Power power;
  internal void Begin(){
   Open(Path.Combine(Environment.SystemDirectory,"nvml.dll"));
   var start=Fn<Command>("nvmlInit_v2");var finish=Fn<Command>("nvmlShutdown");
   var get=Fn<Adapter>("nvmlDeviceGetHandleByIndex_v2");
   if(start==null||finish==null||get==null||start()!=0)return;
   shutdown=finish;
   IntPtr d;if(get(0,out d)!=0)return;device=d;
   activity=Fn<Util>("nvmlDeviceGetUtilizationRates");
   limits=Fn<Util>("nvmlDeviceGetCurrentClocksThrottleReasons");
   temp=Fn<Temp>("nvmlDeviceGetTemperature");
   power=Fn<Power>("nvmlDeviceGetPowerUsage");
  }
  internal int Read(out string thermal,out string watts,out string limit){
   thermal=watts=limit="n/a";
   if(device==IntPtr.Zero)return -1;
   uint t,w;ulong mask,u;
   if(temp!=null&&temp(device,0,out t)==0&&t>0&&t<140)thermal=t+" C";
   if(power!=null&&power(device,out w)==0&&w>0)watts=(w/1000.0).ToString("0.0",CultureInfo.InvariantCulture)+" W";
   if(limits!=null&&limits(device,out mask)==0){
    // NVML thermal slowdown, power cap/brake and generic hardware slowdown.
    if((mask&0x60)!=0)limit="thermal";
    else if((mask&0x84)!=0)limit="power";
    else if((mask&8)!=0)limit="HW slowdown";
    else limit="none reported";
   }
   if(activity!=null&&activity(device,out u)==0&&(uint)u<=100)return (int)(uint)u;
   return -1;
  }
  protected override void Close(){if(shutdown!=null)shutdown();}
 }
 static string Percent(int x){return x<0?"n/a":x+"%";}
 // CPU package telemetry is optional. Do not label a motherboard/ACPI
 // thermal zone as CPU temperature. No sensor drivers are installed.
 static bool SensorProvider(){
  try{
   var processes=Process.GetProcessesByName("LibreHardwareMonitor");
   foreach(var process in processes)process.Dispose();
   return processes.Length>0;
  }catch{return false;}
 }
 static string PackageTemp(){
  try{
   var options=new EnumerationOptions{Timeout=TimeSpan.FromMilliseconds(500)};
   var scope=new ManagementScope(@"\\.\root\LibreHardwareMonitor");
   var query=new ObjectQuery("SELECT Value FROM Sensor WHERE SensorType='Temperature' AND Name='CPU Package'");
   using(var search=new ManagementObjectSearcher(scope,query,options))
   using(var items=search.Get()){
    foreach(ManagementBaseObject item in items){
     double c=Convert.ToDouble(item["Value"],CultureInfo.InvariantCulture);
     if(c>0&&c<140)return c.ToString("0",CultureInfo.InvariantCulture)+" C";
    }
   }
  }catch{}
  return "n/a";
 }
 void Run(){
  try{
   using(var pm=new Presents())using(var nv=new Nvidia()){
    try{pm.Begin(pid);}catch{}
    try{nv.Begin();}catch{}
    bool sensors=SensorProvider();int tick=0;string cpuTemp="n/a";
    long oldIdle,oldKernel,oldUser;
    GetSystemTimes(out oldIdle,out oldKernel,out oldUser);
    while(!stop.WaitOne(1000)){
     var x=new Reading();
     if(sensors&&tick++%5==0){cpuTemp=PackageTemp();if(cpuTemp=="n/a")sensors=false;}
     long idle,kernel,user;
     if(GetSystemTimes(out idle,out kernel,out user)){
      long all=kernel-oldKernel+user-oldUser;
      if(all>0)x.cpu=Math.Min(100,Math.Max(0,(int)Math.Round(100.0*(all-idle+oldIdle)/all)));
      oldIdle=idle;oldKernel=kernel;oldUser=user;
     }
     string thermal="n/a",watts="n/a",limit="n/a";
     try{x.gpu=nv.Read(out thermal,out watts,out limit);}catch{}
     try{x.fps=pm.Read();}catch{}
     var m=new Memory{Size=(uint)Marshal.SizeOf(typeof(Memory))};
     string ram=GlobalMemoryStatusEx(ref m)?((m.Total-m.Free)/1073741824.0).ToString("0.0",CultureInfo.InvariantCulture)+" / "+(m.Total/1073741824.0).ToString("0.0",CultureInfo.InvariantCulture)+" GiB":"n/a";
     Battery b;string source=!GetSystemPowerStatus(out b)?"n/a":b.Ac==1?"AC":b.Ac==0?"Battery":"n/a";
     string rate=x.fps>0?x.fps.ToString("0.0",CultureInfo.InvariantCulture)+" fps":"n/a";
     x.summary="CPU "+Percent(x.cpu)+"   GPU "+Percent(x.gpu)+(pid>0?"   Game "+rate:"");
     x.details=(pid>0?"Game presents   "+rate+"\r\n":"")+"CPU   "+Percent(x.cpu)+"     Power   "+source+"\r\nRAM   "+ram+"\r\nNVIDIA GPU   "+Percent(x.gpu)+"\r\nGPU   "+thermal+"     "+watts+"\r\nGPU limit   "+limit+"\r\nCPU package   "+cpuTemp;
     x.log="cpu="+x.cpu+" nvidia="+x.gpu+" presented="+rate+" ram="+ram+" source="+source+" gpuTemp="+thermal+" gpuPower="+watts+" gpuLimit="+limit+" cpuTemp="+cpuTemp;
     x.time=clock.ElapsedMilliseconds;latest=x;
    }
   }
  }catch{latest=stale;}
  finally{lock(stop){disposed=1;stop.Dispose();}}
 }
}
