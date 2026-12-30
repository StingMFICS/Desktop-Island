using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PeripheralBattery {
// Phone commands use the authenticated /act "launch" challenge. The local menu shares this handler.
// The phone supplies neither a task name nor a filesystem path.
internal sealed partial class CoolingProfiles {
 internal static readonly CoolingProfiles Shared=new CoolingProfiles();
 internal enum Mode { None, Auto, Quiet, Minimum, Manual }
 static readonly Mode[] Choices={Mode.Auto,Mode.Quiet,Mode.Minimum,Mode.Manual};
 const string Minimum="Охлаждение · Минимум",Manual="Охлаждение · Мои обороты";
 const string Automatic="Охлаждение · Авто",Quiet="Охлаждение · Тихий";
 static readonly string[] Marks={"","✓ ","… ","! "};
 static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Desktop Island Cooling");
 static readonly string Exe=Path.Combine(Folder,"FanControl.exe");
 static readonly string Config=Path.Combine(Folder,"Configurations");
 static readonly string Cache=Path.Combine(Config,"CACHE");

 internal static Mode Decode(string name){
  foreach(string mark in Marks){
   if(name==mark+Automatic)return Mode.Auto;
   if(name==mark+Quiet)return Mode.Quiet;
   if(name==mark+Minimum)return Mode.Minimum;
   if(name==mark+Manual)return Mode.Manual;
  }
  return Mode.None;
 }
 internal static string Arguments(Mode mode){
  switch(mode){
   case Mode.Auto:return "/Run /TN \"\\Desktop Island Cooling Auto\"";
   case Mode.Quiet:return "/Run /TN \"\\Desktop Island Cooling Quiet\"";
   case Mode.Minimum:return "/Run /TN \"\\Desktop Island Cooling Minimum\"";
   case Mode.Manual:return "/Run /TN \"\\Desktop Island Cooling Manual\"";
   default:throw new ArgumentOutOfRangeException("mode");
  }
 }
 static bool RunFixed(Mode mode){
  var si=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),Arguments(mode)){
   UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Environment.SystemDirectory
  };
  using(var p=Process.Start(si))return p!=null&&p.WaitForExit(1700)&&p.ExitCode==0;
 }

 const int Limit=1024*1024;
 internal static Mode ReadCache(string file){
  try{
   string json;
   using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
    if(stream.Length==0||stream.Length>Limit)return Mode.None;
    using(var reader=new StreamReader(stream,Encoding.UTF8,true)){
     var chars=new char[stream.Length+1];
     int n=reader.ReadBlock(chars,0,chars.Length);
     if(n>=chars.Length)return Mode.None; // concurrent write, wait for the next poll
     json=new string(chars,0,n);
    }
   }
   var data=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=48}.Deserialize<Dictionary<string,object>>(json);
   object value;
   if(data!=null&&data.TryGetValue("CurrentConfigFileName",out value)){
    if(String.Equals(value as string,"Auto.json",StringComparison.OrdinalIgnoreCase))return Mode.Auto;
    if(String.Equals(value as string,"Quiet.json",StringComparison.OrdinalIgnoreCase))return Mode.Quiet;
    if(String.Equals(value as string,"Minimum.json",StringComparison.OrdinalIgnoreCase))return Mode.Minimum;
    if(String.Equals(value as string,"Manual.json",StringComparison.OrdinalIgnoreCase))return Mode.Manual;
   }
  }catch{}
  return Mode.None;
 }
 [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint rights,bool inherit,int id);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder name,ref int length);
 [DllImport("kernel32.dll")]static extern bool GetProcessTimes(IntPtr handle,out long creation,out long exit,out long kernel,out long user);
 static bool ExpectedProcess(Process process,out DateTime created){
  created=DateTime.MinValue;
  // Limited query works across integrity levels without elevation.
  var h=OpenProcess(0x1000,false,process.Id);
  if(h==IntPtr.Zero)return false;
  try{
   long stamp,exit,kernel,user;
   if(!GetProcessTimes(h,out stamp,out exit,out kernel,out user))return false;
   created=DateTime.FromFileTimeUtc(stamp);
   int size=1024;
   var path=new StringBuilder(size);
   return QueryFullProcessImageName(h,0,path,ref size)&&String.Equals(path.ToString(),Exe,StringComparison.OrdinalIgnoreCase);
  }finally{CloseHandle(h);}
 }
 internal sealed class Snapshot {
  internal readonly bool Installed,Running,Conflict;
  internal readonly Mode Active;
  internal Snapshot(bool installed,bool running,bool conflict,Mode cache){
   Installed=installed;Conflict=conflict;Running=installed&&running&&!conflict;Active=Running?cache:Mode.None;
  }
 }
 // On a cold -c launch Fan Control may not write CACHE until the next switch or exit.
 // Resolve just the fixed profile tasks. Never infer the profile from a previous session.
 static Mode TaskAtStartup(DateTime created){
  try{
   dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
   scheduler.Connect();
   dynamic folder=scheduler.GetFolder("\\");
   foreach(Mode m in Choices){
    dynamic task=folder.GetTask("Desktop Island Cooling "+m);
    if((int)task.State!=4)continue;
    var started=((DateTime)task.LastRunTime).ToUniversalTime();
    if(Math.Abs((started-created).TotalSeconds)>4)continue;
    dynamic act=task.Definition.Actions.Item(1);
    if(String.Equals((string)act.Path,Exe,StringComparison.OrdinalIgnoreCase)&&(string)act.Arguments=="-c "+m+".json -m")return m;
   }
  }catch{}
  return Mode.None;
 }
 static DateTime startId;
 static System.Threading.Tasks.Task<Mode> startup;
 static Mode EffectiveMode(DateTime created){
  if(File.GetLastWriteTimeUtc(Cache)>=created)return ReadCache(Cache);
  if(startup==null||startId!=created){
   startId=created;
   startup=System.Threading.Tasks.Task.Run(()=>TaskAtStartup(created));
  }
  if((DateTime.UtcNow-created).TotalSeconds<5||startup.Status!=System.Threading.Tasks.TaskStatus.RanToCompletion)return Mode.None;
  return startup.Result;
 }
 static Snapshot Observe(){
  if(!File.Exists(Exe)||!File.Exists(Path.Combine(Config,"Auto.json"))||!File.Exists(Path.Combine(Config,"Quiet.json")))
   return new Snapshot(false,false,false,Mode.None);
  bool running=false,conflict=false;DateTime created=DateTime.MinValue;
  try{
   int session;
   using(var host=Process.GetCurrentProcess())session=host.SessionId;
   var all=Process.GetProcessesByName("FanControl");
   try{
    foreach(var p in all){
     if(p.SessionId!=session||running||!ExpectedProcess(p,out created)){conflict=true;break;}
     running=true;
    }
   }finally{foreach(var p in all)p.Dispose();}
  }catch{conflict=true;}
  Mode selected=Mode.None;
  if(running&&!conflict)try{selected=EffectiveMode(created);}catch{}
  return new Snapshot(true,running,conflict,selected);
 }

 internal sealed class Status {
  internal readonly Snapshot Actual;
  internal readonly Mode Pending,Failed;
  internal Status(Snapshot actual,Mode pending,Mode failed){Actual=actual;Pending=pending;Failed=failed;}
  string Mark(Mode choice){
   return Pending==choice?Marks[2]:Failed==choice?Marks[3]:Actual.Active==choice?Marks[1]:Marks[0];
  }
  internal string[] Apps(IEnumerable<string> original){
   if(!Actual.Installed)return original.ToArray();
   return new[]{Mark(Mode.Auto)+Automatic,Mark(Mode.Quiet)+Quiet,Mark(Mode.Minimum)+Minimum,Mark(Mode.Manual)+Manual}.Concat(original).ToArray();
  }
  internal object Info(){
   return new {installed=Actual.Installed,running=Actual.Running,conflict=Actual.Conflict,active=Actual.Active.ToString(),pending=Pending.ToString(),failed=Failed.ToString()};
  }
  internal object[] Readings(int[] rpm,object[] original){
   if(!Actual.Installed)return original;
   string mode=Actual.Conflict?"Проверить Fan Control":Pending!=Mode.None?"Переключение…":Failed!=Mode.None?"Режим не подтверждён":
    Actual.Active==Mode.Auto?"Авто":Actual.Active==Mode.Quiet?"Тихий":Actual.Active==Mode.Minimum?"Минимум":Actual.Active==Mode.Manual?"Мои обороты":Actual.Running?"Профиль не подтверждён":"Fan Control выключен";
   var labels=new[]{"CPU · "+mode,"Корпус · SYS1","Корпус · SYS2","Помпа · SYS4"};
   var rates=new List<object>();
   for(int i=0;i<4;i++){
    int? value=rpm!=null&&i<rpm.Length&&rpm[i]>=0?(int?)rpm[i]:null;
    rates.Add(new {name=labels[i],value=value,unit="об/мин"});
   }
   return rates.Concat(original).ToArray();
  }
 }
 readonly object gate=new object();
 readonly Func<Snapshot> observe;
 readonly Func<Mode,bool> run;
 readonly Func<DateTime> clock;
 bool starting;
 Mode pending,failed;
 DateTime until,failedUntil,refreshAt;
 Snapshot recent;
 internal CoolingProfiles():this(Observe,RunFixed,()=>DateTime.UtcNow){}
 internal CoolingProfiles(Func<Snapshot> observe,Func<Mode,bool> run,Func<DateTime> clock){
  this.observe=observe;this.run=run;this.clock=clock;
 }
 void Fail(Mode choice,DateTime now){
  ClearReturn();
  pending=Mode.None;failed=choice;failedUntil=now.AddSeconds(40);
 }
 Status Refresh(bool force){
  var now=clock();
  if(force||recent==null||now>=refreshAt){
   recent=observe();refreshAt=now.AddMilliseconds(450);
  }
  if(!starting&&pending!=Mode.None){
   if(pending==recent.Active)pending=Mode.None;
   else if(now>=until)Fail(pending,now);
  }
  // A failed rewrite of the currently loaded preset must still be visible.
  if(now>=failedUntil)failed=Mode.None;
  if(timed!=Mode.None&&!starting&&pending==Mode.None&&recent.Active!=timed)ClearReturn();
  return new Status(recent,pending,failed);
 }
 internal Status GetStatus(){lock(gate)return Refresh(false);}
 internal void AddMenu(ContextMenuStrip menu){
  if(!File.Exists(Exe))return;
  var section=new ToolStripMenuItem(L.T("Охлаждение","Cooling"));
  var auto=new ToolStripMenuItem(L.T("Авто · CPU и GPU","Auto · CPU and GPU"));
  var quiet=new ToolStripMenuItem(L.T("Тихий","Quiet"));
  var minimum=new ToolStripMenuItem(L.T("Минимум · корпус","Case minimum"));
  var manual=new ToolStripMenuItem(L.T("Мои обороты","Custom speeds"));
  var status=new ToolStripMenuItem(){Enabled=false};
  section.DropDownItems.Add(auto);
  section.DropDownItems.Add(quiet);
  section.DropDownItems.Add(minimum);
  section.DropDownItems.Add(manual);
  ExtraMenu(section);
  CoolingTray.Menu(section,this);
  section.DropDownItems.Add(new ToolStripSeparator());
  section.DropDownItems.Add(status);
  section.DropDownOpening+=(s,e)=>{
   var current=GetStatus();
   auto.Checked=current.Actual.Active==Mode.Auto;
   quiet.Checked=current.Actual.Active==Mode.Quiet;
   minimum.Checked=current.Actual.Active==Mode.Minimum;
   manual.Checked=current.Actual.Active==Mode.Manual;
   auto.Enabled=quiet.Enabled=minimum.Enabled=manual.Enabled=current.Actual.Installed&&!current.Actual.Conflict&&current.Pending==Mode.None;
   status.Text=current.Actual.Conflict?L.T("Проверить экземпляры Fan Control","Check Fan Control instances"):
      current.Failed!=Mode.None?L.T("Смена режима не подтверждена","Profile not confirmed"):
      current.Pending!=Mode.None?L.T("Переключение…","Switching…"):
      !current.Actual.Running?L.T("Fan Control не запущен","Fan Control is not running"):
      current.Actual.Active==Mode.None?L.T("Другой профиль или запуск","Other profile or starting up"):
      L.T("При входе в Windows — Авто","Automatic at sign-in");
  };
  auto.Click+=(s,e)=>System.Threading.Tasks.Task.Run(()=>Request(Mode.Auto));
  quiet.Click+=(s,e)=>System.Threading.Tasks.Task.Run(()=>Request(Mode.Quiet));
  minimum.Click+=(s,e)=>Request(Mode.Minimum);
  manual.Click+=(s,e)=>Request(Mode.Manual);
  menu.Items.Add(section);
 }
 // Host.Api is marshalled onto the UI thread. Run scheduling on a worker.
 internal bool Request(Mode choice){return !QuietScene.Shared.Busy&&Queue(choice,null);}
 internal bool SaveAndApply(int first,int second){
  if(QuietScene.Shared.Busy||!Allowed(first)||!Allowed(second))return false;
  return Queue(Mode.Manual,new[]{first,second});
 }
 bool Queue(Mode choice,int[] floors,bool restore=false){
  if(Array.IndexOf(Choices,choice)<0)return false;
  lock(gate){
   if(starting)return false;
   var state=Refresh(true);
   if(!state.Actual.Installed||state.Actual.Conflict||pending!=Mode.None)return false;
   if(restore&&state.Actual.Active!=choice)return false;
   if(!restore)ClearReturn();
   failed=Mode.None;
   // Reapplying is allowed, even if a cached name looks current.
   starting=true;pending=choice;
  }
  System.Threading.Tasks.Task.Run(()=>{
   bool accepted=false;
   try{
    if(floors!=null)WriteFloors(floors);
    accepted=run(choice);
   }catch{}
   lock(gate){
    starting=false;refreshAt=DateTime.MinValue;
    if(accepted)until=clock().AddSeconds(20);
    else Fail(choice,clock());
   }
  });
  return true; // accepted for processing, the status still requires confirmation
 }
}
}
