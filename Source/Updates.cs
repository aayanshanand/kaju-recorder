using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyProduct("Kaju Recorder")]

partial class KajuRecorder {
 const string Releases="https://github.com/aayanshanand/kaju-recorder/releases/latest";
 const string Latest="https://api.github.com/repos/aayanshanand/kaju-recorder/releases/latest";
 static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
 readonly System.Windows.Forms.Timer updateTimer=new System.Windows.Forms.Timer();
 Label updateStatus;
 Button updateButton;
 bool checking,available;
 public class ReleaseInfo { public string tag_name {get;set;} public bool draft {get;set;} public bool prerelease {get;set;} public Asset[] assets {get;set;} }
 public class Asset { public string name {get;set;} public string state {get;set;} }
 internal static Version StableVersion(string body) {
  var release=new JavaScriptSerializer().Deserialize<ReleaseInfo>(body);
  Version parsed;
  if(release==null || release.draft || release.prerelease || release.assets==null ||
     !Array.Exists(release.assets,a=>a!=null && a.name=="Kaju-Recorder.zip" && a.state=="uploaded") ||
     !Version.TryParse((release.tag_name??"").TrimStart('v','V'),out parsed) || parsed.Build<0)
    throw new FormatException("No stable Windows release.");
  return new Version(parsed.Major,parsed.Minor,parsed.Build,Math.Max(parsed.Revision,0));
 }
 internal static async Task<Version> LatestVersion(){
  using(var http=new HttpClient()){
   http.Timeout=TimeSpan.FromSeconds(10);
   http.MaxResponseContentBufferSize=512*1024;
   http.DefaultRequestHeaders.UserAgent.ParseAdd("KajuRecorder/"+Current.ToString(3));
   http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
   return StableVersion(await http.GetStringAsync(Latest).ConfigureAwait(false));
  }
 }
 void SetupUpdates(){
  ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
  updateStatus=L("Kaju Recorder "+Current.ToString(3),26,581,378,32,9,soft);
  updateButton=B("Check for updates",415,579,178,36,delegate{
   if(!available){CheckUpdates();return;}
   try{Process.Start(new ProcessStartInfo(Releases){UseShellExecute=true});}
   catch{MessageBox.Show(Releases,"Open the latest GitHub release");}
  });
  tips.SetToolTip(updateButton,"Checks GitHub at startup and every 24 hours. You choose when to install.");
  Shown+=(s,e)=>CheckUpdates();
  updateTimer.Interval=24*60*60*1000;
  updateTimer.Tick+=(s,e)=>{if(worker==null&&!waiting)CheckUpdates();};
  updateTimer.Start();
  FormClosed+=(s,e)=>updateTimer.Dispose();
 }
 async void CheckUpdates(){
  if(checking||IsDisposed)return;
  checking=true;
  updateStatus.Text="Version "+Current.ToString(3)+"   /   Checking GitHub...";
  try{
   var latest=await LatestVersion();
   if(IsDisposed||Disposing)return;
   available=latest>Current;
   updateStatus.ForeColor=available?mint:soft;
   updateStatus.Text="Version "+Current.ToString(3)+(available?"   /   "+latest.ToString(3)+" available":"   /   Up to date");
   updateButton.Text=available?"View update":"Check for updates";
  }catch(Exception){
   if(!IsDisposed&&!Disposing)updateStatus.Text="Version "+Current.ToString(3)+"   /   Update check unavailable";
  }finally{checking=false;}
 }
}

