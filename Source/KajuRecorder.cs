using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Threading;
using ScreenRecorderLib;

partial class KajuRecorder:Form {
 readonly System.Media.SoundPlayer startedCue=new System.Media.SoundPlayer(typeof(KajuRecorder).Assembly.GetManifestResourceStream("Start.wav"));
 readonly System.Media.SoundPlayer savedCue=new System.Media.SoundPlayer(typeof(KajuRecorder).Assembly.GetManifestResourceStream("Saved.wav"));
 bool announced;
 System.Threading.Tasks.Task cues=System.Threading.Tasks.Task.FromResult(0);
 void Cue(System.Media.SoundPlayer sound){
  if(!sounds.Checked)return;
  // Keep a short clip's save tone from interrupting the start tone.
  cues=cues.ContinueWith(previous=>{
   try{if(sound==null)System.Media.SystemSounds.Hand.Play();else sound.PlaySync();}
   catch(Exception){try{BeginInvoke((Action)(()=>counter.Text="Could not play sound cue."));}catch(InvalidOperationException){}}
  },System.Threading.Tasks.TaskScheduler.Default);
 }
 void ConfirmStart(){
  if(announced)return;
  announced=true;pauseButton.Enabled=worker!=null&&!stopping;if(!stopping)watch.Restart();Cue(startedCue);
 }
 void ConfirmClip(bool ok){
  if(!ok){Cue(null);return;}
  ConfirmStart();lastClip=file;recent.Enabled=true;Cue(savedCue);
 }
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
 [STAThread] static int Main(string[] args){
  SetProcessDPIAware();
  if(args.Length>0 && args[0]=="--finish-update")return Package.Finish(args);
  if(args.Length>0 && args[0]=="--updated")Package.AfterRestart(args);
  if(args.Length>0 && args[0]=="worker"){
   try{return Record(args);}catch(Exception e){Console.WriteLine("ERROR "+e.Message);return 1;}
  }
  bool first;
  using(var mutex=new Mutex(true,"KajuRecorder.Local.V1",out first)){
   if(!first){try{using(var ev=EventWaitHandle.OpenExisting("Local\\Kaju.Show"))ev.Set();}catch{}return 0;}
   Application.EnableVisualStyles();Application.Run(new KajuRecorder());GC.KeepAlive(mutex);
  }
  return 0;
 }
 [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint n);
 const string TargetName="VALORANT-Win64-Shipping";
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
 static bool Owned(IntPtr hwnd,int id){
  uint pid;return hwnd!=IntPtr.Zero && GetWindowThreadProcessId(hwnd,out pid)!=0 && pid==id;
 }
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 delegate bool EnumProc(IntPtr w,IntPtr parameter);
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc,IntPtr parameter);
 [StructLayout(LayoutKind.Sequential)] struct Rect{public int left,top,right,bottom;}
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w,out Rect r);
 static IntPtr Target(int id,bool foreground){
  // MainWindowHandle can point at the splash window or be null in exclusive mode.
  IntPtr focus=GetForegroundWindow(),best=IntPtr.Zero;
  long largest=0;bool found=false;
  foreach(var p in Process.GetProcessesByName(TargetName))using(p){
   if(id!=0&&p.Id!=id)continue;
   found=true;int pid=p.Id;
   if(Owned(focus,pid)&&IsWindowVisible(focus)&&!IsIconic(focus))return focus;
   if(foreground)continue;
   EnumWindows(delegate(IntPtr w,IntPtr unused){
    Rect r;
    if(Owned(w,pid)&&IsWindowVisible(w)&&!IsIconic(w)&&GetClientRect(w,out r)){
     long area=(long)r.right*r.bottom;
     if(r.right>=320&&r.bottom>=200&&area>largest){best=w;largest=area;}
    }
    return true;
   },IntPtr.Zero);
  }
  if(best!=IntPtr.Zero)return best;
  if(!found)throw new Exception("Valorant is not running. Start the game, then use your start hotkey in the match or practice range.");
  throw new Exception("Switch back to Valorant and use your start hotkey while the game is in focus.");
 }
 [StructLayout(LayoutKind.Sequential)] struct TimerPolicy{public uint version,mask,state;}
 [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process,int info,ref TimerPolicy policy,int size);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]
 delegate int Progress(int count);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int Consume(IntPtr pixels,int bytes);
 [DllImport("KajuCapture.dll",CharSet=CharSet.Unicode,ExactSpelling=true,EntryPoint="CaptureV2")]
 static extern int NativeCapture(IntPtr hwnd,int pid,string file,int gameAudio,int mode,Progress report,out int phase,int width,int height,int fps,Consume sink);
 // Keep the configured output rate as a ceiling. Sound uses the original capture clock.
 internal sealed class GameBudget {
  [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
  readonly int target;
  internal int cap;
  long idle,total,ms;
  int high,low,frames;
  readonly Stopwatch clock=Stopwatch.StartNew();
  internal GameBudget(int fps){cap=target=fps;}
  internal int Adjust(double busy,double delivered){
   if(target<=30)return 0;
   // Under severe contention act on one full sample. Ignore isolated smaller spikes.
   if(busy>=95||(busy>=85&&delivered<cap*.6)){
    high=low=0;
    if(cap>30){cap=30;return cap;}
    return 0;
   }
   // Avoid chasing short load spikes or jumping directly from 50 to 30.
   bool pressure=busy>=85||(busy>=70&&delivered<cap*.8);
   high=pressure?high+1:0;
   low=busy<72&&delivered>=cap*.90?low+1:0;
   if(high>=2||low>=5){
    int old=cap;
    if(high>=2)cap=cap>60?Math.Max(60,cap*3/4):cap>50?50:cap>40?40:30;
    else cap=Math.Min(target,cap<40?40:cap<50?50:cap<60?60:cap*4/3);
    high=low=0;
    if(old!=cap)return cap;
   }
   return 0;
  }
  internal int Poll(int count){
   long now=clock.ElapsedMilliseconds,i,k,u;
   if(target<=30||count==0||(total!=0&&now-ms<1000)||!GetSystemTimes(out i,out k,out u))return 0;
   long delta=k+u-total;
   int change=total==0||delta<=0?0:Adjust(100.0*(delta-i+idle)/delta,1000.0*(count-frames)/(now-ms));
   ms=now;idle=i;total=k+u;frames=count;return change;
  }
 }
 static volatile bool pauseRequested,muteRequested;
 static int FastRecord(IntPtr hwnd,int id,string path,bool gameAudio,bool exclusive,ManualResetEvent stop,int width,int height,int rate,bool hybrid,bool protect){
  var budget=protect?new GameBudget(rate):null;
  int result=-1,phase=0;
  using(var enc=hybrid?new HybridEncoder(path,width,height,gameAudio):null){
  bool gpuReported=false,held=false;
  var thread=new Thread(delegate(){
   try{
    result=NativeCapture(hwnd,id,hybrid?enc.AudioPath:path,gameAudio?1:0,exclusive?1:0,delegate(int n){
     if(n>0){if(!gpuReported){Console.WriteLine("DIRECT");gpuReported=true;}Console.WriteLine("N "+n);}
     if(stop.WaitOne(0))return 1;
     if(n>0&&pauseRequested){
      if(!held){held=true;Console.WriteLine("PAUSED");}
      return 2;
     }
     if(held){held=false;if(hybrid)enc.ResumeVideo();if(protect)budget=new GameBudget(rate);Console.WriteLine("RESUMED");}
     int cap=budget==null?0:budget.Poll(n);
     if(cap>0)Console.WriteLine("CAP "+cap);
     return -cap;
    },out phase,width,height,rate,hybrid?new Consume(enc.Push):null);
   }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}catch(BadImageFormatException){}
  });
  thread.SetApartmentState(ApartmentState.MTA);thread.Start();thread.Join();
  if(result>0){if(hybrid)enc.Save();Console.WriteLine("DONE");return 0;}
  if(hybrid){Console.WriteLine("ERROR "+(result==-3?"Focus Valorant and fill the display.":"FFmpeg capture failed. Try Hardware in Custom. Stage "+phase+" / "+result.ToString("X8")));return 1;}
  }
  if(exclusive){
   Console.WriteLine("ERROR "+(result==-3?"Focus Valorant so it fills the display, then use your start hotkey. For a smaller window, turn off Fullscreen.":"Fullscreen capture could not start. Try the window-only mode. Stage "+phase+" (0x"+result.ToString("X8")+")."));return 1;
  }
  if((result==-2||phase<=5)&&!stop.WaitOne(0)&&Owned(hwnd,id)&&!IsIconic(hwnd)){
   
   if(!File.Exists(path))return -1;
  }
  Console.WriteLine("ERROR GPU recording stopped (stage "+phase+", "+result.ToString("X8")+"). For exclusive mode, enable Fullscreen in Kaju Recorder and use your start hotkey in the game.");return 1;
 }
 static int Record(string[] args){
  // Keep 1 ms waits available to the background capture process on Windows 11.
  var policy=new TimerPolicy{version=1,mask=4,state=0};
  SetProcessInformation(Process.GetCurrentProcess().Handle,4,ref policy,12);
  timeBeginPeriod(1);
  var output=Console.OpenStandardOutput();
  Console.SetOut(new StreamWriter(output,new System.Text.UTF8Encoding(false)){AutoFlush=true});
  var done=new ManualResetEvent(false);var stop=new ManualResetEvent(false);bool ok=false;
  Process.GetCurrentProcess().PriorityClass=ProcessPriorityClass.BelowNormal;
  bool exclusive=args[7]=="fullscreen",hybrid=args[9]=="hybrid";
  int width=int.Parse(args[8]),h=int.Parse(args[1]),rate=int.Parse(args[2]);
  if(!Valid(width,h,rate))throw new Exception("Invalid output size or FPS.");
  int id=int.Parse(args[3]);if(id<=0)throw new Exception("Invalid game process.");
  var hwnd=Target(id,exclusive);
  if((exclusive||hybrid)&&args[4]!="0")throw new Exception("Switch off the microphone for this mode.");
  var t=new Thread(delegate(){
   try{string command;while((command=Console.ReadLine())!=null){
    if(command=="stop")break;
    if(command=="pause")pauseRequested=true;
    if(command=="resume")pauseRequested=false;
    if(command=="mute")muteRequested=true;
    if(command=="unmute")muteRequested=false;
   }}finally{stop.Set();}
  });t.IsBackground=true;t.Start();
  if(args[4]=="0"){
   int rc=FastRecord(hwnd,id,args[5],args[6]=="1",exclusive,stop,width,h,rate,hybrid,args.Length>10&&args[10]=="protect");
   if(rc>=0)return rc;
  }
  var src=new WindowRecordingSource{Handle=hwnd,IsCursorCaptureEnabled=false};
  if(src.RecorderApi!=RecorderApi.WindowsGraphicsCapture)throw new Exception("Windows window capture unavailable.");
  var options=Engine.Options(width,int.Parse(args[1]),int.Parse(args[2]),args[6]=="1"?id:0,args[4]=="1",src);
  var r=Recorder.CreateRecorder(options);
  r.OnRecordingComplete+=(s,e)=>{ok=true;Console.WriteLine("DONE");done.Set();};
  r.OnRecordingFailed+=(s,e)=>{Console.WriteLine("ERROR "+e.Error);done.Set();};

  CaptureAudioSource input=null;
  foreach(var source in options.AudioOptions.AudioSources)if(source is CaptureAudioSource)input=(CaptureAudioSource)source;
  bool held=false,silent=false;r.Record(args[5]);
  while(!done.WaitOne(0)){
   if(stop.WaitOne(200)||!Owned(hwnd,id)||IsIconic(hwnd)||!IsWindowVisible(hwnd)){if(!done.WaitOne(0))r.Stop();done.WaitOne(30000);break;}
   if(pauseRequested!=held){
    if(held)r.Resume();else r.Pause();
    held=!held;Console.WriteLine(held?"PAUSED":"RESUMED");
   }
   if(input!=null&&muteRequested!=silent){
    input.Volume=silent?1f:0f;
    if(r.GetDynamicOptionsBuilder().SetUpdatedAudioSource(input).Apply()){
     silent=!silent;Console.WriteLine(silent?"MUTED":"UNMUTED");
    }else{muteRequested=silent;Console.WriteLine("NOTICE Microphone change failed.");}
   }
   if(r.Status==RecorderStatus.Recording)Console.WriteLine("N "+r.CurrentFrameNumber);
  }
  GC.KeepAlive(r);Environment.Exit(ok?0:1);return 0;
 }
 Color ink=Color.FromArgb(18,19,25),panel=Color.FromArgb(39,41,51),mint=Color.FromArgb(91,232,187),soft=Color.FromArgb(173,185,205);
 Button[] sizes=new Button[3],rates=new Button[3]; Button start,end,choose;
 CheckBox game,mic,sounds,fullscreen;Label sourceTitle;Label state,folder,info,counter;string dir,config,file,error;
 bool hybrid,gameFirst; int captureCap; Button custom;
 int width=1280,height=720,fps=50,lastFrame,frames;long lastTime;bool stopping,closing,finished;
 Process worker;Stopwatch watch=new Stopwatch();System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
 Label L(string text,int x,int y,int w,int h,float size,Color color,bool bold=false){
  var l=new Label{Text=text,ForeColor=color,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),Bounds=new Rectangle(x,y,w,h),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};Controls.Add(l);return l;
 }
 Button B(string text,int x,int y,int w,int h,Action click){
  var b=new Chip{Text=text,Bounds=new Rectangle(x,y,w,h),BackColor=panel,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,FontStyle.Bold)};
  b.FlatAppearance.BorderSize=0;b.Click+=(s,e)=>click();Controls.Add(b);return b;
 }
 CheckBox C(string text,int x,int w){
  var c=new CheckBox{Text=text,Bounds=new Rectangle(x,312,w,44),ForeColor=Color.White,Font=new Font("Segoe UI",10),Cursor=Cursors.Hand};Controls.Add(c);return c;
 }
 Label profile,elapsed;
 Button recent;
 string lastClip;
 ToolTip tips=new ToolTip();
 [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int val,int size);
 protected override void OnHandleCreated(EventArgs e){
  base.OnHandleCreated(e);int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
 }
 void PlayLast(){
  try{if(!File.Exists(lastClip)){recent.Enabled=false;return;}Process.Start(new ProcessStartInfo(lastClip){UseShellExecute=true});}
  catch(Exception e){MessageBox.Show(e.Message,Text);}
 }
 static bool Valid(int w,int h,int f){return w>=160&&h>=120&&w<=4096&&h<=4096&&(w%2+h%2)==0&&f>=1&&f<=240;}
 void RefreshProfile(){
  profile.Text=width+"x"+height+"  /  "+fps+" fps  /  "+(hybrid?"FFmpeg CPU":"Hardware");
 }
 public KajuRecorder(){
  bindings=(Keys[])defaults.Clone();Text="Kaju Recorder";BackColor=ink;ClientSize=new Size(618,630);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
  Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  config=Path.Combine(Application.StartupPath,"settings.txt");dir=Path.Combine(Application.StartupPath,"Recordings");
  var logo=new PictureBox{Bounds=new Rectangle(24,18,52,52),SizeMode=PictureBoxSizeMode.Zoom,Image=Image.FromStream(typeof(KajuRecorder).Assembly.GetManifestResourceStream("Brand.png"))};Controls.Add(logo);
  L("Kaju Recorder",86,13,280,37,19,Color.White,true);
  sourceTitle=L("VALORANT WINDOW",89,48,203,19,8,soft,true);
  fullscreen=C("Fullscreen",277,139);fullscreen.Top=21;
  tips.SetToolTip(fullscreen,"Opt in to display capture while Valorant is fullscreen. Overlays can appear.");
  recent=B("Play last clip",450,24,114,39,PlayLast);recent.Enabled=false;
  tips.SetToolTip(recent,"Play the latest clip saved in this session");
  Panel hero=new Panel{BackColor=Color.FromArgb(34,34,43),Bounds=new Rectangle(25,87,568,92)};Controls.Add(hero);
  state=L("READY",20,14,230,31,12,mint,true);state.Parent=hero;
  profile=L("",20,46,338,30,10,soft);profile.Parent=hero;
  elapsed=L("00:00:00",333,15,215,61,27,Color.White,true);elapsed.Parent=hero;elapsed.TextAlign=ContentAlignment.MiddleRight;elapsed.Font=new Font("Segoe UI",24,FontStyle.Bold);
  custom=B("Custom",222,188,123,32,Customize);
  L("RESOLUTION",26,196,104,22,9,soft,true);L("FRAME RATE",386,196,156,22,9,soft,true);
  int i=0;foreach(int h in new[]{720,900,1080}){int n=h;sizes[i]=B(n+"p",25+i*110,224,103,44,()=>{height=n;width=n*16/9;UpdateUI();});tips.SetToolTip(sizes[i],(n*16/9)+" x "+n+(n==720?"  •  Lowest load":""));i++;}
  i=0;foreach(int f in new[]{30,50,60}){int n=f;rates[i]=B(n+" fps",382+i*72,224,68,44,()=>{fps=n;UpdateUI();});tips.SetToolTip(rates[i],f==60?"GPU resize with the microphone off.":"Lower load for demanding matches.");i++;}
  L("AUDIO",26,283,160,22,9,soft,true);keyButton=B("Hotkeys",442,278,119,34,EditKeys);
  game=C("Game audio",25,153);mic=C("Microphone",217,153);sounds=C("Sound cues",409,153);game.Checked=sounds.Checked=true;
  tips.SetToolTip(game,"Capture just the Valorant process");tips.SetToolTip(mic,"Use the standard capture path and mix the default mic into the clip");tips.SetToolTip(sounds,"Rising tone on first frame, descending tone on verified save, Windows alert on failure");
  L("SAVE FOLDER",26,371,112,22,9,soft,true);
  folder=L("",26,397,343,40,10,Color.White);folder.Cursor=Cursors.Hand;folder.Click+=(s,e)=>OpenFolder();
  choose=B("Change",378,397,104,40,Pick);B("Open",489,397,104,40,OpenFolder);
  start=B("Start",25,461,178,54,StartButton);pauseButton=B("Pause",209,461,176,54,PauseToggle);start.BackColor=Color.FromArgb(255,105,79);start.ForeColor=ink;
  end=B("Save",391,461,176,54,StopClip);end.Enabled=false;
  info=L("X hides to tray. Right-click the tray icon to quit.",26,528,564,24,9,soft);
  counter=L("Double-click the tray icon to restore.",54,548,539,24,9,soft);
  try{var a=File.ReadAllLines(config);if(a.Length>=5){dir=a[0];int h,f,w;if(int.TryParse(a[1],out h)&&int.TryParse(a[2],out f)){
   if(a.Length<7||!int.TryParse(a[6],out w))w=h*16/9;
   if(Valid(w,h,f)&&Array.IndexOf(resolutions,w+"x"+h)>=0){width=w;height=h;if(Array.IndexOf(targets,f)>=0)fps=f;}}
   if(a.Length>=14){var loaded=new Keys[5];for(int j=0;j<5;j++)loaded[j]=(Keys)int.Parse(a[9+j]);if(new System.Collections.Generic.HashSet<Keys>(loaded).Count==5)bindings=loaded;}
   hybrid=a.Length>7&&a[7]=="True"&&HybridEncoder.Find()!=null;gameFirst=a.Length>8&&a[8]=="True";game.Checked=a[3]=="True";mic.Checked=a[4]=="True";sounds.Checked=a.Length<6||a[5]=="True";}}catch{}
  try{startedCue.Load();savedCue.Load();}catch{sounds.Checked=false;sounds.Enabled=false;}
  MainHelp();SetupTray();info.Text="X hides to tray. Right-click the tray icon to quit.";UpdateUI();game.CheckedChanged+=(s,e)=>Save();mic.CheckedChanged+=(s,e)=>UpdateUI();sounds.CheckedChanged+=(s,e)=>Save();
  fullscreen.CheckedChanged+=(s,e)=>{
   if(fullscreen.Checked){
    if(MessageBox.Show(this,"This mode captures the display while Valorant fills it. Notifications and overlays can appear. Switching away stops recording.\n\nUse your preferred game resolution. The full picture scales to your selected output with the microphone off. Press "+KeyName(0)+" inside the game.\n\nEnable for this session?","Fullscreen capture",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){fullscreen.Checked=false;return;}
    mic.Checked=false;
   }
   sourceTitle.Text=fullscreen.Checked?"FULLSCREEN DISPLAY":"VALORANT WINDOW";
   info.Text=fullscreen.Checked?"Press "+KeyName(0)+" in Valorant. Overlays may appear. Alt+Tab stops capture.":"Press "+KeyName(0)+" in Valorant. For exclusive mode, turn on Fullscreen.";
   UpdateUI();
  };
  SetupUpdates();
  state.TextChanged+=(s,e)=>tray.Text="Kaju Recorder · "+state.Text;
  timer.Interval=500;timer.Tick+=(s,e)=>TickClip();
  using(var graphics=CreateGraphics()){float scale=Math.Min(graphics.DpiX/96f,(Screen.PrimaryScreen.WorkingArea.Height-55)/630f);if(scale!=1)Scale(new SizeF(scale,scale));}
 }
 void Save(){try{File.WriteAllLines(config,new[]{dir,height.ToString(),fps.ToString(),game.Checked.ToString(),mic.Checked.ToString(),sounds.Checked.ToString(),width.ToString(),hybrid.ToString(),gameFirst.ToString(),((int)bindings[0]).ToString(),((int)bindings[1]).ToString(),((int)bindings[2]).ToString(),((int)bindings[3]).ToString(),((int)bindings[4]).ToString()});}catch{info.Text="Settings could not be saved in the app folder.";}}
 void UpdateUI(){
  UpdateButtonState();
  foreach(Button b in new[]{sizes[0],sizes[1],sizes[2],rates[0],rates[1],rates[2]}){
   bool active=width==height*16/9&&b.Text==height+"p"||b.Text==fps+" fps";((Chip)b).active=active;b.Invalidate();b.Enabled=worker==null&&!waiting;
  }
  UpdateKeys();keyButton.Enabled=custom.Enabled=worker==null&&!waiting;pauseButton.Enabled=worker!=null&&announced&&!stopping;RefreshProfile();tips.SetToolTip(folder,dir);folder.Text=dir;start.Enabled=choose.Enabled=game.Enabled=fullscreen.Enabled=worker==null;mic.Enabled=worker==null&&!fullscreen.Checked&&!hybrid;end.Enabled=worker!=null&&!stopping;end.BackColor=end.Enabled?Color.FromArgb(216,66,63):panel;recent.Enabled=worker==null&&lastClip!=null;Save();
 }
 void Pick(){using(var d=new FolderBrowserDialog{SelectedPath=dir,Description="Choose a recording folder"})if(d.ShowDialog(this)==DialogResult.OK){dir=d.SelectedPath;UpdateUI();}}
 void OpenFolder(){try{Directory.CreateDirectory(dir);Process.Start("explorer.exe","\""+dir+"\"");}catch(Exception e){MessageBox.Show(e.Message);}}
 protected override void WndProc(ref Message m){if(m.Msg==0x312){int i=m.WParam.ToInt32()-101;if(i>=0&&i<5)Dispatch(i);}base.WndProc(ref m);}
 bool waiting;
 void StartButton(){
  if(waiting){CancelWait();return;}
  if(!fullscreen.Checked){StartClip();return;}
  waiting=true;UpdateButtonState();watch.Restart();timer.Start();state.Text="WAITING";
  info.Text="Switch to fullscreen Valorant within 15 seconds.";
  start.Text="Cancel";fullscreen.Enabled=false;custom.Enabled=keyButton.Enabled=false;
 }
 void CancelWait(){
  if(!waiting)return;
  timer.Stop();waiting=false;state.Text="READY";UpdateKeys();
  info.Text="Press "+KeyName(0)+" in fullscreen Valorant.";counter.Text="";UpdateUI();
 }
 void StartClip(){
  if(updating||editing||!Enabled||closing)return;
  CancelWait();
  if(worker!=null)return;
  try{
   var hwnd=Target(0,fullscreen.Checked);uint pid;if(GetWindowThreadProcessId(hwnd,out pid)==0)throw new Exception("Valorant closed.");
   Directory.CreateDirectory(dir);
   file=Path.Combine(dir,"KajuRecorder_"+DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff")+"_"+height+"p"+fps+".mp4");
   using(var test=new FileStream(file+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose)){}
   paused=muted=false;captureCap=fps;error=null;announced=finished=stopping=false;frames=lastFrame=0;lastTime=0;
   var p=new Process{StartInfo=new ProcessStartInfo(Application.ExecutablePath,"worker "+height+" "+fps+" "+pid+" "+(mic.Checked?1:0)+" \""+file+"\" "+(game.Checked?1:0)+(fullscreen.Checked?" fullscreen ":" window ")+width+(hybrid?" hybrid":" hardware")+(gameFirst&&!mic.Checked?" protect":"")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=System.Text.Encoding.UTF8}};
   p.OutputDataReceived+=(s,e)=>{string line=e.Data;if(line!=null)BeginInvoke((Action)(()=>{if(worker!=p)return;if(line=="DIRECT"){RefreshProfile();}else if(line=="PAUSED"||line=="RESUMED"){if(!stopping){paused=line=="PAUSED";if(paused)watch.Stop();else watch.Start();state.Text=paused?"PAUSED":"RECORDING";UpdateKeys();}}else if(line=="MUTED"||line=="UNMUTED"){muted=line=="MUTED";Notice(muted?"Recording microphone muted.":"Recording microphone active.");}else if(line.StartsWith("NOTICE "))Notice(line.Substring(7));else if(line.StartsWith("CAP ")){int.TryParse(line.Substring(4),out captureCap);profile.Text=width+"x"+height+"  /  "+captureCap+" fps  /  Game first";}else if(line.StartsWith("N ")){int.TryParse(line.Substring(2),out frames);if(frames>0)ConfirmStart();}else if(line.StartsWith("ERROR "))error=line.Substring(6);else if(line=="DONE")finished=true;}));};
   p.Start();worker=p;p.BeginOutputReadLine();watch.Restart();timer.Start();UpdateUI();elapsed.Text="00:00:00";state.Text="STARTING";info.Text=fullscreen.Checked?"Fullscreen display. "+KeyName(1)+" or switching away saves the clip.":"Valorant window only. "+KeyName(1)+" or minimizing the game saves the clip.";counter.Text="";
  }catch(Exception e){Cue(null);if(!Visible||WindowState==FormWindowState.Minimized)Notice(e.Message);else MessageBox.Show(e.Message,Text);}
 }
 void StopClip(){CancelWait();if(worker==null||stopping)return;stopping=true;state.Text="SAVING";watch.Restart();UpdateUI();try{worker.StandardInput.WriteLine("stop");}catch{}}
 void TickClip(){
  if(waiting){
   if(watch.ElapsedMilliseconds>=15000){CancelWait();return;}
   try{Target(0,true);}catch{return;}
   StartClip();return;
  }
  if(worker==null)return;
  if(worker.HasExited){
   worker.WaitForExit();bool ok=(finished||worker.ExitCode==0)&&File.Exists(file)&&new FileInfo(file).Length>0;
   timer.Stop();worker.Dispose();worker=null;paused=muted=false;UpdateUI();state.Text=ok?"SAVED":"STOPPED";state.ForeColor=mint;
   info.Text=ok?Path.GetFileName(file):"Recording failed. Try 720p at 50 fps.";double avg=ok?Stats.Average(file):0;counter.Text=avg>0?"MP4 average: "+avg.ToString("0.0")+" fps"+(avg<fps*.95?"    Try a lower target.":""):"";
   if(ok&&avg<=0){ok=false;state.Text="STOPPED";info.Text="The clip could not be verified.";error="No readable video track found. Check the file in your save folder.";}
   ConfirmClip(ok);
   if(!ok&&!closing){
    string reason=error??"The capture engine stopped. Check free space and try 720p at 50 fps.";
    if(!Visible||WindowState==FormWindowState.Minimized)Notice(reason);else MessageBox.Show(reason,Text);
   }if(closing)cues.ContinueWith(t=>{try{BeginInvoke((Action)Close);}catch(InvalidOperationException){}});return;
  }
  long ms=watch.ElapsedMilliseconds;
  if(stopping){if(ms>65000)worker.Kill();return;}
  if(paused)return;
  if(frames>0){
   state.ForeColor=Color.Salmon;state.Text="RECORDING";elapsed.Text=watch.Elapsed.ToString(@"hh\:mm\:ss");
   if(lastTime==0){lastTime=ms;lastFrame=frames;}
   else if(ms-lastTime>=3000){double actual=(frames-lastFrame)*1000.0/(ms-lastTime);counter.Text="Capture: "+actual.ToString("0.0")+" fps"+(captureCap<fps?"   Game first: "+captureCap+" fps":actual<fps*.9?"     Below target. Try a lower target.":"");lastTime=ms;lastFrame=frames;}
  }
  else if(ms>45000){error="Capture did not start. Check your display and audio devices.";StopClip();}
 }
}
















