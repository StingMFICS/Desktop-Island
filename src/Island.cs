using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
namespace PeripheralBattery {
internal sealed partial class Island:Form{
 [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr h);
 [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr h,IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr o);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr o);
 [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
 [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr d,ref Point loc, ref Size size, IntPtr src, ref Point orig,int key, ref int blend,int flags);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder name,int len);
 [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr top,int x,int y,int w,int size,uint flags);
 [StructLayout(LayoutKind.Sequential)]struct RECT{public int left,top,right,bottom;}
 protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08080080;return p;}}
 protected override bool ShowWithoutActivation{get{return true;}}
 readonly Stopwatch clock=Stopwatch.StartNew();
 readonly Player player=new Player();readonly Sound sound=new Sound();
 System.Threading.EventWaitHandle revealEvent;
 readonly Timer tick=new Timer();readonly Timer frame=new Timer();
 List<DeviceReading> devices=new List<DeviceReading>();
 string prefs=Path.Combine(Config.Folder,"island.ini");
 bool miniPlayer=true;
 bool on=true,thin=true,downloads=true,hover=true,full,maxed,panel,sliding,started,draw,menuOpen,wasInside,pinned;
 int scroll,mouseX=-1,mouseY=-1,side;
 string kind="",notice="",noteIcon="",noteTitle="",noteBody="",noteFile="",lastClock="";
 long until,hoverSince,leaveSince,lastDevice=-5000,lastSong=-5000,lastDraw,lastPoll=-5000,begin,lastTop;
 float curW,curH,fromW,fromH;int targetW,targetH;
 Point location;Rectangle area;
 readonly ContextMenuStrip menu=new ContextMenuStrip();
 FileSystemWatcher watch;
 readonly Dictionary<string,long> pending=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
 long Now{get{return clock.ElapsedMilliseconds;}}
 public bool Active{get{return on;}}
 public event Action SettingsChanged;
 public Island(){
  FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;TopMost=true;
  Text="Desktop Island"; ReadPrefs();if(Config.First&&!File.Exists(prefs))hover=Config.Hover;SetupPlus(); area=Screen.PrimaryScreen.WorkingArea;
  player.Change+=OnPlayback;
  frame.Interval=15;frame.Tick+=(s,e)=>Animate();
  tick.Interval=100;tick.Tick+=(s,e)=>{try{Tick();}catch{frame.Stop();}};
  menu.Closed+=(s,e)=>{menuOpen=false;leaveSince=Now;};
  menu.Opening+=(s,e)=>{menuOpen=true;};
  Shown+=(s,e)=>{draw=true;};
 }
 public void Start(){var h=Handle;SetupTools(h);try{revealEvent=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\DesktopIslandReveal");}catch{} using(var gr=CreateGraphics())zoom=Math.Max(1f,gr.DpiX/96f);StartV3();SetupDownloads();tick.Start();Tick();if(!File.Exists(prefs)){if(on&&!full)Note("\uE9CE","Desktop Island",L.T("Нажми, чтобы открыть панель","Click to open the island"),"");until=Now+6500;Save();}}
 void ReadPrefs(){
  try{var v=File.ReadAllLines(prefs);on=v[0]=="1";thin=v[1]=="1";downloads=v[2]=="1";hover=v[3]=="1";side=Math.Min(1,Math.Max(-1,int.Parse(v[4])));if(v.Length>=8){skin=Math.Min(3,Math.Max(0,int.Parse(v[5])));opacity=Math.Min(100,Math.Max(40,int.Parse(v[6])));tint=v[7]=="1";ReadExtra(v);mediaPopup=v.Length>=15&&v[14]=="1";miniPlayer=v.Length<16||v[15]=="1";}}catch{}
 }
 void Save(){
  try{Directory.CreateDirectory(Path.GetDirectoryName(prefs));File.WriteAllLines(prefs,new[]{on?"1":"0",thin?"1":"0",downloads?"1":"0",hover?"1":"0",side.ToString(),skin.ToString(),opacity.ToString(),tint?"1":"0",order,hidden,bounce?"1":"0",recording?"1":"0",nightLight.ToString(),nightSound.ToString(),mediaPopup?"1":"0",miniPlayer?"1":"0"});}catch{}
  if(SettingsChanged!=null)SettingsChanged();draw=true;
 }
 public void Toggle(){on=!on;panel=false;notice="";pinned=false;Save();SetupDownloads();if(on){lastPoll=lastDevice=-5000;Tick();}else{frame.Stop();Hide();}}
 public void Reveal(){if(!on)Toggle();if(full)return;panel=true;pinned=true;tab=0;leaveSince=0;draw=true;Choose();}
 public void SetDevices(List<DeviceReading> list){
  if(started&&on&&!full&&notice!="volume"){
   var added=list.FirstOrDefault(a=>!devices.Any(b=>a.Key==b.Key));
   if(added!=null){Note(Symbol(added),Model(added), L.T("Подключено  ·  ","Connected  ·  ")+Percent(added),"");arrival=added;connectedAt=Now;}
  }
  TrackDevices(list);forecasts.Feed(list);devices=new List<DeviceReading>(list);scroll=0;started=true;draw=true;
 }
 void SetupDownloads(){
  if(watch!=null){watch.Dispose();watch=null;}pending.Clear();
  if(!downloads||!on)return;
  try{
   string p=(string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders","{374DE290-123F-4565-9164-39C4925E467B}",null);
   if(p==null)p=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
   watch=new FileSystemWatcher(Environment.ExpandEnvironmentVariables(p));
   watch.SynchronizingObject=this;
   watch.Created+=(s,e)=>Queue(e.FullPath);watch.Renamed+=(s,e)=>{pending.Remove(e.OldFullPath);Queue(e.FullPath);};
   watch.NotifyFilter=NotifyFilters.FileName;watch.EnableRaisingEvents=true;
  }catch{}
 }
 void Queue(string file){
  if(!downloads||!on||full||pending.Count>90||Path.GetFileName(file).StartsWith(".")||new[]{".tmp",".lnk",".crdownload",".part",".download",".partial",".opdownload",".temp",".aria2"}.Contains(Path.GetExtension(file).ToLowerInvariant()))return;
  pending[file]=Now;
 }
 void CheckDownloads(){
  foreach(string f in pending.Keys.ToArray()){
   long delay=Now-pending[f];if(delay<1600)continue;
   if(delay>3600000||!File.Exists(f)){pending.Remove(f);continue;}
   try{
    FileInfo fi=new FileInfo(f);if((fi.Attributes&FileAttributes.Hidden)!=0){pending.Remove(f);continue;}
    if((DateTime.UtcNow-fi.LastWriteTimeUtc).TotalSeconds<1.4)continue;
    using(var fs=File.Open(f,FileMode.Open,FileAccess.Read,FileShare.None)){if(fs.Length==0)continue;}
    pending.Remove(f);Note("\uE896",L.T("Новый файл в загрузках","Download complete"),fi.Name,f);
   }catch{}
  }
 }
 bool mediaPopup=false;
 void OnPlayback(bool newSong){
  if(mediaPopup&&newSong&&Now>2500&&notice!="volume")Flash("media",3200);

  if(panel||miniPlayer&&NowPlaying||kind=="music"||kind=="media")draw=true;
 }
 Point? previousPointer;
 bool awaitingMovement;
 void UpdateHover(bool inside,Point pointer,long now){
  bool moved=previousPointer.HasValue&&previousPointer.Value!=pointer;
  previousPointer=pointer;
  if(inside!=wasInside){
   awaitingMovement=inside;hoverSince=0;
   leaveSince=inside?0:now;wasInside=inside;draw=true;
  }
  if(!inside||!hover||panel||menuOpen){hoverSince=0;return;}
  // A change in the island's bounds under a stationary cursor is not a hover.
  if(awaitingMovement&&moved){awaitingMovement=false;hoverSince=now;}
  if(hoverSince>0&&now-hoverSince>370&&now>=until){panel=true;hoverSince=0;}
 }
 void Flash(string type,int ms){if(!on||full||panel)return;notice=type;until=Now+ms;draw=true;}
 void Note(string icon,string title,string body,string file){arrival=null;noteIcon=icon;noteTitle=title;noteBody=body;noteFile=file;Flash("note",3600);}
 void Inspect(){
  var screen=Screen.PrimaryScreen;area=screen.WorkingArea;var b=screen.Bounds;var fg=GetForegroundWindow();RECT r;
  full=maxed=false;
  if(fg==IntPtr.Zero||fg==Handle||!GetWindowRect(fg,out r))return;
  var name=new StringBuilder(160);GetClassName(fg,name,160);
  if(new[]{"Progman","WorkerW","Shell_TrayWnd","RainmeterMeterWindow"}.Contains(name.ToString()))return;
  full=r.left<=b.Left&&r.top<=b.Top&&r.right>=b.Right&&r.bottom>=b.Bottom;
  maxed=IsZoomed(fg)&&r.left<=area.Left&&r.right>=area.Right;

  if(!full&&r.right-r.left>=b.Width*.65&&r.bottom-r.top>=b.Height*.65){
   uint pid;GetWindowThreadProcessId(fg,out pid);
   if(pid!=lastPid){lastPid=pid;game=false;try{using(var proc=Process.GetProcessById((int)pid))game=new[]{"cs2","dota2","valorant-win64-shipping","overwatch","r5apex","fortniteclient-win64-shipping","pubg","eldenring"}.Contains(proc.ProcessName.ToLowerInvariant());}catch{}}
   full=game;
  }
 }
 uint lastPid;bool game;
 bool HideMusic {get{return !miniPlayer&&NowPlaying&&!panel&&notice==""&&!menuOpen;}}
 bool OverTop(Point pt){
  int middle=area.Left+area.Width/2+side*(int)(area.Width*.28f);
  return Math.Abs(pt.X-middle)<=105*zoom&&pt.Y>=area.Top&&pt.Y<area.Top+14*zoom;
 }
 void Tick(){
  if(settingsEvent!=null&&settingsEvent.WaitOne(0))OpenSettings();
  if(revealEvent!=null && revealEvent.WaitOne(0)){if(!on){on=true;SetupDownloads();Save();} Inspect(); if(!full)Reveal();}
  V4Tick();sound.CheckCopies();
  if(!on){if(clipOpen)ClearClips();tick.Interval=500;return;}
  long now=Now;
  if(now-lastPoll>=300||(!Visible&&!HideMusic)){
   lastPoll=now;Inspect();
   if(full){if(clipOpen)ClearClips();held=-1;dragIn=adjusting=false;tab=0;panel=pinned=sliding=wasInside=false;notice="";pending.Clear();frame.Stop();if(Visible)Hide();kind="";tick.Interval=450;return;}
   tick.Interval=100;
  }
  if(full)return;
  if(now-lastDevice>=(panel&&tab==1?300:800)){
   lastDevice=now;string was=sound.Id;sound.CheckDevice();Hardware.Audio=sound.Id!="";
   if(was!=""&&was!=sound.Id&&sound.Id!=""&&(arrival==null||until<=Now))Note("\uE7F6",L.T("Вывод звука","Audio output"),sound.Name,"");
   CheckDownloads();
  }
  int old=sound.Volume;bool wasMute=sound.Muted;sound.Read();
  if(old>=0&&sound.Volume>=0&&(sound.Volume!=old||sound.Muted!=wasMute)){
   if(notice!="note"||until<=Now)Flash("volume",1550);draw=true;
  }
  if(now-lastSong>=(panel?650:1500)){lastSong=now;player.Poll();}
  string time=DateTime.Now.ToString("HH:mm");if(time!=lastClock){lastClock=time;draw=true;}
  var pt=Control.MousePosition;mouseX=(int)((pt.X-location.X)/zoom)-10;mouseY=(int)((pt.Y-location.Y)/zoom)-8;
  if(now>=until)notice="";
  bool edge=HideMusic;
  bool inside=edge?OverTop(pt):Visible&&Over(0,-8,(int)curW,(int)curH+8);
  if(edge&&inside&&hover&&!wasInside&&previousPointer.HasValue&&previousPointer.Value!=pt){
   wasInside=true;awaitingMovement=false;hoverSince=now;leaveSince=0;
  }
  UpdateHover(inside,pt,now);
  if(panel&&!menuOpen&&!sliding&&!adjusting&&dragFan<0&&!dragIn&&!sending&&held<0&&now-begin>270&&now-tabBegin>250){
   if((GetAsyncKeyState(27)&0x8000)!=0||(!inside&&(GetAsyncKeyState(1)&0x8000)!=0)||(!inside&&!pinned&&leaveSince>0&&now-leaveSince>440)){panel=pinned=false;hoverSince=0;notice="";}
  }
  MoreUpdates();
  Choose();
  if(HideMusic)return;
  if(!frame.Enabled&&(draw||(panel&&arrival!=null&&Now-connectedAt<700)||(kind=="note"&&arrival!=null&&Now-connectedAt<720)||NowPlaying&&now-lastDraw>=100&&kind!="thin"))PaintNow(1);
  if(Visible&&now-lastTop>5000&&!menuOpen){lastTop=now;SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13);}
 }
 void Choose(){
  if(HideMusic){
   frame.Stop();if(Visible)Hide();kind="";return;
  }
  string k=panel?"panel":notice!=""?notice:thin&&maxed?"thin":miniPlayer&&NowPlaying?"music":"clock";
  int w=k=="panel"?408:k=="note"||k=="media"?350:k=="volume"?300:k=="thin"?60:k=="music"?224:177;
  int h=k=="panel"?ExpandedHeight:k=="note"||k=="media"?56:k=="volume"?46:k=="thin"?9:38;
  if(k!="panel"){tabBegin=-500;tabShift=0;}
  if(kind==k&&targetW==w&&targetH==h)return;
  fromW=curW<1?w:curW;fromH=curH<1?h:curH;targetW=w;targetH=h;
  if(kind==""){fromW=w;fromH=h;}
  kind=k;begin=Now;frame.Start();Animate();
 }
 void Animate(){
  double t=Math.Min(1,(Now-begin)/(bounce?370d:180d));
  float f=bounce&&kind=="panel"?Spring(t):(float)(1-Math.Pow(1-t,4));
  curW=fromW+(targetW-fromW)*f;curH=fromH+(targetH-fromH)*f;
  double u=bounce?Math.Min(1,(Now-tabBegin)/330d):1;
  tabShift=(1-Spring(u))*tabDirection*30;
  if(t>=1&&u>=1&&!(kind=="note"&&arrival!=null&&Now-connectedAt<660))frame.Stop();
  PaintNow((float)Math.Min(1,t*2.7));
 }
 void PaintNow(float alpha){
  if(full||!on||IsDisposed||curW<=1||HideMusic)return;
  lastDraw=Now;draw=false;
  using(var bmp=Render(curW,curH,alpha)){
   location=new Point(area.Left+(area.Width-bmp.Width)/2+side*(int)(area.Width*.28f),area.Top+(int)((kind=="thin"?-8:0)*zoom));
   var screen=GetDC(IntPtr.Zero);var mem=CreateCompatibleDC(screen);var bits=bmp.GetHbitmap(Color.FromArgb(0,0,0,0));var prev=SelectObject(mem,bits);
   var size=bmp.Size;var origin=Point.Empty;int blend=0x01ff0000;
   try{UpdateLayeredWindow(Handle,screen,ref location,ref size,mem,ref origin,0,ref blend,2);}
   finally{SelectObject(mem,prev);DeleteObject(bits);DeleteDC(mem);ReleaseDC(IntPtr.Zero,screen);}
  }
  if(!Visible)Show();
 }
 bool Over(int x,int y,int w,int h){return mouseX>=x&&mouseX<x+w&&mouseY>=y&&mouseY<y+h;}
 void Local(MouseEventArgs e){mouseX=(int)(e.X/zoom)-10;mouseY=(int)(e.Y/zoom)-8;}
 void Adjust(){sound.Set((int)Math.Round((mouseX-57)*100.0/277));draw=true;}
 protected override void OnMouseMove(MouseEventArgs e){Local(e);if(sliding)Adjust();if(adjusting)SlideOpacity();if(dragFan>=0){if((Control.MouseButtons&MouseButtons.Left)==0)dragFan=-1;else FanSlide();}TryDrag();if(panel)draw=true;}
 protected override void OnMouseWheel(MouseEventArgs e){
  int direction=Math.Sign(e.Delta);
  if(MoreWheel(direction))return;if(panel&&ShownBlock('D')&&mouseY>=BaseY-4&&mouseY<BaseY+RowCount*48&&devices.Count>4)scroll=(scroll+devices.Count-direction)%devices.Count;
  else if(sound.Volume>=0){sound.Set(sound.Volume+direction*2);Flash("volume",1450);}
  draw=true;
 }
 protected override void OnMouseUp(MouseEventArgs e){if(adjusting){adjusting=false;Save();}held=-1;dragFan=-1;sliding=false;Capture=false;}
 protected override void OnMouseDown(MouseEventArgs e){
  Local(e);hoverSince=0;
  if(e.Button==MouseButtons.Right){ShowMenu();return;}
  if(e.Button==MouseButtons.Middle){player.Act(0);return;}
  if(e.Button!=MouseButtons.Left)return;
  if(kind=="note"&&noteFile!=""&&File.Exists(noteFile)){
   try{Process.Start(new ProcessStartInfo("explorer.exe","/select,\""+noteFile+"\""){UseShellExecute=false});}catch{}notice="";return;
  }
  if(!panel){panel=true;pinned=false;notice="";tab=0;Choose();return;}
  if(ExtraClick())return;
  if(Over(12,VolumeY-15,37,30)){sound.Toggle();draw=true;return;}
  if(Over(49,VolumeY-15,296,30)){sliding=true;Capture=true;Adjust();return;}
  if(Media&&ShownBlock('P')){
   if(Over(18,BlockY('P')+78,372,20)){player.Act(2,Math.Max(0,Math.Min(1,(mouseX-22)/364.0)));return;}
   if(Over(115,BlockY('P')+100,178,46)){player.Act(mouseX<174?-1:mouseX>234?1:0);return;}

  }
  panel=pinned=false;notice="";Choose();
 }
 void Item(string text,bool check,Action action){var item=new ToolStripMenuItem(text){Checked=check};item.Click+=(s,e)=>{action();Save();};menu.Items.Add(item);}
 void ShowMenu(){
  while(menu.Items.Count>0){var old=menu.Items[0];menu.Items.RemoveAt(0);old.Dispose();}
  Item(L.T("Настройки Desktop Island…","Desktop Island settings…"),false,()=>OpenSettings());
  AddQuietMenu(menu);CoolingProfiles.Shared.AddMenu(menu);
  Item("Перевести текст"+(transKey?"    Ctrl+Alt+T":""),false,OpenTranslation);
  Item("Открытые окна"+(winKey?"    Ctrl+Alt+W":""),false,WindowCards.Open);
  if(CanNight)Item(NightLabel,night,()=>NightSwitch());
  menu.Items.Add(new ToolStripSeparator());
  Item(L.T("Быстрый выбор темы","Quick theme picker"),false,()=>{panel=pinned=true;EnterTab(4);});
  Item(L.T("Закрепить панель","Pin panel"),pinned,()=>{pinned=!pinned;panel=pinned;});
  Item(L.T("Мини-плеер при воспроизведении","Mini player during playback"),miniPlayer,()=>miniPlayer=!miniPlayer);
  Item(L.T("Раскрывать при наведении","Expand on hover"),hover,()=>hover=!hover);
  Item(L.T("Сворачивать над развёрнутым окном","Collapse over maximized windows"),thin,()=>thin=!thin);
  Item(L.T("Уведомления о загрузках","Download notifications"),downloads,()=>{downloads=!downloads;SetupDownloads();});
  menu.Items.Add(new ToolStripSeparator());
  Item(L.T("Левее","Left"),side<0,()=>side=-1);Item(L.T("По центру","Center"),side==0,()=>side=0);Item(L.T("Правее","Right"),side>0,()=>side=1);
  menu.Items.Add(new ToolStripSeparator());Item(L.T("Скрыть островок","Hide island"),false,()=>Toggle());menu.Show(Control.MousePosition);
 }
 protected override void Dispose(bool disposing){
  if(disposing){StopPhone();DisposeV3();metrics.Dispose();if(forecasts!=null)forecasts.Save();if(revealEvent!=null)revealEvent.Dispose();tick.Dispose();frame.Dispose();if(watch!=null)watch.Dispose();menu.Dispose();sound.Dispose();player.Dispose();}
  base.Dispose(disposing);
 }
}
}
