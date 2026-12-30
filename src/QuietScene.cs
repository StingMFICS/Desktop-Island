using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Forms;
using System.Drawing;
using FanMode=PeripheralBattery.CoolingProfiles.Mode;
namespace PeripheralBattery {
// Execute the three operations on one worker. State contains no authentication or device data.
internal sealed class QuietScene {
 internal sealed class Ticket {
  internal int Light,Pending;
  internal FanMode Profile;
  internal long Until;
  internal bool Dark;
 }
 internal interface Hardware {
  int ReadLight();
  bool ReadDark();
  void CaptureFans(Ticket t);
  void SetLight(int level);
  void SetDark(bool dark);
  void SetFans(Ticket t,bool restore);
 }
 internal const string Enable="Тихая ночь · Включить",Disable="Тихая ночь · Вернуть";
 internal static readonly QuietScene Shared=new QuietScene(new QuietRig(),Path.Combine(Config.Folder,"quiet-night.txt"));
 const int Screen=1,RGB=2,Fans=4;
 readonly string path;
 readonly Hardware hardware;
 int busy;
 volatile Ticket saved;
 volatile bool blocked,interrupted;
 volatile string error="";
 long untilError;
 internal bool Busy{get{return Interlocked.CompareExchange(ref busy,0,0)!=0;}}
 internal bool Active{get{return saved!=null;}}
 internal bool Interrupted{get{return interrupted;}}
 internal string Error{get{return blocked?L.T("Проверь quiet-night.txt","Check quiet-night.txt"):DateTime.UtcNow.Ticks<Interlocked.Read(ref untilError)?error:"";}}
 internal QuietScene(Hardware rig,string file){
  hardware=rig;path=file;
  try{
   if(!File.Exists(path))return;
   var info=new FileInfo(path);
   if(info.Length>200||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
   string[] a=File.ReadAllText(path).Split('|');
   if(a.Length!=6||a[0]!="Q1"||(a[2]!="0"&&a[2]!="1"))throw new FormatException();
   var t=new Ticket{Light=int.Parse(a[1]),Dark=a[2]=="1",Profile=(FanMode)int.Parse(a[3]),Until=long.Parse(a[4]),Pending=int.Parse(a[5])};
   if(t.Light<0||t.Light>100||t.Profile==FanMode.None||!Enum.IsDefined(typeof(FanMode),t.Profile)||t.Pending<0||t.Pending>7||t.Until<0||t.Until>DateTime.MaxValue.Ticks)throw new FormatException();
   saved=t;interrupted=true;
  }catch{blocked=true;}
 }
 void Store(Ticket t){
  var dir=Path.GetDirectoryName(path);
  Directory.CreateDirectory(dir);
  if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0||File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
  if(t==null){File.Delete(path);saved=null;return;}
  string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
  try{
   using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   using(var w=new StreamWriter(f)){
    w.Write(String.Format(CultureInfo.InvariantCulture,"Q1|{0}|{1}|{2}|{3}|{4}",t.Light,t.Dark?1:0,(int)t.Profile,t.Until,t.Pending));
    w.Flush();f.Flush(true);
   }
   if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
   saved=t;
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 void UndoOne(Ticket t,int flag,Action restore){
  if((t.Pending&flag)==0)return;
  try{restore();t.Pending&=~flag;Store(t);}catch{}
 }
 bool Undo(){
  var t=saved;
  if(t==null)return true;
  interrupted=true;
  // Bring the monitor back first. One offline device must not prevent recovery of the rest.
  UndoOne(t,Screen,()=>hardware.SetLight(t.Light));
  UndoOne(t,RGB,()=>hardware.SetDark(t.Dark));
  UndoOne(t,Fans,()=>hardware.SetFans(t,true));
  if(t.Pending!=0)return false;
  try{Store(null);interrupted=false;return true;}catch{return false;}
 }
 void Fail(string reason){
  error=reason;
  Interlocked.Exchange(ref untilError,DateTime.UtcNow.AddSeconds(12).Ticks);
 }
 bool Change(bool enable){
  string problem=L.T("Не удалось сохранить","Cannot save settings");
  try{
   if(!enable){
    if(Undo())return true;
    Fail(L.T("Повтори возврат","Retry restore"));return false;
   }
   var t=new Ticket();
   problem=L.T("Проверь DDC/CI","Check DDC/CI");
   t.Light=hardware.ReadLight();if(t.Light<0||t.Light>100)throw new IOException();
   problem=L.T("Проверь RGB Fusion","Check RGB Fusion");
   t.Dark=hardware.ReadDark();
   problem=L.T("Проверь Fan Control","Check Fan Control");
   hardware.CaptureFans(t);
   problem=L.T("Не удалось сохранить","Cannot save settings");
   // Mark each attempted operation before it can touch hardware.
   t.Pending=(t.Profile!=FanMode.Quiet||t.Until>0)?Fans:0;
   Store(t);
   if((t.Pending&Fans)!=0){
    problem=L.T("Проверь Fan Control","Check Fan Control");hardware.SetFans(t,false);
   }
   if(!t.Dark){
    problem=L.T("Проверь OpenRGB","Check OpenRGB");
    t.Pending|=RGB;Store(t);hardware.SetDark(true);
   }
   if(t.Light!=0){
    problem=L.T("Проверь DDC/CI","Check DDC/CI");
    t.Pending|=Screen;Store(t);hardware.SetLight(0);
   }
   interrupted=false;return true;
  }catch{
   bool ok=Undo();Fail(ok?problem:L.T("Повтори возврат","Retry restore"));return false;
  }
 }
 internal bool Begin(bool enable,Action<bool> finished){
  if(blocked||Interlocked.CompareExchange(ref busy,1,0)!=0)return false;
  if(enable==Active){Interlocked.Exchange(ref busy,0);return false;}
  error="";
  Task.Run(()=>{
   bool ok=false;
   try{ok=Change(enable);}
   finally{
    Interlocked.Exchange(ref busy,0);
    if(finished!=null)try{finished(ok);}catch{}
   }
  });
  return true;
 }
 internal string[] Actions(string[] apps){
  if(!CoolingProfiles.Present&&!Active)return apps;
  string item=(Busy?"… ":Error!=""?"! ":Active?"✓ ":"")+(Active?Disable:Enable);
  return new[]{item}.Concat(apps).ToArray();
 }
 internal static bool? Decode(string arg){
  foreach(string prefix in new[]{"","✓ ","! ","… "}){
   if(arg==prefix+Enable)return true;
   if(arg==prefix+Disable)return false;
  }
  return null;
 }
}
internal sealed class QuietRig:QuietScene.Hardware {
 public int ReadLight(){return Brightness.Get();}
 public bool ReadDark(){return CaseLights.ReadDark();}
 public void CaptureFans(QuietScene.Ticket t){CoolingProfiles.Shared.TakeNightSnapshot(t);}
 public void SetLight(int level){
  for(int n=0;n<2;n++){
   int actual=Brightness.Set(level);
   if(actual>=0&&(level==0?actual==0:Math.Abs(actual-level)<=1))return;
   Thread.Sleep(180);
  }
  throw new IOException("monitor");
 }
 public void SetDark(bool dark){CaseLights.ForNight(dark);}
 public void SetFans(QuietScene.Ticket t,bool restore){CoolingProfiles.Shared.NightProfile(t,restore);}
}
internal sealed partial class CoolingProfiles {
 internal void TakeNightSnapshot(QuietScene.Ticket t){
  lock(gate){
   var s=Refresh(true);
   if(starting||s.Pending!=Mode.None||!s.Actual.Running||s.Actual.Active==Mode.None)throw new IOException("Fan Control");
   t.Profile=s.Actual.Active;t.Until=timed!=Mode.None?returnAt.Ticks:0;
  }
 }
 internal void NightProfile(QuietScene.Ticket t,bool restore){
  Mode goal=restore?(t.Until>0&&clock().Ticks>=t.Until?Mode.Auto:t.Profile):Mode.Quiet;
  lock(gate){
   var s=Refresh(true);
   if(starting||s.Pending!=Mode.None||!s.Actual.Running||s.Actual.Active==Mode.None)throw new IOException("Fan Control");
   if(!restore&&s.Actual.Active!=t.Profile)throw new IOException("profile changed");
   if(restore&&s.Actual.Active!=Mode.Quiet&&s.Actual.Active!=t.Profile)return; // respect a manual selection
   if(!restore&&t.Until!=0&&t.Until!=returnAt.Ticks)throw new IOException("timer changed");
   if(restore&&timed!=Mode.None)return;
   if(s.Actual.Active==goal){if(!restore)ClearReturn();}
   else if(!Queue(goal,null))throw new IOException("profile unavailable");
  }
  var sw=Stopwatch.StartNew();
  while(true){
   var s=GetStatus();
   if(s.Pending==Mode.None){
    if(s.Actual.Active!=goal||s.Failed==goal)throw new IOException("profile failed");
    break;
   }
   if(sw.ElapsedMilliseconds>24000)throw new IOException("timeout");
   Thread.Sleep(200);
  }
  if(restore&&t.Until>0&&goal==t.Profile){
   lock(gate){
    ClearReturn();timed=goal;returnAt=new DateTime(t.Until,DateTimeKind.Utc);
    int generation=timerGeneration;
    returnTimer=new System.Threading.Timer(_=>CheckReturn(generation),null,1000,10000);
   }
  }
 }
}
}
