using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading.Tasks;
namespace PeripheralBattery {
internal sealed partial class CoolingProfiles {
 internal bool Reapply(){
  lock(gate){
   var s=Refresh(true);
   if(QuietScene.Shared.Busy||starting||s.Pending!=Mode.None||!s.Actual.Running||s.Actual.Active==Mode.None)return false;
   return Queue(s.Actual.Active,null,true);
  }
 }
}
// A boot/launch event or sustained low fan readings can trigger one reapply.
// Never push percentages directly or raise a disabled profile from the dead.
internal sealed class CoolingGuard {
 DateTime lastGcc=DateTime.MinValue,due=DateTime.MaxValue,lastFix=DateTime.MinValue;
 bool lowHandled;int lowCount;
 int[] previous;
 internal bool Due(DateTime now,DateTime gcc,CoolingProfiles.Mode mode,int[] rpm){
  if(gcc!=DateTime.MinValue&&gcc!=lastGcc){
   lastGcc=gcc;
   due=gcc>now.AddSeconds(-45)&&gcc<=now.AddSeconds(3)?gcc.AddSeconds(16):DateTime.MaxValue;
  }
  bool known=mode!=CoolingProfiles.Mode.None;
  bool automatic=mode==CoolingProfiles.Mode.Auto||mode==CoolingProfiles.Mode.Quiet;
  bool fresh=rpm!=null&&rpm!=previous;previous=rpm;
  bool low=fresh&&automatic&&rpm.Length>=3&&rpm[0]>0&&rpm[0]<535&&rpm[1]>0&&rpm[1]<450&&rpm[2]>0&&rpm[2]<640;
  if(!low)lowCount=0;else lowCount++;
  if(!automatic||fresh&&!low&&rpm.Length>=3&&rpm[0]>=600&&rpm[1]>=490&&rpm[2]>=650)lowHandled=false;
  bool launch=now>=due;
  if(launch)due=DateTime.MaxValue;
  bool sustained=lowCount>=4&&!lowHandled&&now-lastFix>=TimeSpan.FromMinutes(5);
  if(!known||(!launch&&!sustained))return false;
  lowCount=0;lowHandled=low;lastFix=now;return true;
 }
}
internal static partial class CoolingTray {
 static readonly object gate=new object();
 static readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PCDashboard","cooling-icons.txt");
 static readonly CoolingGuard guard=new CoolingGuard();
 static System.Threading.Timer watcher;
 static Island owner;
 static volatile bool group;
 static volatile int hidden;
 static int busy;
 static long updated;
 static DateTime lastScan=DateTime.MinValue,observed=DateTime.MinValue;
 static readonly Dictionary<string,Item> changed=new Dictionary<string,Item>();
 internal static bool Grouped{get{return group;}}
 internal static int Count{get{return hidden;}}
 internal static DateTime LastRepair{get{return new DateTime(Interlocked.Read(ref updated),DateTimeKind.Utc);}}
 static DateTime Gcc(){
  DateTime last=DateTime.MinValue;
  foreach(var p in Process.GetProcessesByName("GCC"))using(p)try{
   if(String.Equals(p.MainModule.FileName,Paths[2],StringComparison.OrdinalIgnoreCase)&&p.StartTime.ToUniversalTime()>last)last=p.StartTime.ToUniversalTime();
  }catch{}
  return last;
 }
 static bool Exists(Item item){
  uint pid;GetWindowThreadProcessId(item.Icon.window,out pid);
  return pid==item.Pid;
 }
 static void Adjust(bool hide){
  var current=Locate();
  if(!hide){
   // Also handle a previous instance that was replaced without a normal exit.
   foreach(var i in current.Concat(changed.Values).GroupBy(x=>x.Path).Select(g=>g.First()))try{if(Exists(i))Visibility(i,false);}catch{}
   changed.Clear();hidden=0;return;
  }
  foreach(var k in changed.Keys.ToArray())if(!current.Any(i=>i.Path==k&&i.Pid==changed[k].Pid))changed.Remove(k);
  foreach(var i in current)try{
   if(!Exists(i))continue;
   Bounds r;
   // Windows 11 reports a small square for a visible icon, and the larger overflow
   // area after NIS_HIDDEN. Avoid changing an already hidden icon every poll.
   int rc=Shell_NotifyIconGetRect(ref i.Icon,out r);
   if(rc<0)continue;
   if(changed.ContainsKey(i.Path)&&changed[i.Path].Pid==i.Pid&&(r.x2-r.x>=90||r.x2<=r.x))continue;
   if(Visibility(i,true))changed[i.Path]=i;
  }catch{}
  hidden=changed.Count;
 }
 static void Check(object value){
  if(Interlocked.CompareExchange(ref busy,1,0)!=0)return;
  try{
   var now=DateTime.UtcNow;var started=Gcc();
   lock(gate){
    if(watcher==null||owner==null)return;
    var mgr=CoolingProfiles.Shared;var status=mgr.GetStatus();
    var mode=status.Pending!=CoolingProfiles.Mode.None?CoolingProfiles.Mode.None:status.Actual.Active;
    if(guard.Due(now,started,mode,owner.CoolingSample)&&mgr.Reapply())Interlocked.Exchange(ref updated,now.Ticks);
    if(group&&(now-lastScan>=TimeSpan.FromSeconds(24)||started!=observed||hidden<3&&now-lastScan>=TimeSpan.FromSeconds(10))){
     lastScan=now;observed=started;Adjust(true);
    }
   }
  }catch{}finally{Interlocked.Exchange(ref busy,0);}
 }
 internal static void Start(Island host){
  lock(gate){
   if(watcher!=null)return;
   try{group=!File.Exists(file)||File.ReadAllText(file).Trim()=="group";}catch{group=false;}
   owner=host;watcher=new System.Threading.Timer(Check,null,1400,5000);
  }
 }
 internal static void End(Island host){
  lock(gate){
   if(watcher==null||host!=owner)return;
   watcher.Dispose();watcher=null;owner=null;
   if(group)try{Adjust(false);}catch{}
  }
 }
 static void Choose(bool requested){
  lock(gate){
   if(watcher==null)return;
   try{
    string dir=Path.GetDirectoryName(file);
    Directory.CreateDirectory(dir);
    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0||File.Exists(file)&&(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return;
    string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
    using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
    using(var w=new StreamWriter(f))w.WriteLine(requested?"group":"show");
    if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
    group=requested;Adjust(group);
   }catch{}
  }
 }
 internal static void Menu(ToolStripMenuItem section,CoolingProfiles mgr){
  var repair=new ToolStripMenuItem(L.T("Применить кривую заново","Reapply current curve"));
  var icons=new ToolStripMenuItem();
  section.DropDownItems.Add(repair);section.DropDownItems.Add(icons);
  section.DropDownOpening+=(s,e)=>{
   var st=mgr.GetStatus();
   icons.Text=Grouped?L.T("Показать значки программ","Show app icons"):L.T("Скрыть значки программ","Hide app icons");
   icons.ToolTipText="GCC · DeepCool · Fan Control";
   repair.Enabled=st.Actual.Active!=CoolingProfiles.Mode.None&&st.Pending==CoolingProfiles.Mode.None;
   repair.ToolTipText=LastRepair==DateTime.MinValue?L.T("После запуска GCC профиль вернётся автоматически","Profiles are restored after GCC starts"):
    L.T("Последняя команда после сбоя в ","Last recovery request at ")+LastRepair.ToLocalTime().ToString("HH:mm");
  };
  icons.Click+=(s,e)=>{bool next=!Grouped;Task.Run(()=>Choose(next));};
  repair.Click+=(s,e)=>Task.Run(()=>mgr.Reapply());
 }
}
internal sealed partial class Island {
 internal int[] CoolingSample{get{return metrics.FanReadings;}}
}
}
