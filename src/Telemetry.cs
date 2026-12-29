using System;
using System.Net;
using System.Net.NetworkInformation;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Text.RegularExpressions;
namespace PeripheralBattery {
internal sealed class Telemetry:IDisposable {
 [DllImport("nvml.dll") ,DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlInit_v2();
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetHandleByIndex_v2(uint i,out IntPtr dev);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetTemperature(IntPtr dev,uint index,out uint result);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlShutdown();
 [StructLayout(LayoutKind.Sequential)]struct Usage{public uint gpu,mem;}
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetUtilizationRates(IntPtr dev,out Usage data);
 [StructLayout(LayoutKind.Sequential)]struct Vram {public ulong total,free,used;}
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetMemoryInfo(IntPtr d,out Vram v);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetClockInfo(IntPtr d,uint t,out uint n);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetPowerUsage(IntPtr d,out uint n);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetFanSpeed(IntPtr d,out uint n);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr d,out ulong mask);
 public volatile int GpuUse=-1,Clock=-1,Watts=-1,Fan=-1,VUsed=-1,VTotal=-1,Thermal=-1,Jitter=-1;
 internal volatile int[] FanReadings;
 internal volatile int[] GpuFans;
 [StructLayout(LayoutKind.Sequential)]struct RpmSample {public uint version,fan,speed;}
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetFanSpeedRPM(IntPtr device,ref RpmSample result);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetFanSpeed_v2(IntPtr device,uint index,out uint percent);
 static int[] SampleGpuFans(IntPtr d){
  var a=new[]{-1,-1,-1,-1};
  for(uint i=0;i<2;i++){
   try{
    var r=new RpmSample{version=0x100000c,fan=i};
    if(nvmlDeviceGetFanSpeedRPM(d,ref r)==0&&r.speed<=15000)a[i]=(int)r.speed;
   }catch{}
   try{uint s;if(nvmlDeviceGetFanSpeed_v2(d,i,out s)==0&&s<=100)a[i+2]=(int)s;}catch{}
  }
  return a;
 }
 int lastProbe=-1;
 void GpuStats(IntPtr d){
  GpuFans=SampleGpuFans(d);
  uint n;Vram v;ulong bits;
  try{if(nvmlDeviceGetMemoryInfo(d,out v)==0){VUsed=(int)(v.used>>20);VTotal=(int)(v.total>>20);}}catch{}
  try{Clock=nvmlDeviceGetClockInfo(d,0,out n)==0?(int)n:-1;}catch{}
  try{Watts=nvmlDeviceGetPowerUsage(d,out n)==0?(int)n/1000:-1;}catch{}
  try{Fan=nvmlDeviceGetFanSpeed(d,out n)==0?(int)n:-1;}catch{}
  try{Thermal=nvmlDeviceGetCurrentClocksThrottleReasons(d,out bits)==0?((bits&96)!=0?1:0):-1;}catch{}
 }
 [StructLayout(LayoutKind.Sequential)]struct Mem { public uint Size,Load;public ulong Total,Avail,Page,FreePage,Virt,FreeVirt,Ext; }
 [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Mem mem);
 [DllImport("iphlpapi.dll")]static extern int GetExtendedTcpTable(IntPtr data,ref int length,bool sort,int family,int table,uint reserved);

 [DllImport("iphlpapi.dll")] static extern int GetPerTcpConnectionEStats(IntPtr row,int type,ref byte rw,uint rwver,uint rwlen,IntPtr ros,uint rosv,uint rosl,[Out] uint[] data,uint ver,uint len);
 [DllImport("iphlpapi.dll")] static extern int SetPerTcpConnectionEStats(IntPtr row,int type,ref byte rw,uint ver,uint size,uint flags);
 static int ReadRtt(IntPtr row){
  byte enabled=0;uint[] stats=new uint[40];bool changed=false;
  try{
   if(GetPerTcpConnectionEStats(row,3,ref enabled,0,1,IntPtr.Zero,0,0,stats,0,160)!=0)return -1;
   if(enabled==0){
    enabled=1;if(SetPerTcpConnectionEStats(row,3,ref enabled,0,1,0)!=0)return -1;
    changed=true;
    if(GetPerTcpConnectionEStats(row,3,ref enabled,0,1,IntPtr.Zero,0,0,stats,0,160)!=0||enabled!=1)return -1;
   }
   return stats[27]>0&&stats[27]<60000?(int)stats[27]:-1;
  }finally{if(changed){enabled=0;SetPerTcpConnectionEStats(row,3,ref enabled,0,1,0);}}
 }
 static int DnsProbe(){
  try{
   using(var sock=new System.Net.Sockets.UdpClient()){
    sock.Client.ReceiveTimeout=1700;
    sock.Connect("1.1.1.1",53);
    byte[] query={0,0,1,0,0,1,0,0,0,0,0,0,3,111,110,101,3,111,110,101,3,111,110,101,3,111,110,101,0,0,1,0,1};
    byte[] id=Guid.NewGuid().ToByteArray();query[0]=id[0];query[1]=id[1];
    var timer=Stopwatch.StartNew();sock.Send(query,query.Length);IPEndPoint remote=null;
    var reply=sock.Receive(ref remote);
    if(reply.Length>=12&&reply[0]==query[0]&&reply[1]==query[1]&&(reply[2]&128)!=0)return (int)timer.ElapsedMilliseconds;
   }
  }catch{}
  return -1;
 }
 static bool Connected(string host,int port,int pid,List<int> samples){
  bool found=false;int countRows=0;
  if(port<=0||port>65535||Uri.CheckHostName(host)==UriHostNameType.Unknown)return false;
  var addresses=Dns.GetHostAddresses(host);
  foreach(int family in new[]{2,23}){
   var ips=addresses.Where(a=> (int)a.AddressFamily==family).ToArray();if(ips.Length==0)continue;
   int size=0;GetExtendedTcpTable(IntPtr.Zero,ref size,false,family,5,0);
   if(size<4||size>16000000)continue;
   IntPtr p=Marshal.AllocHGlobal(size+4096);
   try{
    size+=4096;if(GetExtendedTcpTable(p,ref size,false,family,5,0)!=0)continue;
    int count=Marshal.ReadInt32(p),step=family==2?24:56;
    for(int i=0;i<count&&4+(i+1)*step<=size;i++){
     IntPtr row=IntPtr.Add(p,4+i*step);
     if(Marshal.ReadInt32(row,step-4)!=pid||Marshal.ReadInt32(row,family==2?0:48)!=5)continue;
     int off=family==2?16:44;
     if(Marshal.ReadByte(row,off)*256+Marshal.ReadByte(row,off+1)!=port)continue;
     byte[] bytes=new byte[family==2?4:16];Marshal.Copy(IntPtr.Add(row,family==2?12:24),bytes,0,bytes.Length);
     if(ips.Contains(new IPAddress(bytes))){
       found=true;
       if(family==2){int sample=ReadRtt(row);if(sample>0)samples.Add(sample);}
       if(++countRows>=9)return true;
     }
    }
   }finally{Marshal.FreeHGlobal(p);}
  }
  return found;
 }
 public volatile int Cpu=-1,Gpu=-1,Ram=-1; public double Used,Total,Down=-1,Up=-1;
 public volatile bool Tunnel,Verified;
 // Publish coherent, successful VPN observations after each probe. A missing
 // TCP flow to the selected server alone doesn't imply a disconnected VPN.
 public sealed class VpnSnapshot {
  public readonly DateTime started;
  public readonly bool tun,core,server;
  public VpnSnapshot(DateTime when,bool t,bool c,bool s){started=when;tun=t;core=c;server=s;}
 }
 public volatile VpnSnapshot vpnSnapshot;
 public volatile string Server="",VpnDelay="—";public string Delay="—",Loss="—",Nic="";public int TotalSamples;
 public readonly List<double> History=new List<double>();
 readonly Queue<bool> results=new Queue<bool>();
 long rx=-1,tx=-1;DateTime last,probe,check;

 volatile bool dead;int running,listener;
 public void Update(bool latency=true){
  if(dead)return; Interlocked.Exchange(ref lastTick,DateTime.UtcNow.Ticks);
  if(Interlocked.CompareExchange(ref running,1,0)==0)Task.Run(()=>{try{Sample(latency);}catch{}finally{running=0;}});
  Sensors();
 }
 public void Sensors(){
  if(dead)return;
  Interlocked.Exchange(ref lastTick,DateTime.UtcNow.Ticks);
  if(Interlocked.CompareExchange(ref listener,1,0)==0)Task.Factory.StartNew(Temperatures,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
 }
 long lastTick;
 volatile int otherCpu=-1,otherGpu=-1;
 int otherBusy;DateTime nextOther;
 void PollOther(){
  if(DateTime.UtcNow<nextOther||Interlocked.Exchange(ref otherBusy,1)!=0)return;
  Task.Run(()=>{
   try{int a,b;Hardware.Sensors(out a,out b);otherCpu=a;otherGpu=b;
    nextOther=DateTime.UtcNow.AddSeconds((a>0||b>0)?4:30);
   }catch{}finally{Interlocked.Exchange(ref otherBusy,0);}
  });
 }
 void Temperatures(){
  var feed=new DeepCool.TemperatureFeed();IntPtr gpu=IntPtr.Zero;bool init=false;
  try{
   try{init=nvmlInit_v2()==0;if(init)nvmlDeviceGetHandleByIndex_v2(0,out gpu);}catch{}
   DateTime cpuSeen=DateTime.MinValue;
   while(!dead&&DateTime.UtcNow.Ticks-Interlocked.Read(ref lastTick)<TimeSpan.FromSeconds(7).Ticks){
    int temp=feed.Next();
    if(temp>0){Cpu=temp;cpuSeen=DateTime.UtcNow;FanReadings=feed.Cooling;}
    uint t;Gpu=(gpu!=IntPtr.Zero&&nvmlDeviceGetTemperature(gpu,0,out t)==0&&t>0&&t<130)?(int)t:otherGpu;
    try{Usage u;GpuUse=gpu!=IntPtr.Zero&&nvmlDeviceGetUtilizationRates(gpu,out u)==0&&u.gpu<=100?(int)u.gpu:-1;}catch{GpuUse=-1;}
    if(gpu!=IntPtr.Zero)GpuStats(gpu);
    bool needCpu=(DateTime.UtcNow-cpuSeen).TotalSeconds>4;
    if(needCpu||gpu==IntPtr.Zero)PollOther();
    if(needCpu){Cpu=otherCpu;FanReadings=null;}
   }
  }catch{}finally{
   feed.Dispose();if(init)nvmlShutdown();
   FanReadings=GpuFans=null;Cpu=Gpu=GpuUse=Clock=Watts=Fan=VUsed=VTotal=Thermal=-1;listener=0;
  }
 }
 static int Echo(string address){
  try{using(var ping=new Ping()){var r=ping.Send(address,1050);if(r.Status==IPStatus.Success)return (int)r.RoundtripTime;}}catch{}
  return -1;
 }
 static string Ms(int v){return v<0?"—":v==0?L.T("<1 мс","<1 ms"):v+L.T(" мс"," ms");}
 void Sample(bool latency){
  Mem m=new Mem();m.Size=(uint)Marshal.SizeOf(m);if(GlobalMemoryStatusEx(ref m)){Ram=(int)m.Load;Total=m.Total/1073741824d;Used=Total-m.Avail/1073741824d;}
  if((DateTime.UtcNow-last).TotalMilliseconds<600&&(!latency||DateTime.UtcNow<probe))return;
  var nets=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up).ToArray();
  var nic=nets.Where(n=>(n.NetworkInterfaceType==NetworkInterfaceType.Ethernet||n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)&&!n.Name.StartsWith("vEthernet")&&n.Name!="happ-xray"&&n.GetIPProperties().GatewayAddresses.Count!=0).OrderByDescending(n=>n.Speed).FirstOrDefault();
  DateTime now=DateTime.UtcNow;
  string name=nic==null?"":nic.Name;
  bool tun=nets.Any(n=>n.Name.Equals("happ-xray",StringComparison.OrdinalIgnoreCase));
  if(Nic!=name||tun!=Tunnel||now-last>TimeSpan.FromSeconds(8)){results.Clear();lock(History)History.Clear();rx=-1;TotalSamples=0;Delay=Loss="—";probe=DateTime.MinValue;}
  Nic=name;Tunnel=tun;
  if(nic!=null){
   var n=nic.GetIPStatistics();double secs=(now-last).TotalSeconds;
   if(rx>=0&&secs>0.1){Down=Math.Max(0,n.BytesReceived-rx)/secs/125000d;Up=Math.Max(0,n.BytesSent-tx)/secs/125000d;lock(History){History.Add(Down);if(History.Count>42)History.RemoveAt(0);}}else Down=Up=-1;
   rx=n.BytesReceived;tx=n.BytesSent;
  }else{Down=Up=-1;rx=-1;}
  last=now;
  if(latency&&now>=probe&&nic!=null){
   probe=now.AddSeconds(3);int r=DnsProbe();Jitter=r>=0&&lastProbe>=0?Math.Abs(r-lastProbe):-1;lastProbe=r;Delay=Ms(r);results.Enqueue(r>=0);while(results.Count>30)results.Dequeue();
   TotalSamples=results.Count; Loss=(results.Count(x=>!x)*100.0/results.Count).ToString("0.#")+"%";
  }
 }
 int vpnBusy;
 public void UpdateVpn(bool fast=false){
  if(dead||DateTime.UtcNow<check||Interlocked.CompareExchange(ref vpnBusy,1,0)!=0)return;
  var started=DateTime.UtcNow;check=started.AddSeconds(fast?1:5);
  Task.Run(()=>{
   try{
    bool tun=NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up && n.Name.Equals("happ-xray",StringComparison.OrdinalIgnoreCase));
    Tunnel=tun;
   var samples=new List<int>();bool match=false,core=false;string host="",label="";int port=0;
   try{
    using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Happ\OrganizationDefaults\Preferences")){
     if(key!=null){host=Convert.ToString(key.GetValue("lastServerHost"));label=Convert.ToString(key.GetValue("lastServerName"));int.TryParse(Convert.ToString(key.GetValue("lastServerPort")),out port);}
    }
       }catch{}
   foreach(var proc in Process.GetProcessesByName("xray"))using(proc){
    core=true;
    try{if(!String.IsNullOrEmpty(host)&&port>0&&Connected(host,port,proc.Id,samples))match=true;}catch{}
   }
   vpnSnapshot=new VpnSnapshot(started,tun,core,match);
   Verified=match;Server=match?(String.IsNullOrWhiteSpace(label)?L.T("Узел подтверждён","Server verified"):label):tun?L.T("Узел не подтверждён","Server unverified"):L.T("Нет соединения","Disconnected");
   samples.Sort();VpnDelay=samples.Count>0?"TCP "+Ms(samples[samples.Count/2]):match&&!tun?"ICMP "+Ms(Echo(host)):"—";

   }catch{Verified=Tunnel=false;VpnDelay="—";Server=L.T("Проверка недоступна","Check unavailable");}
   finally{Interlocked.Exchange(ref vpnBusy,0);}
  });
 }
 public void Dispose(){dead=true;}
}
}
