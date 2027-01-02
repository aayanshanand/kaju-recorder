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
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
 [STAThread] static int Main(string[] args){
  SetProcessDPIAware();
  if(args.Length>0 && args[0]=="--finish-update")return Package.Finish(args);
  if(args.Length>0 && args[0]=="--updated")Package.AfterRestart(args);
  if(args.Length>0 && args[0]=="worker"){
   try{return Engine.Run(args);}catch(Exception e){Console.WriteLine("ERROR "+e.Message);return 1;}
  }
  bool first;
  using(var mutex=new Mutex(true,"KajuRecorder.Local.V1",out first)){
   if(!first){try{using(var ev=EventWaitHandle.OpenExisting("Local\\Kaju.Show"))ev.Set();}catch{}return 0;}
   Application.EnableVisualStyles();Application.Run(new KajuRecorder());GC.KeepAlive(mutex);
  }
  return 0;
 }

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
 internal static IntPtr Target(int id,bool foreground){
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

 readonly Color ink=Color.FromArgb(13,17,25),panel=Color.FromArgb(37,45,60),soft=Color.FromArgb(176,190,211),mint=Color.FromArgb(81,227,180),red=Color.FromArgb(218,40,65);
 readonly ToolTip tips=new ToolTip{InitialDelay=280,ReshowDelay=100,AutoPopDelay=16000};
 readonly Stopwatch watch=new Stopwatch(),phaseClock=new Stopwatch();
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=250};
 readonly int[] heights={480,720,1080},rates={30,40,50,60};
 readonly Button[] sizes=new Button[3],speeds=new Button[4],tiers=new Button[3];
 readonly string[] names={"Potato PC","Ok Ok Ji PC","Dayum PC"};
 readonly string[] levels={"480p   /   30 FPS","720p   /   50 FPS","1080p   /   60 FPS"};
 readonly int[] hs={720,720},fs={30,50},mb={5,6};
 readonly bool[] track={true,true},voice={false,false},gpu={true,true};
 bool val,waiting,closing,stopping,black,changing,verifying,done,low,gate;
 int index{get{return val?1:0;}}
 int tier=-1;
 string config,lastClip,file,temp,error;
 readonly string[] folders=new string[2];
 string dir{get{return folders[index];}set{folders[index]=value;}}
 bool toTray=true,cacheEnabled=true,diagnostics=true;
 ComboBox quality;
 readonly int[] qualityMode={0,0};
 Telemetry monitor;
 long nextSample;
 int highCpu,highGpu;
 string loadAdvice="";
 string liveMetric,summaryBefore,specsBefore;
 int outputCode{get{return hs[index];}}
 string outputName{get{return hs[index]+"p";}}
 static readonly string logPath=Path.Combine(Application.StartupPath,"capture.log");
 readonly System.Collections.Concurrent.ConcurrentQueue<string> logQueue=new System.Collections.Concurrent.ConcurrentQueue<string>();
 int flushing;
 Button settings;
 Label folderTitle;
 Process worker;
 Button start,end,choose,recent,open,mode;
 Label title,sub,state,elapsed,profile,folder,info,counter,rightTitle,rightInfo,specs,recommend,rateNote;
 CheckBox game,mic,sounds,hardware,cursor;
 NumericUpDown bits;
 Panel rail;
 Label L(string text,int x,int y,int w,int h,float size,Color color,bool bold=false){
  var l=new Label{Text=text,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false,Bounds=new Rectangle(x,y,w,h)};
  Controls.Add(l);return l;
 }
 Button B(string text,int x,int y,int w,int h,Action click){
  var b=new Chip{Text=text,Bounds=new Rectangle(x,y,w,h),BackColor=panel,ForeColor=Color.White,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,FontStyle.Bold)};
  b.Click+=(s,e)=>click();Controls.Add(b);return b;
 }
 CheckBox Check(string text,int x,int y,int w,string tip){
  var b=new CheckBox{Text=text,Bounds=new Rectangle(x,y,w,30),ForeColor=Color.White,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10)};
  Controls.Add(b);tips.SetToolTip(b,tip);b.CheckedChanged+=(s,e)=>{if(!changing){Save();RefreshUI();}};return b;
 }
 void Line(int y){Controls.Add(new Panel{Bounds=new Rectangle(26,y,848,1),BackColor=panel});}
 void Header(string name,int x,int y,int w,string hint){
  var l=L(name,x,y,w,24,9,soft,true);tips.SetToolTip(l,hint);Help(this,x+w,y,name,hint);
 }
 [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int val,int size);
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);}
 protected override void WndProc(ref Message m){if(m.Msg==0x312){int i=m.WParam.ToInt32()-101;if(i>=0&&i<5)Dispatch(i);}base.WndProc(ref m);}
 public KajuRecorder(){
  changing=true;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
  bindings=(Keys[])defaults.Clone();Text="Kaju Recorder";BackColor=ink;ClientSize=new Size(900,654);
  FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
  Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);config=Path.Combine(Application.StartupPath,"settings.txt");folders[0]=folders[1]=Path.Combine(Application.StartupPath,"Recordings");
  Controls.Add(new PictureBox{Bounds=new Rectangle(26,17,50,50),SizeMode=PictureBoxSizeMode.Zoom,Image=Image.FromStream(typeof(KajuRecorder).Assembly.GetManifestResourceStream("Brand.png"))});
  title=L("",88,12,245,36,19,Color.White,true);sub=L("",90,48,242,21,8,mint,true);
  settings=B("Settings",337,23,110,41,Preferences);
  tips.SetToolTip(settings,"Choose folders, close to tray, SSD caching and local performance readings.");
  keyButton=B("Hotkeys",455,23,108,41,EditKeys);
  recent=B("Play last clip",572,23,133,41,PlayLast);
  mode=B("ValRec",716,19,158,49,SwitchMode);mode.Font=new Font("Segoe UI",12,FontStyle.Bold);
  Line(82);
  for(int j=0;j<3;j++){int i=j;tiers[i]=B(names[i],26+i*187,98,179,43,()=>Preset(i));tips.SetToolTip(tiers[i],levels[i]+" recommended. Change any setting after applying.");}
  state=L("Main display",26,98,225,40,16,Color.White,true);profile=L("",240,98,338,40,10,soft,true);
  Header("RESOLUTION",26,156,102,"Size of the saved video. Kaju scales from the source window. Lower resolutions use less GPU time.");
  Header("FRAME RATE",211,156,103,"Video frames per second, independent of monitor Hz. A higher target requires more processing.");
  Header("QUALITY / BITRATE",399,156,153,"Video quality in megabits per second. Higher values keep more detail and take more storage.");
  for(int j=0;j<3;j++){int i=j;sizes[i]=B(heights[i]+"p",26,188+i*52,167,46,()=>{hs[index]=heights[i];SuggestBits();});}
  for(int j=0;j<4;j++){int i=j;speeds[i]=B(rates[i]+" fps",211,188+i*39,168,35,()=>{fs[index]=rates[i];SuggestBits();});}
  bits=new NumericUpDown{Minimum=1,Maximum=50,Value=5,Font=new Font("Segoe UI",15,FontStyle.Bold),BackColor=panel,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle,Bounds=new Rectangle(399,191,97,38)};
  Controls.Add(bits);L("Mbps",505,191,72,35,11,soft,true);
  bits.ValueChanged+=(s,e)=>{if(!changing){qualityMode[index]=0;mb[index]=(int)bits.Value;RefreshUI();Save();}};
  rateNote=L("",399,232,183,25,9,soft);
  hardware=Check("GPU encoding",399,265,178,"ValRec 720p30 can encode directly from GPU surfaces with the mic off. Other ValRec presets try Quick Sync.");
  cursor=Check("Show cursor",399,228,174,"Include your pointer in normal screen recordings. ValRec always hides the desktop cursor.");cursor.Checked=true;
  quality=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(399,303,180,32),Font=new Font("Segoe UI",10),FlatStyle=FlatStyle.Flat,BackColor=panel,ForeColor=Color.White};
  quality.Items.AddRange(new object[]{"Custom bitrate","Performance boost","Balanced","High quality","Ultra quality"});
  Controls.Add(quality);
  tips.SetToolTip(quality,"Performance boost selects 720p30, 3 Mbps and GPU encoding. Other presets tune bitrate for the chosen size and FPS. Edit Mbps for custom quality.");
  quality.SelectionChangeCommitted+=(s,e)=>{
   int q=quality.SelectedIndex;qualityMode[index]=q;
   if(q==1){hs[index]=720;fs[index]=30;hardware.Checked=true;}
   if(q==0){Save();RefreshUI();}else SuggestBits();
  };
  Header("AUDIO",26,360,58,"Normal mode uses desktop audio. ValRec uses the game process. Enable the mic separately for commentary.");
  game=Check("System audio",26,389,165,"Off excludes output audio. ValRec isolates the game process.");
  mic=Check("Microphone",211,389,165,"Mix your default microphone. Off keeps your voice private.");
  sounds=Check("Sound cues",399,389,174,"Play a cue at start, stop and verified save.");sounds.Checked=true;
  folderTitle=L("",26,438,222,24,9,soft,true);
  Help(this,249,438,"Save folder","Change affects this mode only. Settings lets you choose both folders. Existing clips stay where they are.");
  folder=L("",26,467,325,36,10,Color.White);folder.Cursor=Cursors.Hand;folder.Click+=(s,e)=>OpenFolder();
  choose=B("Change",360,465,105,39,Pick);open=B("Open",474,465,105,39,OpenFolder);
  rail=new Panel{Bounds=new Rectangle(599,98,275,406),BackColor=Color.FromArgb(23,30,43)};Controls.Add(rail);
  rail.Paint+=(s,e)=>{var g=e.Graphics;using(var b=new SolidBrush(val?red:mint))g.FillPolygon(b,new Point[]{new Point(0,0),new Point(275,0),new Point(275,5),new Point(187,5),new Point(171,12),new Point(0,12)});
   using(var p=new Pen(Color.FromArgb(62,76,93),1))for(int i=0;i<6;i++)g.DrawLine(p,207+i*9,43,218+i*9,24);};
  rightTitle=L("",18,21,190,27,10,mint,true);rightTitle.Parent=rail;
  elapsed=L("00:00:00",16,47,248,51,28,Color.White,true);elapsed.Parent=rail;elapsed.Font=new Font("Consolas",29,FontStyle.Bold);
  rightInfo=L("",19,101,245,34,10,soft,true);rightInfo.Parent=rail;
  specs=L("",19,140,239,163,10,Color.White);specs.Parent=rail;specs.TextAlign=ContentAlignment.TopLeft;
  specs.Click+=(s,e)=>{if(val&&File.Exists(deviceFile))try{Process.Start(new ProcessStartInfo(deviceFile){UseShellExecute=true});}catch{Notice(deviceFile);}};
  recommend=L("",19,309,238,83,10,mint,true);recommend.Parent=rail;recommend.TextAlign=ContentAlignment.TopLeft;
  start=B("",26,523,300,53,StartClip);pauseButton=B("",336,523,227,53,PauseToggle);end=B("",573,523,301,53,StopClip);
  info=L("",26,579,675,27,9,soft);counter=L("",704,579,170,27,9,mint,true);
  SetupTray();SetupUpdates();ReadSettings();LoadMode();timer.Tick+=(s,e)=>TickClip();
  Shown+=(s,e)=>{if(Storage.HasRecovery())Notice("Unfinished files found. Open Settings > Cache folder to recover them.");};
  tips.SetToolTip(mode,"ValRec records only Valorant. A local device check is required to enter. Back returns to Normal.");
  tips.SetToolTip(keyButton,"Set one group of keyboard shortcuts for both modes and every preset.");
  tips.SetToolTip(bits,"1 to 50 Mbps. Try 4–6 for 720p or 8–12 for 1080p.");
  tips.SetToolTip(rightInfo,"Selected output, frame rate target and video bitrate. Saved FPS may differ.");
  tips.SetToolTip(counter,"Frames submitted while recording. After saving, this shows encoded frames divided by clip duration.");
  using(var g=CreateGraphics()){var area=Screen.PrimaryScreen.WorkingArea;float scale=Math.Min(g.DpiX/96f,Math.Min((area.Width-22)/900f,(area.Height-55)/654f));if(scale!=1)Scale(new SizeF(scale,scale));}
 }
 void ReadSettings(){
  if(!File.Exists(config))return;
  try{
   string[] v=File.ReadAllLines(config);
   if(Path.IsPathRooted(v[0]))folders[0]=folders[1]=v[0];
   for(int i=0;i<5;i++)bindings[i]=(Keys)int.Parse(v[i+9]);
   sounds.Checked=bool.Parse(v[5]);track[1]=bool.Parse(v[3]);voice[1]=bool.Parse(v[4]);
   if(v.Length>26&&v[14]=="v2"){
    for(int i=0;i<2;i++){int n=15+i*5;hs[i]=int.Parse(v[n]);fs[i]=int.Parse(v[n+1]);mb[i]=Math.Max(1,Math.Min(50,int.Parse(v[n+2])));gpu[i]=bool.Parse(v[n+3]);track[i]=bool.Parse(v[n+4]);}
    voice[0]=bool.Parse(v[25]);cursor.Checked=bool.Parse(v[26]);
    if(v.Length>27&&Path.IsPathRooted(v[27]))folders[1]=v[27];
    if(v.Length>29)cacheEnabled=v[29]!="False";
    if(v.Length>30)diagnostics=v[30]!="False";
    for(int j=0;j<2;j++){int q;if(v.Length>32+j&&int.TryParse(v[32+j],out q)&&q>=0&&q<5)qualityMode[j]=q;}
    if(v.Length>28)toTray=!string.Equals(v[28],"False",StringComparison.OrdinalIgnoreCase);
   }else{hs[1]=int.Parse(v[1]);fs[1]=int.Parse(v[2]);}
  }catch{bindings=(Keys[])defaults.Clone();}
  for(int i=0;i<2;i++){if(Array.IndexOf(heights,hs[i])<0)hs[i]=720;if(Array.IndexOf(rates,fs[i])<0)fs[i]=30;}
 }
 bool Save(){
  if(changing)return false;
  track[index]=game.Checked;voice[index]=mic.Checked;gpu[index]=hardware.Checked;
  try{
   var v=new System.Collections.Generic.List<string>{folders[0],hs[1].ToString(),fs[1].ToString(),track[1].ToString(),voice[1].ToString(),sounds.Checked.ToString(),(hs[1]==480?854:hs[1]*16/9).ToString(),"False","False"};
   foreach(var k in bindings)v.Add(((int)k).ToString());v.Add("v2");
   for(int i=0;i<2;i++)v.AddRange(new[]{hs[i].ToString(),fs[i].ToString(),mb[i].ToString(),gpu[i].ToString(),track[i].ToString()});
   v.Add(voice[0].ToString());v.Add(cursor.Checked.ToString());v.Add(folders[1]);v.Add(toTray.ToString());v.Add(cacheEnabled.ToString());v.Add(diagnostics.ToString());v.Add("False");foreach(int q in qualityMode)v.Add(q.ToString());
   File.WriteAllLines(config+".new",v);
   if(File.Exists(config))File.Replace(config+".new",config,null);else File.Move(config+".new",config);
   return true;
  }catch{info.Text="Cannot save settings. Check write access to the Kaju Recorder folder.";return false;}
 }
 void TrayHint(){
  if(!val)recommend.Text=toTray?"X hides Kaju and keeps recording.\r\nQuit from the tray menu.":"X saves any active recording and quits Kaju.";
 }
 void QuickStart(){specs.Font=game.Font;specs.Text="PRIMARY DISPLAY\r\nYour entire main screen is captured, including other apps.\r\n\r\nQUICK START\r\nPress "+ShortName(0)+" to record. "+ShortName(1)+" saves your clip.";}
 void LoadMode(){
  tips.SetToolTip(specs,"");changing=true;game.Checked=track[index];mic.Checked=voice[index];hardware.Checked=gpu[index];bits.Value=mb[index];
  game.Text=val?"Game audio":"System audio";cursor.Visible=!val;rateNote.Visible=val;quality.SelectedIndex=qualityMode[index];mode.Text=val?"‹   Normal":"ValRec";mode.BackColor=val?panel:red;
  title.Text=val?"VALREC":"Kaju Recorder";sub.Text=val?"VALORANT    /    GAME WINDOW ONLY":"NORMAL    /    PRIMARY DISPLAY";
  sub.ForeColor=val?Color.FromArgb(255,92,106):mint;
  foreach(Control control in Controls)if(control is Chip){((Chip)control).combat=val;control.Invalidate();}
  BackColor=val?Color.FromArgb(20,18,28):ink;
  foreach(var b in tiers)b.Visible=val;state.Visible=profile.Visible=!val;
  rail.BackColor=val?Color.FromArgb(39,26,37):Color.FromArgb(23,30,43);rail.Invalidate();
  specs.Cursor=val?Cursors.Hand:Cursors.Default;
  rightTitle.ForeColor=recommend.ForeColor=val?Color.FromArgb(255,110,120):mint;
  if(val)specs.Text=report;else QuickStart();
  folderTitle.Text=val?"VALREC   /   SAVE FOLDER":"NORMAL   /   SAVE FOLDER";
  if(val)recommend.Text="Suggested  /  "+names[tier]+"\r\n"+levels[tier]+"\r\nAll presets are editable.";else TrayHint();
  changing=false;Status("READY");info.Text=val?"Start in Valorant. Alt+Tab keeps time and switches video to black.":"Ready to record your main screen. Check for private windows first.";RefreshUI();
 }
 void Status(string s){rightTitle.Text=s;tray.Text="Kaju Recorder  ·  "+s;}
 void SuggestBits(){
  int baseline=hs[index]==480?(fs[index]>40?4:2):hs[index]==720?(fs[index]>40?6:4):(fs[index]>40?12:8);
  int q=qualityMode[index];
  if(q==0)qualityMode[index]=q=2;
  mb[index]=q==1?Math.Max(1,baseline*3/4):q==3?baseline*3/2:q==4?baseline*2:baseline;
  changing=true;bits.Value=mb[index];changing=false;RefreshUI();Save();
 }
 void Preset(int i){qualityMode[1]=2;hs[1]=heights[i];fs[1]=new[]{30,50,60}[i];hardware.Checked=true;SuggestBits();}
 void RefreshUI(){
  bool idle=worker==null&&!verifying&&!waiting&&!gate;
  UpdateKeys();UpdateButtonState();start.Enabled=idle;end.Enabled=waiting||worker!=null&&!stopping;
  pauseButton.Enabled=worker!=null&&announced&&!stopping;
  start.BackColor=val?red:mint;start.ForeColor=val?Color.White:ink;end.BackColor=end.Enabled?red:panel;
  recent.Enabled=idle&&lastClip!=null;
  foreach(Control c in new Control[]{settings,mode,keyButton,bits,hardware,game,mic,cursor,choose})c.Enabled=idle;
  quality.Enabled=idle;
  bool previousChanging=changing;changing=true;quality.SelectedIndex=qualityMode[index];changing=previousChanging;
  for(int i=0;i<3;i++){Mark(sizes[i],hs[index]==heights[i],idle);Mark(tiers[i],hs[index]==heights[i]&&fs[index]==new[]{30,50,60}[i],idle);}
  for(int i=0;i<4;i++)Mark(speeds[i],fs[index]==rates[i],idle);
  profile.Text=Screen.PrimaryScreen.Bounds.Width+" × "+Screen.PrimaryScreen.Bounds.Height+"   →   "+(hs[index]==480?854:hs[index]*16/9)+" × "+hs[index];
  rightInfo.Text=outputName+"   /   "+fs[index]+" FPS   /   "+mb[index]+" Mbps";
  tips.SetToolTip(profile,"Output size is independent of your game settings.");
  if(val)tips.SetToolTip(rightInfo,hardware.Checked&&!mic.Checked?"Hardware capture preferred. Time away is excluded from fresh FPS.":"Standard game capture. Every resolution and FPS combination is available.");
  rateNote.Text="≈ "+Math.Round(mb[index]*7.5+((game.Checked||mic.Checked)?1.2:0))+" MB per minute";
  folder.Text=dir;tips.SetToolTip(folder,dir);
  if(waiting)end.Text="Cancel   ·   "+ShortName(1);
 }
 void Mark(Button b,bool active,bool enabled){b.Enabled=enabled;((Chip)b).active=active;b.Invalidate();}
 string PickFolder(IWin32Window owner,int i,string path){
  using(var d=new FolderBrowserDialog{SelectedPath=path,ShowNewFolderButton=true,Description="Choose where "+(i==0?"Normal":"ValRec")+" saves new recordings"}){
   if(d.ShowDialog(owner)!=DialogResult.OK)return path;
   if(d.SelectedPath.StartsWith(@"\\")){MessageBox.Show(owner,"Choose a local drive or a mapped drive.","Kaju Recorder");return path;}
   return d.SelectedPath;
  }
 }
 void Pick(){
  if(worker!=null||editing||waiting||gate)return;
  editing=true;
  try{
   var previous=dir;
   dir=PickFolder(this,index,previous);
   if(previous!=dir&&!Save())dir=previous;
   RefreshUI();
  }finally{editing=false;}
 }
 void Preferences(){
  if(worker!=null||editing||waiting||updating||gate||closing)return;
  editing=true;
  try{using(var d=Dialog("Kaju Recorder  /  Settings",595)){
   var heading=TextAt(d,"WINDOW",22,17,430,23);heading.ForeColor=mint;
   var keep=new CheckBox{Text="Keep Kaju in the system tray when I close it",Checked=toTray,Bounds=new Rectangle(23,48,450,32),ForeColor=Color.White,Cursor=Cursors.Hand};
   d.Controls.Add(keep);
   var hint=TextAt(d,"",23,84,438,47);
   Action explain=()=>{hint.Text=keep.Checked?"Closing with X keeps recording and hotkeys active. Use Quit in the tray menu to exit.":"Closing with X stops and saves the current recording before exiting Kaju.";};
   keep.CheckedChanged+=(a,b)=>explain();explain();
   var next=(string[])folders.Clone();
   var section=TextAt(d,"SAVE FOLDERS",22,146,420,24);section.ForeColor=mint;
   for(int j=0;j<2;j++){
    int i=j,y=176+76*i;
    TextAt(d,i==0?"Normal":"ValRec",23,y,260,24).ForeColor=Color.White;
    var path=new TextBox{ReadOnly=true,Text=next[i],Bounds=new Rectangle(24,y+28,305,30),BackColor=panel,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle};
    d.Controls.Add(path);
    var browse=Choice(d,"Browse",340,y+17,121);
    browse.Click+=(a,b)=>{next[i]=PickFolder(d,i,next[i]);path.Text=next[i];path.SelectionStart=path.Text.Length;path.ScrollToCaret();};
   }
   var cache=new CheckBox{Text="Use SSD cache for recordings saved to HDD",Checked=cacheEnabled,Bounds=new Rectangle(23,328,440,30),ForeColor=Color.White};
   var metrics=new CheckBox{Text="Live performance and local diagnostics",Checked=diagnostics,Bounds=new Rectangle(23,402,440,29),ForeColor=Color.White};
   d.Controls.Add(cache);d.Controls.Add(metrics);
   TextAt(d,"Uses "+Storage.CacheDirectory+" when available. Copies to your save folder after a verified stop.",24,358,440,42);
   tips.SetToolTip(metrics,"Local only. Shows available CPU, GPU, RAM, game FPS and sensor readings during capture. Performance samples go to capture.log.");
   var cacheFolder=Choice(d,"Cache folder",24,441,160);
   cacheFolder.Click+=(a,b)=>{try{if(Directory.Exists(Storage.CacheDirectory))Process.Start("explorer.exe","\""+Storage.CacheDirectory+"\"");else MessageBox.Show(d,"No cache folder yet. Kaju creates it on a supported SSD when needed.");}catch(Exception ex){MessageBox.Show(d,ex.Message);}};
   var logs=Choice(d,"View capture log",198,441,200);
   logs.Click+=(a,b)=>{try{if(File.Exists(logPath))Process.Start(new ProcessStartInfo("notepad.exe","\""+logPath+"\""){UseShellExecute=false});else MessageBox.Show(d,"Start a recording to create the log.");}catch(Exception ex){MessageBox.Show(d,ex.Message);}};
   var note=TextAt(d,Storage.HasRecovery()?"Cache contains unfinished files. Keep them for recovery.":"Existing clips stay in their original folders.",23,486,442,40);
   var cancel=Choice(d,"Cancel",24,539,129);cancel.DialogResult=DialogResult.Cancel;d.CancelButton=cancel;
   var apply=Choice(d,"Save settings",280,539,181);apply.BackColor=mint;apply.ForeColor=ink;d.AcceptButton=apply;
   apply.Click+=(a,b)=>{
    string normal=folders[0],vr=folders[1];bool old=toTray,wasCache=cacheEnabled,wasMetrics=diagnostics;cacheEnabled=cache.Checked;diagnostics=metrics.Checked;
    folders[0]=next[0];folders[1]=next[1];toTray=keep.Checked;
    if(!Save()){folders[0]=normal;folders[1]=vr;toTray=old;cacheEnabled=wasCache;diagnostics=wasMetrics;note.Text=info.Text;return;}
    TrayHint();RefreshUI();Notice("Settings saved.");d.Close();
   };
   d.ShowDialog(this);
  }}finally{editing=false;}
 }
 void OpenFolder(){try{Directory.CreateDirectory(dir);Process.Start("explorer.exe","\""+dir+"\"");}catch(Exception e){Notice(e.Message);}}
 void PlayLast(){try{if(File.Exists(lastClip))Process.Start(new ProcessStartInfo(lastClip){UseShellExecute=true});else Notice("The clip has moved or was deleted.");}catch(Exception e){Notice(e.Message);}}


 string report;
 static readonly string deviceFile=Path.Combine(Application.StartupPath,"ValRec-device.txt");
 static string Wmi(string table,string key){
  var result=new System.Collections.Generic.List<string>();
  try{using(var q=new System.Management.ManagementObjectSearcher("SELECT "+key+" FROM "+table)){
   q.Options.Timeout=TimeSpan.FromSeconds(5);
   using(var rows=q.Get())foreach(System.Management.ManagementObject row in rows)using(row)result.Add(Convert.ToString(row[key]).Trim());
  }}catch{}
  return result.Count==0?"Unavailable":string.Join(" + ",result.ToArray());
 }
 static string GameDisk(){
  string location=null;
  try{using(var k=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Riot Game valorant.live"))if(k!=null)location=k.GetValue("InstallLocation") as string;}catch{}
  if(string.IsNullOrEmpty(location))try{
   string meta=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"Riot Games\Metadata\valorant.live\valorant.live.product_settings.yaml");
   if(File.Exists(meta))foreach(string line in File.ReadLines(meta))if(line.TrimStart().StartsWith("product_install_full_path:"))location=line.Substring(line.IndexOf(':')+1).Trim(' ','"','\'').Replace('/','\\');
  }catch{}
  foreach(var drive in DriveInfo.GetDrives())try{
   if(drive.DriveType!=DriveType.Fixed||!drive.IsReady)continue;
   string root=drive.Name;
   if((!string.IsNullOrEmpty(location)&&location.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(location))||File.Exists(Path.Combine(root,@"Riot Games\VALORANT\live\VALORANT.exe")))
    return root.Substring(0,2)+"   "+(drive.AvailableFreeSpace>>30)+" GB free";
  }catch{}
  return "Install drive not found";
 }
 static string[] Scan(){
  string cpu=Wmi("Win32_Processor","Name"),gpuName=Wmi("Win32_VideoController","Name"),disk=GameDisk();
  long bytes;long.TryParse(Wmi("Win32_ComputerSystem","TotalPhysicalMemory"),out bytes);
  int ram=(int)Math.Round(bytes/1073741824.0);
  string pretty=ram==0?"Unavailable":ram+" GB";
  int rec=Recommend(cpu,gpuName,ram);
  return new[]{cpu,gpuName,pretty,disk,rec.ToString()};
 }
 static int Recommend(string cpu,string cards,int ram){
  bool fast=System.Text.RegularExpressions.Regex.IsMatch(cards,@"RTX [345]\d{3}|RX [67]\d{3}|Arc A7",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
  bool small=System.Text.RegularExpressions.Regex.IsMatch(cards,@"MX[1-3]|GT 7|GT 10|HD Graphics|Vega [36]",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
  if(ram<9||(!fast&&small)||cards=="Unavailable"||cpu.Contains("Celeron"))return 0;
  return fast&&ram>=16?2:1;
 }
 async void SwitchMode(){
  if(worker!=null||gate||verifying||waiting||updating||editing)return;
  if(val){val=false;LoadMode();return;}
  gate=editing=true;RefreshUI();open.Enabled=sounds.Enabled=false;
  try{
   using(var splash=new Panel{BackColor=Color.FromArgb(20,19,30),Dock=DockStyle.Fill}){
    float p=0;Controls.Add(splash);splash.BringToFront();
    splash.Paint+=(o,e)=>{
     int w=splash.Width,h=splash.Height;var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
     float r=(w*.08f+w*.75f*p);
     using(var b=new SolidBrush(red))g.FillPolygon(b,new PointF[]{new PointF(w/2-r,h/2-r),new PointF(w/2+r,h/2-r),new PointF(w/2+r*.71f,h/2+r),new PointF(w/2-r*1.3f,h/2+r)});
     using(var f=new Font("Segoe UI",15+32*p,FontStyle.Bold))TextRenderer.DrawText(g,"VALREC",f,splash.ClientRectangle,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    };
    for(int i=0;i<=14&&!IsDisposed;i++){p=i/14f;splash.Invalidate();await System.Threading.Tasks.Task.Delay(16);}
   }
   if(IsDisposed)return;
   using(var d=Dialog("ValRec  /  Local device check",435)){
    d.BackColor=Color.FromArgb(22,23,34);
    var bar=new Panel{Bounds=new Rectangle(0,0,486,5),BackColor=red};d.Controls.Add(bar);
    var cap=TextAt(d,"VALREC   /   DEVICE CHECK",26,21,435,23);cap.ForeColor=Color.FromArgb(255,102,115);
    var heading=TextAt(d,"Allow a local hardware check?",24,48,447,48);heading.Font=new Font("Segoe UI",17,FontStyle.Bold);heading.ForeColor=Color.White;
    var body=TextAt(d,"Kaju needs permission to read your CPU, GPU, RAM, Valorant install location and free space on its drive. This helps suggest a preset. Nothing is locked.",26,101,434,88);
    var privacy=TextAt(d,"These details stay on this PC. Kaju never uploads them. You can inspect or delete the report here:",26,191,430,61);
    var path=TextAt(d,deviceFile,26,256,431,53);path.ForeColor=mint;path.UseMnemonic=false;
    var progress=new ProgressBar{Bounds=new Rectangle(26,324,430,6),Style=ProgressBarStyle.Marquee,MarqueeAnimationSpeed=22,Visible=false};d.Controls.Add(progress);
    var no=Choice(d,"No, go back",26,367,153);
    var yes=Choice(d,"Allow local check",192,367,264);yes.BackColor=red;
    no.Click+=(s,e)=>d.Close();
    bool fetched=false;
    yes.Click+=async(s,e)=>{
     if(fetched){d.DialogResult=DialogResult.OK;return;}
     no.Enabled=yes.Enabled=false;progress.Visible=true;heading.Text="Checking your device…";body.Text="Reading processor, graphics, memory and game drive. This stays local.";
     try{
      var task=System.Threading.Tasks.Task.Run(()=>Scan());
      if(await System.Threading.Tasks.Task.WhenAny(task,System.Threading.Tasks.Task.Delay(15000))!=task)throw new IOException("The check timed out. Please retry.");
      var data=await task;if(d.IsDisposed||!d.Visible)return;
      tier=int.Parse(data[4]);report="CPU   "+data[0]+"\r\nGPU   "+data[1]+"\r\nRAM   "+data[2]+"\r\nGAME   "+data[3];
      File.WriteAllText(deviceFile,report+"\r\nSuggested preset   "+names[tier]);
      fetched=true;heading.Text="Device check complete";body.Text="Details fetched. You can use ValRec now.\r\nSuggested preset   "+names[tier]+"  ·  "+levels[tier]+".\r\nChange any option whenever you want.";
      yes.Text="Use ValRec";no.Text="Back";
     }catch(Exception ex){if(!d.IsDisposed){heading.Text="Could not finish the check";body.Text=ex.Message;yes.Text="Retry";}}
     finally{if(!d.IsDisposed){progress.Visible=false;no.Enabled=yes.Enabled=true;}}
    };
    if(d.ShowDialog(this)==DialogResult.OK&&fetched){
     val=true;LoadMode();specs.Font=updateStatus.Font;tips.SetToolTip(specs,report+"\r\n"+deviceFile);
    }
   }
  }finally{gate=editing=false;if(!IsDisposed){open.Enabled=sounds.Enabled=true;RefreshUI();}}
 }


 bool ActiveGame(){
  uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
  try{using(var p=Process.GetProcessById((int)pid))return string.Equals(p.ProcessName,TargetName,StringComparison.OrdinalIgnoreCase);}catch{return false;}
 }
 void StartClip(){
  if(worker!=null||gate||editing||stopping||waiting||verifying||closing||updating)return;
  if(val&&!ActiveGame()){
   waiting=true;Status("WAITING");info.Text="Switch to Valorant within 30 seconds. Recording starts when it has focus.";
   phaseClock.Restart();timer.Start();RefreshUI();return;
  }
  StartWorker();
 }
 async void StartWorker(){
  // A sleeping HDD can take seconds to respond. Let F10 cancel preparation
  // and keep the hotkey and tray message pump responsive during drive checks.
  timer.Stop();gate=waiting=true;Status("PREPARING");RefreshUI();
  info.Text="Checking the save folder and available space...";
  try{
   int id=0;
   if(val){uint u;var w=Target(0,true);GetWindowThreadProcessId(w,out u);id=(int)u;if(id<=0)throw new IOException("Game window unavailable.");}
   int i=index;Save();
   string folderPath=dir;
   string destination=Path.Combine(folderPath,"KajuRecorder_"+DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff")+"_"+outputName+fs[i]+".mp4");
   bool useCache=cacheEnabled;
   string pending=await System.Threading.Tasks.Task.Run(()=>{
    Directory.CreateDirectory(folderPath);
    if(new DriveInfo(Path.GetPathRoot(folderPath)).AvailableFreeSpace<256L*1024*1024)throw new IOException("Free at least 256 MB on the recording drive first.");
    return Storage.Prepare(destination,useCache);
   });
   if(IsDisposed||closing)return;
   gate=false;
   if(!waiting){RefreshUI();return;}
   waiting=false;
   if(val&&!ActiveGame())throw new IOException("The game lost focus during setup. Press your start key again in game.");
   file=destination;temp=pending;
   var psi=new ProcessStartInfo(Application.ExecutablePath,"worker "+id+" \""+temp+"\" "+outputCode+" "+fs[i]+" "+mb[i]+" "+(game.Checked?1:0)+" "+(mic.Checked?1:0)+" "+(hardware.Checked?1:0)+" "+(cursor.Checked?1:0)){
    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=System.Text.Encoding.UTF8,RedirectStandardInput=true};
   var p=new Process{StartInfo=psi};
   error=null;done=announced=stopping=low=paused=muted=black=false;watch.Reset();counter.Text="";counter.ForeColor=mint;tips.SetToolTip(counter,"Fresh FPS counts new game captures, excluding time away. Orange means capture is falling behind.");elapsed.Text="00:00:00";
   p.Start();worker=p;Status("STARTING");phaseClock.Restart();timer.Start();RefreshUI();
   info.Text=val?"Capturing only the game window.":(toTray?"Capturing your main display. X hides Kaju in the tray.":"Capturing your main display. X saves the clip and quits.");
   specsBefore=specs.Text;summaryBefore=recommend.Text;
   nextSample=0;liveMetric=loadAdvice="";highCpu=highGpu=0;
   LogClip("START "+outputName+" fps="+fs[i]+" mbps="+mb[i]+" audio="+game.Checked+" cache="+Storage.IsCached(temp)+" mode="+(val?"ValRec":"Normal")+" mic="+mic.Checked+" gpu="+hardware.Checked);
   if(diagnostics){
    try{monitor=new Telemetry(id);}catch(Exception err){LogClip("Counters unavailable "+err.Message);}
   }
   if(Storage.IsCached(temp))info.Text+="  /  SSD cache";
   Observe(p,game.Checked||mic.Checked);
  }catch(Exception ex){
   if(IsDisposed)return;
   gate=waiting=false;timer.Stop();Status("READY");Notice(ex.Message);RefreshUI();
  }
 }
 void LogClip(string message){
  if(logQueue.Count>=256&&!message.StartsWith("END "))return;
  logQueue.Enqueue(DateTime.Now.ToString("s")+" "+Path.GetFileName(file)+" "+message);
  if(logQueue.Count>=12||message.StartsWith("START ")||message.StartsWith("END "))FlushLog();
 }
 void FlushLog(){
  if(Interlocked.Exchange(ref flushing,1)!=0)return;
  System.Threading.Tasks.Task.Run(()=>{
   try{
    var text=new System.Text.StringBuilder();
    string line;while(logQueue.TryDequeue(out line))text.AppendLine(line);
    if(text.Length>0)File.AppendAllText(logPath,text.ToString());
   }catch{}finally{
    Interlocked.Exchange(ref flushing,0);
    if(!logQueue.IsEmpty)FlushLog();
   }
  });
 }
 static string Metric(string line,string key){
  foreach(string part in line.Split(' '))if(part.StartsWith(key+"="))return part.Substring(key.Length+1);
  return "-";
 }
 void Sample(){
  if(monitor==null||stopping||phaseClock.ElapsedMilliseconds<nextSample)return;
  nextSample=phaseClock.ElapsedMilliseconds+1000;
  specs.Text=monitor.Details;
  tips.SetToolTip(specs,monitor.Details);
  recommend.Text=(Storage.IsCached(temp)?"SSD CACHE":"DIRECT SAVE")+(liveMetric.Length>0?"\r\n"+liveMetric:"\r\n"+monitor.Summary);
  LogClip("SYSTEM "+monitor.LogLine);
  highCpu=!paused&&!black&&monitor.CpuPercent>=95?highCpu+1:0;
  highGpu=!paused&&!black&&monitor.GpuPercent>=97?highGpu+1:0;
  string previous=loadAdvice;
  loadAdvice=highCpu>=5?"CPU near full use. Close background tasks or cap game FPS to leave room for capture.":
    highGpu>=5?"GPU near full use. Try lowering game graphics or capping game FPS.":"";
  if(!announced||paused||black)return;
  if(loadAdvice.Length>0)info.Text=loadAdvice;
  else if(previous.Length>0&&info.Text==previous)info.Text=val?"Game window only.":"Capturing your main display.";
 }
 async void Observe(Process p,bool audio){
  double average=0,duration=0;int gap=0,real=0,active=0,awayFrames=0;bool hasRate=false;string reasonToStop=null;
  try{
   string line;
   while((line=await p.StandardOutput.ReadLineAsync())!=null){
    if(line.StartsWith("MUX ")){phaseClock.Restart();continue;}
    if(line.StartsWith("METRIC ")){
     if(diagnostics){
      LogClip(line);
      liveMetric=Metric(line,"mode")=="surface"
       ?"Queue "+Metric(line,"queued")+"   /   Drops "+Metric(line,"dropped")+"\r\nEncode "+Metric(line,"sendMs")+" ms   /   Age "+Metric(line,"ageMs")+" ms"
       :"FFmpeg   /   Age "+Metric(line,"ageMs")+" ms\r\nSkipped slots   "+Metric(line,"skipped");
      tips.SetToolTip(recommend,line);
     }
     continue;
    }
    if(!line.StartsWith("N ")&&(diagnostics||!line.StartsWith("RATE ")))LogClip(line);
    if(line=="AUTO"&&!low&&reasonToStop==null)reasonToStop="Capture source ended.";
    if(line.StartsWith("N ")){
     if(!announced&&!stopping){ConfirmStart();Status(black?"AWAY":"RECORDING");}
     if(!hasRate)counter.Text=val&&hardware.Checked&&!mic.Checked?"Measuring...":line.Substring(2)+" frames";
    }else if(line.StartsWith("RATE ")&&!stopping&&!paused&&!black){
     int rate;
     if(int.TryParse(line.Substring(5),out rate)){
      hasRate=true;counter.Text=rate+" fresh fps";
      bool slow=rate<fs[index]*0.90;
      counter.ForeColor=slow?Color.Orange:mint;
      info.Text=loadAdvice.Length>0?loadAdvice:"Target "+fs[index]+" FPS"+(slow?"   ·   Capture behind. Try a lower preset next clip.":"   ·   Game window only");
     }
    }else if(line=="FINISH"){BeginSave();}
    else if(line=="DONE")done=true;
    else if(line.StartsWith("PACE ")){
     var parts=line.Split(' ');
     if(parts.Length==4){int.TryParse(parts[1],out real);int.TryParse(parts[2],out active);int.TryParse(parts[3],out awayFrames);}
    }
    else if(line=="STANDARD"){hasRate=true;counter.Text="Standard";info.Text="Quick Sync unavailable. Using standard window capture.";}
    else if(line=="LOW")low=true;
    else if(line.StartsWith("NOTICE "))reasonToStop=line.Substring(7);
    else if(line.StartsWith("ERROR "))error=line.Substring(6);
    else if(line=="BLACK"||line=="ACTIVE"){
     black=line=="BLACK";
     if(!stopping&&!paused)Status(black?"AWAY":"RECORDING");
     info.Text=black?"Black video while away. Return to Valorant to resume the picture.":"Valorant window only. Game capture restored.";
    }else if(line=="PAUSED"||line=="RESUMED"){
     paused=line=="PAUSED";if(paused)watch.Stop();else watch.Start();Status(paused?"PAUSED":black?"AWAY":"RECORDING");UpdateKeys();
    }else if(line=="MUTED"||line=="UNMUTED"){muted=line=="MUTED";Notice(muted?"Mic muted.":"Mic active.");}
   }
   await System.Threading.Tasks.Task.Run(()=>p.WaitForExit());
   LogClip("worker exit "+p.ExitCode);
   if(error!=null||p.ExitCode!=0||!done)throw new IOException(error??"Encoder stopped. Check disk space or try software encoding.");
   BeginSave();verifying=true;Status("CHECKING");info.Text="Checking MP4 tracks and playback…";timer.Stop();
   average=await System.Threading.Tasks.Task.Run(()=>Stats.Verify(temp,audio,out gap,out duration));
   // Both tracks may have been trimmed by the muxer. Check the recording
   // clock too, and preserve the original streams for recovery on mismatch.
   double expected=(active+(double)awayFrames)/fs[index];
   bool shortClip=active>0&&expected-duration>0.5;
   if(shortClip)LogClip("SHORT expected="+expected.ToString("0.00")+" seconds actual="+duration.ToString("0.00"));
   bool cached=Storage.IsCached(temp);
   if(cached){Status("COPYING");info.Text="Verifying your clip in the selected folder...";}
   string publishing=temp;
   var progress=new Progress<int>(n=>{if(verifying&&temp==publishing)info.Text="Saving to your folder  "+n+"%";});
   await System.Threading.Tasks.Task.Run(()=>Storage.Publish(publishing,file,progress));
   LogClip("PUBLISHED cache="+cached+" gapMs="+gap+" fps="+average.ToString("0.00"));
   lastClip=file;Status(shortClip?"CHECK CLIP":"SAVED");Cue(shortClip?null:savedCue);
   counter.Text=average.ToString("0.00")+" fps";
   if(active>0){
    // Clean up only this worker's own intermediate streams after validation.
    if(!shortClip)foreach(string suffix in new[]{".audio.m4a",".video.mp4"}){
     try{File.Delete(temp+suffix);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    double delivered=(double)fs[index]*real/active;
    counter.Text=delivered.ToString("0.00")+" fresh fps";
    counter.ForeColor=delivered<fs[index]*0.90?Color.Orange:mint;
    tips.SetToolTip(counter,real+" fresh captures in "+active+" active slots. Black time excluded. File rate "+average.ToString("0.00")+" fps.");
   }
   if(shortClip){
    counter.ForeColor=Color.Orange;
    Notice("Clip shorter than expected. Original tracks kept for recovery.");
    tips.SetToolTip(info,"Original tracks are beside "+temp);
   }else if(reasonToStop!=null)Notice(reasonToStop+" Saved available video.");
   else if(active>0&&!low){
    if(gap>=100)counter.ForeColor=Color.Orange;
    Notice("Saved  /  "+real+" fresh frames   ·   "+(active-real)+" missed   ·   Longest frame "+gap+" ms");
   }
   else if(gap>=100||average<fs[index]*0.90){
    counter.ForeColor=Color.Orange;
    Notice((low?"Low disk. ":"")+"Saved   /   Longest frame "+gap+" ms. Includes time away. Try a lower FPS if play stutters.");
   }else Notice((low?"Stopped for low disk space. ":"Saved  ·  ")+Path.GetFileName(file));
  }catch(Exception ex){
   Status("NOT SAVED");Cue(null);
   try{if(File.Exists(temp)&&new FileInfo(temp).Length==0)File.Delete(temp);}catch{}
   string reason=ex.Message+(File.Exists(temp)||File.Exists(temp+".video.mp4")?" Files retained at "+temp:"");
   LogClip(reason);Notice(reason);tips.SetToolTip(info,reason);
  }finally{
   if(monitor!=null){monitor.Dispose();monitor=null;}
   LogClip("END "+rightTitle.Text);
   specs.Text=specsBefore;recommend.Text=summaryBefore;tips.SetToolTip(recommend,"");tips.SetToolTip(specs,val?report:"");
   p.Dispose();worker=null;timer.Stop();watch.Stop();verifying=stopping=paused=muted=false;RefreshUI();
  }
  if(closing){
   // Give the background log writer a bounded chance to persist the final result.
   for(int i=0;i<30&&(!logQueue.IsEmpty||Volatile.Read(ref flushing)!=0);i++)
    await System.Threading.Tasks.Task.Delay(50);
   if(!IsDisposed)Close();
  }
 }
 void BeginSave(bool manual=false){
  if(stopping)return;
  stopping=true;phaseClock.Restart();watch.Stop();Status("SAVING");info.Text="Finishing the file. You can hide Kaju while it saves.";
  if(manual&&sounds.Checked&&announced)System.Media.SystemSounds.Asterisk.Play();RefreshUI();
 }
 void StopClip(){
  if(waiting){waiting=false;timer.Stop();Status("READY");info.Text="Start cancelled.";RefreshUI();return;}
  if(worker==null||stopping)return;
  BeginSave(true);
  try{worker.StandardInput.WriteLine("stop");}catch(IOException){}catch(InvalidOperationException){}
 }
 void TickClip(){
  if(waiting){
   if(ActiveGame())StartWorker();
   else if(phaseClock.Elapsed.TotalSeconds>=30){StopClip();Notice("Valorant did not get focus. Try again in game.");}
   return;
  }
  if(worker==null)return;
  Sample();
  var t=watch.Elapsed;elapsed.Text=((int)t.TotalHours).ToString("00")+t.ToString(@"\:mm\:ss");
  if(!stopping&&!announced&&phaseClock.Elapsed.TotalSeconds>22){error="No frames arrived. Check the capture source.";StopClip();}
  if(stopping&&!verifying&&phaseClock.Elapsed.TotalSeconds>95){
   timer.Stop();error="Saving timed out. No verified clip was published.";
   try{if(!worker.HasExited)worker.Kill();}catch{}
  }
 }
}
