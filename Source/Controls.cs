using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
static class PaintKit{
 public static GraphicsPath Round(RectangleF r,float s){
  var p=new GraphicsPath();float d=2*s;
  p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
  p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
 }
 public static void Box(Graphics g,RectangleF r,float radius,Color color){
  g.SmoothingMode=SmoothingMode.AntiAlias;
  using(var p=Round(r,radius))using(var b=new SolidBrush(color))g.FillPath(b,p);
 }
}
class Chip:Button {
 public bool active;
 public Chip(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;DoubleBuffered=true;UseVisualStyleBackColor=false;}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.Clear(Parent.BackColor);
  bool hover=Enabled&&ClientRectangle.Contains(PointToClient(Cursor.Position));
  Color bg=active?Color.FromArgb(83,43,46):BackColor;
  if(hover)bg=ControlPaint.Light(bg,.13f);
  if(!Enabled&&!active)bg=Color.FromArgb(31,33,40);
  var rect=new RectangleF(1,1,Width-2,Height-2);
  PaintKit.Box(g,rect,Height*.20f,bg);
  if(active||Focused)using(var p=PaintKit.Round(rect,Height*.20f))using(var pen=new Pen(active?Color.Coral:Color.White,1.4f))g.DrawPath(pen,p);
  var fg=active?Color.FromArgb(255,157,130):Enabled?ForeColor:Color.FromArgb(132,137,152);
  TextRenderer.DrawText(g,Text,Font,ClientRectangle,fg,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
 }
}
class HelpDot:Button{
 public HelpDot(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Help;Size=new Size(22,22);TabStop=true;}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
  var color=Focused?Color.Coral:Color.FromArgb(184,193,216);
  using(var p=new Pen(color,1.4f))g.DrawEllipse(p,2,2,Width-5,Height-5);
  TextRenderer.DrawText(g,"?",Font,ClientRectangle,color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
 }
}
partial class KajuRecorder {
 readonly Keys[] defaults={Keys.F9,Keys.F10,Keys.F8,Keys.F7,Keys.F6};
 readonly string[] actions={"Start recording","Stop and save","Pause or resume","Toggle microphone","Show or hide Kaju"};
 readonly string[] hints={"Start with the selected output while Valorant is focused.","Finish the recording and save an MP4. Wait for the save tone.","Pause video and audio together. Press again to continue the same clip.","Before recording, switch mic capture on or off. During recording, mute or unmute a mic enabled at the start. Window mode with Windows encoding only.","Hide to the tray or restore. Bringing Kaju to the front can end exclusive fullscreen capture."};
 Keys[] bindings;
 NotifyIcon tray;
 Button keyButton,pauseButton;
 bool editing,paused,muted;
 static string KeyText(Keys k){return new KeysConverter().ConvertToInvariantString(k);}
 string KeyName(int i){return KeyText(bindings[i]);}
 string ShortName(int i){return KeyName(i).Replace("Control+","Ctrl+").Replace("Shift+","⇧+");}
 void Help(Control parent,int x,int y,string title,string message){
  var q=new HelpDot{Location=new Point(x,y),AccessibleName="Help for "+title,Font=new Font("Segoe UI",9,FontStyle.Bold)};
  parent.Controls.Add(q);q.BringToFront();tips.SetToolTip(q,title+"\n"+message);
  q.Click+=(s,e)=>tips.Show(message,q,0,q.Height+3,9000);
 }
 void ShowMain(){Show();WindowState=FormWindowState.Normal;Activate();BringToFront();}
 void Dispatch(int i){
  if(editing||closing||updating||!Enabled)return;
  switch(i){
   case 0:StartClip();break;
   case 1:StopClip();break;
   case 2:PauseToggle();break;
   case 3:ToggleMic();break;
   case 4:if(Visible&&WindowState!=FormWindowState.Minimized)Hide();else ShowMain();break;
  }
 }
 void PauseToggle(){
  if(worker==null||stopping||!announced)return;
  try{worker.StandardInput.WriteLine(paused?"resume":"pause");}catch(System.Exception){}
 }
 void ToggleMic(){
  if(worker==null){if(mic.Enabled&&!waiting)mic.Checked=!mic.Checked;else Notice("Mic requires Windows encoding in window mode.");return;}
  if(!mic.Checked){Notice("Enable the mic before starting a clip.");return;}
  if(!stopping)try{worker.StandardInput.WriteLine(muted?"unmute":"mute");}catch(System.Exception){}
 }
 void Notice(string message){
  info.Text=message;
  if(!Visible||WindowState==FormWindowState.Minimized)tray.ShowBalloonTip(2400,Text,message,ToolTipIcon.Info);
 }
 void UpdateKeys(){
  if(waiting)return;
  start.Text="Start  ·  "+ShortName(0);end.Text="Save  ·  "+ShortName(1);
  pauseButton.Text=(paused?"Resume":"Pause")+"  ·  "+ShortName(2);
  for(int i=0;i<3;i++){
   var b=new[]{start,end,pauseButton}[i];tips.SetToolTip(b,actions[i]+"  "+KeyName(i)+"\n"+hints[i]);
   if(TextRenderer.MeasureText(b.Text,b.Font).Width>b.Width-10)b.Text=b.Text.Replace("  ·  ","\n");
  }
 }
 void Unbind(){for(int i=0;i<5;i++)UnregisterHotKey(Handle,101+i);}
 string Bind(Keys[] set){
  string failed="";
  for(int i=0;i<set.Length;i++){
   Keys k=set[i];uint mods=0x4000;
   if((k&Keys.Control)!=0)mods|=2;if((k&Keys.Shift)!=0)mods|=4;if((k&Keys.Alt)!=0)mods|=1;
   if(!RegisterHotKey(Handle,101+i,mods,(uint)(k&Keys.KeyCode)))failed+=KeyText(k)+" ";
  }
  return failed;
 }
 void SetupTray(){
  var showSignal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\Kaju.Show");
  var listener=System.Threading.ThreadPool.RegisterWaitForSingleObject(showSignal,(o,expired)=>{try{BeginInvoke((Action)ShowMain);}catch(InvalidOperationException){}},null,-1,false);
  FormClosed+=(s,e)=>{listener.Unregister(null);showSignal.Dispose();};
  tray=new NotifyIcon{Icon=Icon,Text="Kaju Recorder",Visible=true};
  var menu=new ContextMenuStrip{ShowImageMargin=false};tray.ContextMenuStrip=menu;
  tray.MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left)ShowMain();};
  menu.Items.Add("Open Kaju Recorder",null,(s,e)=>ShowMain());
  menu.Items.Add(new ToolStripSeparator());
  var items=new ToolStripMenuItem[4];
  for(int j=0;j<4;j++){int i=j;items[i]=new ToolStripMenuItem(actions[i]);menu.Items.Add(items[i]);items[i].Click+=(s,e)=>{if(i==0)StartButton();else Dispatch(i);};}
  menu.Items.Add(new ToolStripSeparator());
  menu.Items.Add("Open recordings",null,(s,e)=>OpenFolder());
  var options=menu.Items.Add("Recording settings",null,(s,e)=>{ShowMain();Customize();});
  var shortcuts=menu.Items.Add("Hotkeys",null,(s,e)=>{ShowMain();EditKeys();});
  menu.Items.Add(new ToolStripSeparator());
  var quit=menu.Items.Add("Quit Kaju Recorder",null,(s,e)=>{if(updating||editing)return;closing=true;CancelWait();Close();});
  menu.Opening+=(s,e)=>{
   bool ready=!editing&&!updating&&!closing&&Enabled;
   for(int i=0;i<4;i++)items[i].ShortcutKeyDisplayString=KeyName(i);
   items[0].Enabled=options.Enabled=shortcuts.Enabled=ready&&worker==null&&!waiting;
   items[1].Enabled=ready&&(waiting||worker!=null&&!stopping);
   items[2].Enabled=ready&&worker!=null&&announced&&!stopping;
   items[2].Text=paused?"Resume recording":"Pause recording";
   items[3].Text=worker==null?(mic.Checked?"Disable microphone":"Enable microphone"):(muted?"Unmute microphone":"Mute microphone");
   items[3].Enabled=ready&&!waiting&&(worker==null?mic.Enabled:mic.Checked&&!stopping);
   quit.Enabled=ready;
  };
  Shown+=(s,e)=>{string failed=Bind(bindings);if(failed!="")Notice("Unavailable: "+failed+" · Choose another shortcut in Hotkeys.");};
  FormClosing+=(s,e)=>{
   if(!closing&&!handedOff&&e.CloseReason!=CloseReason.WindowsShutDown){e.Cancel=true;Hide();return;}
   if(updating&&!handedOff){e.Cancel=true;return;}
   if(worker!=null){e.Cancel=true;closing=true;StopClip();return;}
   Unbind();tray.Visible=false;tray.Dispose();menu.Dispose();
  };
 }
 Form Dialog(string title,int h){
  return new Form{Text=title,ClientSize=new Size(486,h),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,BackColor=ink,ForeColor=Color.White,Font=new Font("Segoe UI",10),ShowInTaskbar=false,AutoScroll=true};
 }
 Label TextAt(Control parent,string text,int x,int y,int w,int h){
  var l=new Label{Text=text,Bounds=new Rectangle(x,y,w,h),TextAlign=ContentAlignment.MiddleLeft,ForeColor=soft};parent.Controls.Add(l);return l;
 }
 Button Choice(Form d,string text,int x,int y,int w){
  var b=new Chip{Text=text,Bounds=new Rectangle(x,y,w,40),ForeColor=Color.White,BackColor=panel};d.Controls.Add(b);return b;
 }
 void EditKeys(){
  if(editing||worker!=null||waiting||updating)return;
  editing=true;Unbind();bool registered=false;
  try{using(var d=Dialog("Global hotkeys",446)){
   var next=(Keys[])bindings.Clone();var boxes=new TextBox[5];
   var note=TextAt(d,"Click a field and press a key or combination. These shortcuts work with every output preset and in the tray.",24,12,440,56);
   for(int j=0;j<5;j++){
    int i=j,y=78+i*51;
    TextAt(d,actions[i],24,y,160,30);Help(d,190,y+4,actions[i],hints[i]);
    var box=new TextBox{ReadOnly=true,Bounds=new Rectangle(230,y,230,30),Font=new Font("Segoe UI",12),BackColor=panel,ForeColor=Color.White,TextAlign=HorizontalAlignment.Center,Text=KeyName(i),AccessibleName=actions[i]};
    boxes[i]=box;d.Controls.Add(box);
    box.KeyDown+=(s,e)=>{
     if(e.KeyCode==Keys.Tab)return;e.SuppressKeyPress=true;
     if(e.KeyCode==Keys.ControlKey||e.KeyCode==Keys.ShiftKey||e.KeyCode==Keys.Menu)return;
     if((e.Modifiers==Keys.None&&(e.KeyCode<Keys.F1||e.KeyCode>Keys.F24))||e.KeyCode==Keys.F12||e.KeyCode==Keys.LWin||e.KeyCode==Keys.RWin||e.KeyData==(Keys.Alt|Keys.F4)){
      note.Text="Use a function key or a combination such as Ctrl + Shift + R. F12 is reserved by Windows.";return;}
     next[i]=e.KeyData;box.Text=KeyText(e.KeyData);note.Text="Click Apply to test and save your shortcuts.";
    };
   }
   var reset=Choice(d,"Reset defaults",24,380,145);
   reset.Click+=(s,e)=>{next=(Keys[])defaults.Clone();for(int i=0;i<5;i++)boxes[i].Text=KeyText(next[i]);};
   var apply=Choice(d,"Apply",317,380,145);apply.BackColor=Color.Coral;apply.ForeColor=ink;
   apply.Click+=(s,e)=>{
    if(new System.Collections.Generic.HashSet<Keys>(next).Count!=5){note.Text="Each action needs a different shortcut.";return;}
    string failed=Bind(next);if(failed!=""){Unbind();note.Text="Already in use: "+failed+" Choose another shortcut.";return;}
    registered=true;bindings=next;Save();UpdateKeys();info.Text="Hotkeys saved. Use "+KeyName(0)+" to start inside Valorant.";d.Close();
   };
   d.ShowDialog(this);
  }}finally{editing=false;if(!registered){string f=Bind(bindings);if(f!="")Notice("Shortcut unavailable: "+f);}}
 }
 static readonly string[] resolutions={
  "640x480","800x600","960x720","1024x576","1024x768","1152x648","1280x720","1280x800","1280x960","1280x1024","1366x768","1400x1050","1440x900","1440x1080","1600x900","1600x1200","1680x1050","1856x1392","1920x1080","1920x1200","1920x1440","2048x1536","2560x1080","2560x1440","2560x1600","3440x1440","3840x2160"};
 static readonly int[] targets={24,25,30,48,50,60,72,75,90,100,120,144,165,180,200,240};
 ComboBox Drop(Form d,int x,int y,int w,string name){
  var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(x,y,w,34),Font=new Font("Segoe UI",11),MaxDropDownItems=10,IntegralHeight=false,DropDownHeight=226,AccessibleName=name};
  d.Controls.Add(c);return c;
 }
 void Customize(){
  if(worker!=null||waiting||editing||updating)return;
  using(var d=Dialog("Recording output",428)){
   TextAt(d,"Resolution",24,18,96,27);Help(d,127,20,"Video dimensions","Output size only. Pick a matching shape to avoid stretching. Higher sizes use more bandwidth and may exceed your GPU limits.");
   TextAt(d,"Frame rate",282,18,96,27);Help(d,385,20,"Recording FPS","Frames per second in the clip. This leaves monitor refresh rate alone. Try 30 for less load or 50 for smoother motion.");
   var size=Drop(d,24,52,232,"Resolution");foreach(string r in resolutions)size.Items.Add(r.Replace("x"," × "));
   size.SelectedIndex=Array.IndexOf(resolutions,width+"x"+height);
   var rate=Drop(d,282,52,178,"Frame rate");foreach(int f in targets)rate.Items.Add(f+" fps");rate.SelectedIndex=Array.IndexOf(targets,fps);
   TextAt(d,"Encoder",24,105,74,26);Help(d,104,106,"Encoder","Windows passes GPU frames directly to the encoder when possible. FFmpeg uses two CPU threads and requires libx264. Both can record game audio.");
   var engine=Drop(d,24,138,436,"Encoder");
   engine.Items.AddRange(new object[]{"Windows GPU path   ·   Recommended","FFmpeg   ·   CPU H.264"});engine.SelectedIndex=hybrid?1:0;
   var protect=new CheckBox{Text="Game first",Checked=gameFirst,Bounds=new Rectangle(24,199,129,30)};
   d.Controls.Add(protect);Help(d,154,203,"Game first","On reduces capture FPS under CPU pressure, then restores it gradually. Off keeps the chosen target. Requires mic off. Your game settings stay unchanged.");
   var note=TextAt(d,"",24,238,435,86);
   Action explain=()=>{
    bool available=rate.SelectedIndex>=0&&targets[rate.SelectedIndex]>30&&(!mic.Checked||engine.SelectedIndex==1);
    protect.Enabled=available;
    note.Text=(available?"Game first can reduce capture to 30 fps to free CPU time.":"Game first requires a target above 30 fps and microphone off.")+"\n"+(engine.SelectedIndex==1?"Applying FFmpeg turns off microphone capture.":"Try 1280 × 720 at 50 fps. For less load, use 30 fps.");
   };
   rate.SelectedIndexChanged+=(s,e)=>explain();engine.SelectedIndexChanged+=(s,e)=>explain();explain();
   var cancel=Choice(d,"Cancel",24,356,125);cancel.DialogResult=DialogResult.Cancel;d.CancelButton=cancel;
   var apply=Choice(d,"Apply",314,356,146);apply.BackColor=Color.Coral;apply.ForeColor=ink;
   apply.Click+=(s,e)=>{
    if(size.SelectedIndex<0||rate.SelectedIndex<0){note.Text="Choose a resolution and a frame rate.";return;}
    if(engine.SelectedIndex==1&&HybridEncoder.Find()==null){note.Text="Install FFmpeg with libx264 or choose the Windows GPU path.";return;}
    var wh=resolutions[size.SelectedIndex].Split('x');width=int.Parse(wh[0]);height=int.Parse(wh[1]);fps=targets[rate.SelectedIndex];
    gameFirst=protect.Checked;hybrid=engine.SelectedIndex==1;if(hybrid)mic.Checked=false;UpdateUI();d.Close();
   };
   d.AcceptButton=apply;d.ShowDialog(this);
  }
 }
 void MainHelp(){
  tips.InitialDelay=250;tips.AutoPopDelay=15000;tips.ReshowDelay=80;tips.ShowAlways=true;
  Help(this,419,30,"Fullscreen","Off captures only the Valorant window. On captures the display while Valorant fills it. Overlays can appear. Alt+Tab ends the clip. Resets on launch.");
  Help(this,570,31,"Play last clip","Open the last verified MP4 saved in this session. Use Open to browse older recordings.");
  Help(this,137,195,"Resolution","Choose a quick output size or use Custom for more Valorant sizes. The game resolution stays the same.");
  Help(this,351,194,"Custom","Select resolution, frame rate, encoder and Game first. All presets share your hotkeys.");
  Help(this,554,195,"Frame rate","30 fps reduces work. 50 fps balances smoothness and load. 60 fps needs more headroom. Actual FPS depends on the game and hardware.");
  Help(this,182,323,"Game audio","On records sound from the game process. Off omits game sound. Separate voice chat apps are excluded.");
  Help(this,374,323,"Microphone","On mixes the default mic with game sound. Off keeps your voice private. Available with Windows encoding in window mode.");
  Help(this,566,323,"Sound cues","On plays a rising tone on the first frame and a falling tone after saving. Off disables cues. Your mic may pick up speaker sounds.");
  Help(this,146,371,"Save folder","Change selects the destination for future MP4s. Open shows your clips. Existing files stay where they are.");
  Help(this,570,284,"Global shortcuts","Configure all five actions once for every resolution, FPS and encoder.");
  Help(this,574,477,"Controls","Start begins a clip. Pause excludes video and audio until resumed. Save finishes the MP4. Closing this window keeps Kaju running. Quit from the tray.");
  Help(this,570,586,"Updates","Check for a stable release. Update now verifies and restarts Kaju. Settings and recordings stay in place.");
  Help(this,26,549,"System tray","X hides Kaju without stopping a recording. Double-click the tray icon to restore. Right-click and choose Quit to save and exit.");
 }
}

