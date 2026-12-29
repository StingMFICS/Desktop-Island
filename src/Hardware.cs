using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PeripheralBattery {
internal static class Hardware {
 internal static volatile string Cpu="CPU", Gpu="GPU";
 internal static volatile bool Happ,Light,Audio,Clip;
 internal static volatile bool Ready;
 internal static bool SupportsOS(){
  try{return Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","0"))>=18362&&Environment.Is64BitOperatingSystem;}catch{return false;}
 }
 internal static string Short(string text){
  text=Regex.Replace(text,@"(?i)Ryzen \d |RTX |GTX |Arc |Radeon |Gen Intel\(R\) Core\(TM\) |^\d+th ","").Replace(" SUPER"," S");
  return Regex.Replace(Regex.Replace(text,@"(?i)\(R\)|\(TM\)|NVIDIA |GeForce |AMD |Intel |Core |Radeon | Processor| CPU| @ .*| \d+-Core.*| with .*",""),@"\s+"," ").Trim();
 }
 static void Rows(string space,string query,Action<ManagementObject> read){
  try{
   var opts=new EnumerationOptions{Timeout=TimeSpan.FromSeconds(2),ReturnImmediately=true};
   using(var search=new ManagementObjectSearcher(new ManagementScope(@"\\.\root\"+space),new ObjectQuery(query),opts))
   using(var rows=search.Get())foreach(ManagementObject row in rows)using(row)read(row);
  }catch{}
 }
 internal static void Detect(){
  try{
   Cpu=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString","CPU")).Trim();
  }catch{}
  var adapters=new List<string>();
  Rows("CIMV2","SELECT Name,PNPDeviceID FROM Win32_VideoController",r=>{
   string name=Convert.ToString(r["Name"]);
   if(Convert.ToString(r["PNPDeviceID"]).StartsWith("PCI",StringComparison.OrdinalIgnoreCase)&&name.Length>0)adapters.Add(name);
  });
  if(adapters.Count>0)Gpu=adapters.OrderByDescending(n=>Regex.IsMatch(n,@"(?i)RTX|GTX|Arc |RX \d")).First();
  RefreshHapp();
  try{Light=Brightness.Get()>=0;}catch{}
  try{Clip=Windows.Foundation.Metadata.ApiInformation.IsMethodPresent("Windows.ApplicationModel.DataTransfer.Clipboard","GetHistoryItemsAsync");}catch{}
  Ready=true;
 }
 internal static void RefreshHapp(){
  try{using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Happ\OrganizationDefaults\Preferences"))Happ=key!=null;}catch{Happ=false;}
 }
 internal static int Classify(string id,string name){
  id=id.ToLowerInvariant();name=name.ToLowerInvariant();
  if(id.Contains("/gpu-")||id.Contains("/gpu/"))return name.Contains("core")||name.Contains("gpu temperature")?4:3;
  if(id.Contains("cpu/"))return name.Contains("package")||name.Contains("tctl")||name.Contains("t die")||name.Contains("tdie")?2:1;
  return 0;
 }
 internal static void Sensors(out int cpu,out int gpu){
  int[] best={-1,-1,-1,-1,-1};
  foreach(string space in new[]{"LibreHardwareMonitor","OpenHardwareMonitor"}){
   Rows(space,"SELECT Identifier, Name, Value FROM Sensor WHERE SensorType = 'Temperature'",row=>{
    int key=Classify(Convert.ToString(row["Identifier"]),Convert.ToString(row["Name"]));
    double t=Convert.ToDouble(row["Value"]);
    if(key!=0&&t>0&&t<130)best[key]=Math.Max(best[key],(int)Math.Round(t));
   });
   if(best[1]+best[2]>0&&best[3]+best[4]>0)break;
  }
  cpu=best[2]>0?best[2]:best[1];gpu=best[4]>0?best[4]:best[3];
 }
}

// Bind only the verified ZeroMQ build from a known DeepCool service or client installation.
internal static class DeepCool {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]static extern IntPtr GetProcAddress(IntPtr lib,string name);
 internal delegate IntPtr Create();
 internal delegate IntPtr Socket(IntPtr ctx,int type);
 internal delegate int Connect(IntPtr socket,string address);
 internal delegate int Set(IntPtr socket,int key,byte[] val,UIntPtr size);
 internal delegate int Receive(IntPtr socket,[Out] byte[] buf,UIntPtr length,int flags);
 internal delegate int Close(IntPtr obj);
 internal static Create NewContext;
 internal static Socket Open;
 internal static Connect Join;
 internal static Set Option;
 internal static Receive Read;
 internal static Close Disconnect,End;
 static IntPtr module;
 static T Bind<T>(string name)where T:class{return Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,name),typeof(T)) as T;}
 static IEnumerable<string> Locations(){
  const string dll="libzmq-v143-mt-4_3_5.dll";
  // A service started via NSSM may be running as SYSTEM. Reading its registered
  // path works even when MainModule cannot be opened from the desktop session.
  string service=null;
  try{
   var path=Convert.ToString(Registry.GetValue(
    @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Deep Cool Helper Service\Parameters","Application","")).Trim().Trim('"');
   if(Path.IsPathRooted(path)&&!path.StartsWith(@"\\")&&String.Equals(Path.GetFileName(path),"deep_service.exe",StringComparison.OrdinalIgnoreCase))
    service=Path.Combine(Path.GetDirectoryName(path),dll);
  }catch{}
  if(service!=null)yield return service;
  foreach(string name in new[]{"deep_service","DeepCool"}){
   foreach(var proc in Process.GetProcessesByName(name)){
    string file=null;
    using(proc)try{
     string folder=Path.GetDirectoryName(proc.MainModule.FileName);
     file=Path.Combine(name=="DeepCool"?Path.Combine(folder,@"resources\service\x64"):folder,dll);
    }catch{}
    if(file!=null)yield return file;
   }
  }
 }
 static readonly object gate=new object();
 internal static bool Load(){
  lock(gate){
   if(NewContext!=null)return true;
   foreach(string file in Locations().Distinct(StringComparer.OrdinalIgnoreCase))try{
    using(var stream=File.OpenRead(file))using(var sha=SHA256.Create()){
     if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!="ED2098ED79ADCA2B7728919FA84894252368E4D4774A7AA22DC2B9FBE9BEA61F")continue;
     module=LoadLibraryEx(file,IntPtr.Zero,0x900);
    }
    if(module==IntPtr.Zero)continue;
    Open=Bind<Socket>("zmq_socket");Join=Bind<Connect>("zmq_connect");Option=Bind<Set>("zmq_setsockopt");
    Read=Bind<Receive>("zmq_recv");Disconnect=Bind<Close>("zmq_close");End=Bind<Close>("zmq_ctx_term");
    NewContext=Bind<Create>("zmq_ctx_new");return true;
   }catch{}
   return false;
  }
 }
 internal sealed class TemperatureFeed:IDisposable {
  readonly byte[] buf=new byte[65536];
  IntPtr ctx,sock;
  DateTime retry;
  int misses;
  internal int[] Cooling;
  internal static int[] FanReadings(string frame){
   // Consume only the tachometers from the same bounded, verified local sensor stream.
   try{
    int start=frame.IndexOf('{'),end=frame.LastIndexOf('}');
    if(start<0||end<=start||end-start>65536)return null;
    var parser=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=30};
    var data=parser.DeserializeObject(frame.Substring(start,end-start+1)) as Dictionary<string,object>;
    object board,fan;
    if(data==null||!data.TryGetValue("mainboard",out board))return null;
    var mb=board as Dictionary<string,object>;
    if(mb==null||!mb.TryGetValue("fan",out fan))return null;
    var speeds=fan as Dictionary<string,object>;
    if(speeds==null)return null;
    var names=new[]{"CPU","System 1","System 2","System 4"};
    int[] values={-1,-1,-1,-1};
    for(int i=0;i<names.Length;i++){
     object value;
     if(!speeds.TryGetValue(names[i],out value)||value==null||value is bool)continue;
     int rpm=Convert.ToInt32(value,System.Globalization.CultureInfo.InvariantCulture);
     if(rpm>=0&&rpm<=12000)values[i]=rpm;
    }
    return values;
   }catch{return null;}
  }
  static readonly Regex CpuTemp=new Regex("\"cpu\"\\s*:\\s*\\{[^}]*?\"temperature\"\\s*:\\s*([0-9]+)");
  bool Connect(){
   string url=File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"DeepCool","port.json"));
   var m=Regex.Match(url,"\"pubUrl\"\\s*:\\s*\"(tcp://127\\.0\\.0\\.1:[0-9]{2,5})\"");
   if(!m.Success||!Load())return false;
   ctx=NewContext();if(ctx==IntPtr.Zero)return false;
   sock=Open(ctx,2);
   return sock!=IntPtr.Zero && Option(sock,27,BitConverter.GetBytes(1150),(UIntPtr)4)==0 &&
     Option(sock,6,System.Text.Encoding.ASCII.GetBytes("sdkData#"),(UIntPtr)8)==0 && Join(sock,m.Groups[1].Value)==0;
  }
  internal int Next(){
   if(sock==IntPtr.Zero&&DateTime.UtcNow<retry){Thread.Sleep(800);return -1;}
   try{
    if(sock!=IntPtr.Zero||Connect()){
     int n=Read(sock,buf,(UIntPtr)buf.Length,0);
     if(n>0&&n<=buf.Length){
      var text=System.Text.Encoding.UTF8.GetString(buf,0,n);
      var m=CpuTemp.Match(text);int t;
      Cooling=FanReadings(text);
      if(m.Success&&int.TryParse(m.Groups[1].Value,out t)&&t>0&&t<130){misses=0;return t;}
     }
     if(++misses<5)return -1;
    }
   }catch{}
   Dispose();retry=DateTime.UtcNow.AddSeconds(5);
   return -1;
  }
  public void Dispose(){
   if(sock!=IntPtr.Zero){Disconnect(sock);sock=IntPtr.Zero;}
   if(ctx!=IntPtr.Zero){End(ctx);ctx=IntPtr.Zero;}
   misses=0;
  }
 }
}
}
