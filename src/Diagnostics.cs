using System;
using System.IO;
using System.Collections.Generic;
using System.Management;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace PeripheralBattery {
internal sealed class Diagnostics {
 internal sealed class Row {
  public string name,tag;
  public int pid,load,mb;
  public bool window,stuck;
  internal long ticks;
  internal double ms;
 }
 public volatile Row[] tasks=new Row[0];
 public volatile object[] disks=new object[0],drives=new object[0],plans=new object[0],fans=new object[0];
 public volatile int[] freqs=new int[0];
 public volatile int ramSpeed=-1,whea=-1,diskEvents=-1;
 public volatile string plan="",mac="",broadcast="",sampled="",storageAt="";
 public volatile bool ready;
 public volatile string[] installedPlans=new string[0];

 DateTime slow,fast,last;
 int probing,reading;
 Dictionary<int,Row> samples=new Dictionary<int,Row>();
 public void Tick(){
  var now=DateTime.UtcNow;
  if(now>=fast&&Interlocked.CompareExchange(ref reading,1,0)==0){
   fast=now.AddSeconds(4);
   Task.Run(()=>{try{Processes();Power();Network();}catch{}finally{Interlocked.Exchange(ref reading,0);}});
  }
  if(now>=slow&&Interlocked.CompareExchange(ref probing,1,0)==0){
   slow=now.AddSeconds(120);
   Task.Run(()=>{try{Storage();}catch{}finally{Interlocked.Exchange(ref probing,0);}});
  }
 }
 void Processes(){
  var now=DateTime.UtcNow;var fresh=new Dictionary<int,Row>();
  double dt=(now-last).TotalMilliseconds*Math.Max(1,Environment.ProcessorCount);
  int own,session;using(var self=Process.GetCurrentProcess()){own=self.Id;session=self.SessionId;}
  foreach(var p in Process.GetProcesses())using(p)try{
   if(p.Id<=4)continue;
   var t=new Row{pid=p.Id,name=p.ProcessName,load=-1,mb=(int)(p.WorkingSet64>>20),ms=p.TotalProcessorTime.TotalMilliseconds};
   Row old;
   bool window=p.MainWindowHandle!=IntPtr.Zero&&p.SessionId==session;
   t.window=window&&p.Id!=own;
   if(t.window){t.ticks=p.StartTime.ToUniversalTime().Ticks;t.tag=t.pid+"-"+t.ticks;t.stuck=!p.Responding;}
   if(samples.TryGetValue(p.Id,out old)&&old.name==t.name&&dt>0&&t.ms>=old.ms)t.load=Math.Min(100,(int)Math.Round((t.ms-old.ms)*100/dt));
   fresh[p.Id]=t;
  }catch{}
  last=now;samples=fresh;
  tasks=fresh.Values.OrderByDescending(x=>x.load).ThenByDescending(x=>x.mb).Take(7)
    .Concat(fresh.Values.OrderByDescending(x=>x.mb).Take(6)).Concat(fresh.Values.Where(x=>x.window).OrderByDescending(x=>x.stuck).Take(26)).Distinct().ToArray();
  sampled=DateTime.Now.ToString("HH:mm:ss");
  try{
   var clocks=new List<int>();
   using(var q=new ManagementObjectSearcher("SELECT Name, ProcessorFrequency FROM Win32_PerfFormattedData_Counters_ProcessorInformation"))
   using(var list=q.Get())foreach(ManagementObject x in list)using(x){
    if(!x["Name"].ToString().Contains("Total"))clocks.Add(Convert.ToInt32(x["ProcessorFrequency"]));
   }
   freqs=clocks.ToArray();
  }catch{}
 }
 internal bool CloseWindow(string id){
  var x=tasks.FirstOrDefault(t=>t.window&&t.tag==id);
  if(x==null)return false;
  using(var p=Process.GetProcessById(x.pid)){
   if(p.Id==Process.GetCurrentProcess().Id||p.StartTime.ToUniversalTime().Ticks!=x.ticks||p.MainWindowHandle==IntPtr.Zero)return false;
   return p.CloseMainWindow();
  }
 }
 static int CountEvents(string filter){
  try{
   int count=0;
   var query=new EventLogQuery("System",PathType.LogName,"*[System[("+filter+") and TimeCreated[timediff(@SystemTime) <= 86400000]]]");
   query.ReverseDirection=true;
   using(var reader=new EventLogReader(query)){
    while(count<500)using(var record=reader.ReadEvent()){if(record==null)break;count++;}
   }
   return count;
  }catch{return -1;}
 }
 void Storage(){
  whea=CountEvents("Provider[@Name='Microsoft-Windows-WHEA-Logger']");
  diskEvents=CountEvents("(Provider[@Name='disk'] or Provider[@Name='storahci'] or Provider[@Name='stornvme']) and (Level=2 or Level=3)");
  var volumes=new List<object>();
  foreach(var d in DriveInfo.GetDrives())try{
   if(d.DriveType==DriveType.Fixed&&d.IsReady)volumes.Add(new {name=d.Name,free=Math.Round(d.AvailableFreeSpace/1073741824d,1),total=Math.Round(d.TotalSize/1073741824d,1)});
  }catch{}
  drives=volumes.ToArray();
  try{using(var q=new ManagementObjectSearcher("SELECT ConfiguredClockSpeed FROM Win32_PhysicalMemory"))
   using(var list=q.Get())foreach(ManagementObject x in list)using(x){ramSpeed=Convert.ToInt32(x["ConfiguredClockSpeed"]);break;}
  }catch{}
  var cooling=new List<object>();
  foreach(string space in new[]{"LibreHardwareMonitor","OpenHardwareMonitor"})try{
   using(var q=new ManagementObjectSearcher(@"root\"+space,"SELECT Name,Value,SensorType FROM Sensor"))
   using(var list=q.Get())foreach(ManagementObject x in list)using(x){
    var type=(string)x["SensorType"];string name=(string)x["Name"];
    if(type=="Fan"||type=="Power"&&name.Contains("CPU Package")||type=="Temperature"&&name.ToLowerInvariant().Contains("hot spot"))
     if(x["Value"]!=null)cooling.Add(new {name=name,unit=type=="Fan"?"RPM":type=="Power"?"Вт":"°C",value=Math.Round(Convert.ToDouble(x["Value"]))});
   }
   if(cooling.Count>0)break;
  }catch{}
  fans=cooling.ToArray();
  // Fixed Windows Storage query only. No input from the client enters this command.
  const string script=@"[Console]::OutputEncoding=[Text.Encoding]::UTF8;$list=@(Get-PhysicalDisk|Where-Object {$_.Size -gt 1GB}|ForEach-Object {$p=$_;$r=$p|Get-StorageReliabilityCounter -ErrorAction SilentlyContinue;[pscustomobject]@{name=$p.FriendlyName;size=[math]::Round($p.Size/1GB);bus=[string]$p.BusType;health=[string]$p.HealthStatus;temp=$r.Temperature;wear=$r.Wear;reads=$r.ReadErrorsUncorrected;writes=$r.WriteErrorsUncorrected}});ConvertTo-Json -InputObject $list -Compress";
  var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile -NonInteractive -Command \""+script+"\""){
   CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
  using(var p=Process.Start(info)){
   var output=p.StandardOutput.ReadToEndAsync();p.BeginErrorReadLine();
   if(!p.WaitForExit(25000)){try{p.Kill();}catch{}return;}
   if(p.ExitCode==0&&output.Wait(2000)){
    var rows=new JavaScriptSerializer().Deserialize<object[]>(output.Result);
    if(rows!=null){disks=rows;ready=true;storageAt=DateTime.Now.ToString("HH:mm");}
   }
  }
 }
 void Network(){
  foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
   if(n.NetworkInterfaceType!=NetworkInterfaceType.Ethernet||n.OperationalStatus!=OperationalStatus.Up||n.Name.StartsWith("vEthernet")||n.GetIPProperties().GatewayAddresses.Count==0)continue;
   var hw=n.GetPhysicalAddress().GetAddressBytes();if(hw.Length!=6)continue;
   foreach(var a in n.GetIPProperties().UnicastAddresses){
    if(a.Address.AddressFamily!=AddressFamily.InterNetwork||a.IPv4Mask==null)continue;
    byte[] b=a.Address.GetAddressBytes(),m=a.IPv4Mask.GetAddressBytes();
    if(!(b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31))continue;
    for(int i=0;i<4;i++)b[i]=(byte)(b[i]|~m[i]);
    broadcast=new System.Net.IPAddress(b).ToString();mac=BitConverter.ToString(hw).Replace("-","");return;
   }
  }
 }
 [DllImport("powrprof.dll")]static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr guid);
 [DllImport("powrprof.dll")]static extern uint PowerSetActiveScheme(IntPtr root,ref Guid guid);
 [DllImport("powrprof.dll")]static extern uint PowerEnumerate(IntPtr root,IntPtr scheme,IntPtr group,uint access,uint i,out Guid buffer,ref uint size);
 [DllImport("powrprof.dll")]static extern uint PowerReadFriendlyName(IntPtr root,ref Guid scheme,IntPtr group,IntPtr setting,byte[] buffer,ref uint size);
 [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr p);
 void Power(){
  IntPtr ptr;
  if(PowerGetActiveScheme(IntPtr.Zero,out ptr)==0)try{plan=((Guid)Marshal.PtrToStructure(ptr,typeof(Guid))).ToString();}finally{LocalFree(ptr);}
  var items=new List<object>();var keys=new List<string>();
  for(uint i=0;i<40;i++){
   Guid guid;uint size=16;
   if(PowerEnumerate(IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,16,i,out guid,ref size)!=0)break;
   var buf=new byte[512];size=512;
   if(PowerReadFriendlyName(IntPtr.Zero,ref guid,IntPtr.Zero,IntPtr.Zero,buf,ref size)!=0)continue;
   items.Add(new {name=Encoding.Unicode.GetString(buf,0,(int)size).TrimEnd('\0'),id=guid.ToString()});keys.Add(guid.ToString());
  }
  plans=items.ToArray();installedPlans=keys.ToArray();
 }
 public bool Select(string key){
  if(!installedPlans.Contains(key))return false;
  var g=Guid.Parse(key);
  if(PowerSetActiveScheme(IntPtr.Zero,ref g)!=0)return false;plan=key;return true;
 }
}
}
