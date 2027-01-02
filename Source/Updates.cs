using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyVersion("2.1.3.0")]
[assembly: AssemblyProduct("Kaju Recorder")]

partial class KajuRecorder {
 const string Repo="aayanshanand/kaju-recorder";
 static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
 readonly System.Windows.Forms.Timer updateTimer=new System.Windows.Forms.Timer();
 Label updateStatus;
 Button updateButton;
 bool checking,updating,handedOff;
 ReleaseInfo offer;
 public class ReleaseInfo {
  public string tag_name {get;set;}
  public bool draft {get;set;}
  public bool prerelease {get;set;}
  public Asset[] assets {get;set;}
  public Version version;
  public Asset package;
 }
 public class Asset {
  public string name {get;set;}
  public string state {get;set;}
  public string digest {get;set;}
  public long size {get;set;}
 }
 static HttpClient Client(int seconds,int max){
  var http=new HttpClient();
  http.Timeout=TimeSpan.FromSeconds(seconds);http.MaxResponseContentBufferSize=max;
  http.DefaultRequestHeaders.UserAgent.ParseAdd("KajuRecorder/"+Current.ToString(3));
  return http;
 }
 internal static ReleaseInfo ParseRelease(string body){
  var r=new JavaScriptSerializer().Deserialize<ReleaseInfo>(body);
  Version v;
  if(r==null||r.draft||r.prerelease||r.assets==null||
     !Version.TryParse((r.tag_name??"").TrimStart('v'),out v)||v.Build<0||r.tag_name!="v"+v.ToString(3))
    throw new FormatException();
  r.version=new Version(v.Major,v.Minor,v.Build,0);
  r.package=Array.Find(r.assets,a=>a!=null&&a.name=="Kaju-Recorder.zip"&&a.state=="uploaded");
  if(r.package==null||r.package.size<1||r.package.size>32*1024*1024||
     !System.Text.RegularExpressions.Regex.IsMatch(r.package.digest??"",@"^sha256:[a-fA-F0-9]{64}$"))
    throw new InvalidDataException("Release metadata unavailable.");
  return r;
 }
 static async Task<ReleaseInfo> Latest(){
  using(var http=Client(12,512*1024)){
   string json=await http.GetStringAsync("https://api.github.com/repos/"+Repo+"/releases/latest").ConfigureAwait(false);
   return ParseRelease(json);
  }
 }
 void SetupUpdates(){
  ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
  updateStatus=L("Kaju Recorder "+Current.ToString(3),26,609,430,32,9,soft);
  updateButton=B("Check for updates",699,608,175,34,delegate{
   if(offer==null)CheckUpdates();else Install();
  });
  tips.SetToolTip(updateButton,"A new version downloads, verifies and restarts with one click. Settings and clips stay in place.");
  Shown+=(s,e)=>CheckUpdates();
  updateTimer.Interval=24*60*60*1000;
  updateTimer.Tick+=(s,e)=>CheckUpdates();
  updateTimer.Start();
  FormClosed+=(s,e)=>updateTimer.Dispose();
 }
 void UpdateButtonState(){
  if(updateButton!=null)updateButton.Enabled=!checking&&!updating&&worker==null&&!waiting&&!gate;
 }
 async void CheckUpdates(){
  if(checking||updating||worker!=null||waiting||IsDisposed)return;
  checking=true;UpdateButtonState();
  updateStatus.Text="Version "+Current.ToString(3)+"   /   Checking GitHub...";
  try{
   var r=await Latest();
   if(IsDisposed||Disposing)return;
   offer=r.version>Current?r:null;
   updateStatus.ForeColor=offer!=null?mint:soft;
   updateStatus.Text="Version "+Current.ToString(3)+(offer!=null?"   /   "+r.version.ToString(3)+" available":"   /   Up to date");
   updateButton.Text=offer!=null?"Update now":"Check for updates";
  }catch(Exception){
   if(!IsDisposed&&!Disposing)updateStatus.Text="Version "+Current.ToString(3)+"   /   Update check unavailable";
  }finally{checking=false;if(!IsDisposed)UpdateButtonState();}
 }
 async void Install(){
  if(updating||checking||worker!=null||waiting||gate||offer==null)return;
  updating=true;UpdateButtonState();
  var active=new System.Collections.Generic.List<Control>();
  foreach(Control c in Controls)if(c.Enabled&&(c is Button||c is CheckBox)){active.Add(c);c.Enabled=false;}
  var id=Guid.NewGuid();string stage=Package.Folder(Application.StartupPath,id);
  try{
   updateStatus.Text="Downloading "+offer.version.ToString(3)+"...";
   updateButton.Text="Updating...";
   var r=offer;
   byte[] bytes;
   using(var http=Client(90,32*1024*1024)){
    string link="https://github.com/"+Repo+"/releases/download/"+r.tag_name+"/Kaju-Recorder.zip";
    bytes=await http.GetByteArrayAsync(link);
   }
   if(bytes.LongLength!=r.package.size)throw new InvalidDataException("Download size mismatch.");
   updateStatus.Text="Verifying package...";
   await Task.Run(()=>Package.Stage(stage,bytes,r.package.digest,r.version));
   updateStatus.Text="Installing and restarting...";
   using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,"KajuReady"+id.ToString("N"))){
    var psi=new ProcessStartInfo(Path.Combine(stage,Package.App),"--finish-update "+id.ToString("N")+" "+Process.GetCurrentProcess().Id);
    psi.UseShellExecute=false;psi.WorkingDirectory=stage;
    using(var helper=Process.Start(psi)){
     if(!await Task.Run(()=>ready.WaitOne(15000)))throw new IOException("Installer did not start.");
    }
   }
   handedOff=true;Close();
  }catch(Exception e){
   Package.Clear(stage);
   updating=false;offer=null;
   foreach(var control in active)control.Enabled=true;
   UpdateButtonState();
   updateStatus.Text="Update failed. Current version kept.";
   updateButton.Text="Check for updates";
   MessageBox.Show("No update installed. "+e.Message,"Kaju Recorder");
  }
 }
}

