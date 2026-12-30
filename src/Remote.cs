using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace PeripheralBattery {
internal sealed partial class Host {
 readonly JavaScriptSerializer serializer=new JavaScriptSerializer();
 readonly Diagnostics diag=new Diagnostics();
 readonly CoolingProfiles coolingProfiles=CoolingProfiles.Shared;
 readonly Frames frames=new Frames();
 readonly Sound mixer=new Sound();
 Island island;Telemetry stats;
 DateTime nextAudio,untilPower,untilPause,confirmUntil,lastAct;
 string scheduled="",pendingCommand="",challenge="",note="";
 int mic=-1;
 object[] sessionsAudio=new object[0];
 volatile string checks="";
 bool autoConnect,hadLink,wantedHapp;DateTime lastLink,retryLink,happCheck,happNotice,happSent;
 readonly List<string> launchers=new List<string>();
 readonly Dictionary<string,string> paths=new Dictionary<string,string>();
 void AttachApp(string name,string path){
  if(File.Exists(path)){launchers.Add(name);paths.Add(name,path);}
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr names,ref uint size,IntPtr buffer);
 const string CodexFamily="OpenAI.Codex_2p2nqsd0c76g0";
 static bool HasCodex(){
  uint count=0,size=0;
  try{return GetPackagesByPackageFamily(CodexFamily,ref count,IntPtr.Zero,ref size,IntPtr.Zero)==122&&count>0;}
  catch{return false;}
 }
 static string RegisteredApp(string exe){
  foreach(string hive in new[]{@"HKEY_CURRENT_USER",@"HKEY_LOCAL_MACHINE"}){
   string value=Convert.ToString(Registry.GetValue(hive+@"\Software\Microsoft\Windows\CurrentVersion\App Paths\"+exe,"","")).Trim('"');
   if(Path.IsPathRooted(value)&&!value.StartsWith(@"\\")&&String.Equals(Path.GetFileName(value),exe,StringComparison.OrdinalIgnoreCase)&&File.Exists(value))return value;
  }
  return "";
 }
 void AddKnown(string name,string exe,params string[] candidates){
  if(paths.ContainsKey(name))return;
  foreach(string candidate in candidates){
   if(!File.Exists(candidate))continue;
   AttachApp(name,candidate);return;
  }
  AttachApp(name,RegisteredApp(exe));
 }
 void FindPrograms(){
  var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
  var roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
  var pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
  var pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
  string programs=pf+Path.DirectorySeparatorChar;
  if(HasCodex())launchers.Add("Codex");
  AddKnown("Telegram","Telegram.exe",Path.Combine(roaming,@"Telegram Desktop\Telegram.exe"),Path.Combine(local,@"Telegram Desktop\Telegram.exe"));
  AddKnown("Discord","Discord.exe",Path.Combine(local,@"Discord\Discord.exe"));
  AddKnown("TeamSpeak","TeamSpeak.exe",programs+@"TS\TeamSpeak.exe",Path.Combine(pf,@"TeamSpeak\TeamSpeak.exe"));
  AddKnown("Spotify","Spotify.exe",Path.Combine(roaming,@"Spotify\Spotify.exe"));
  AddKnown("Battle.net","Battle.net Launcher.exe",programs+@"Battle.net\Battle.net Launcher.exe",Path.Combine(pf86,@"Battle.net\Battle.net Launcher.exe"));
  AddKnown("Chrome","chrome.exe",Path.Combine(pf,@"Google\Chrome\Application\chrome.exe"),Path.Combine(local,@"Google\Chrome\Application\chrome.exe"));
  AddKnown("Firefox","firefox.exe",Path.Combine(pf,@"Mozilla Firefox\firefox.exe"),Path.Combine(pf86,@"Mozilla Firefox\firefox.exe"));
  AddKnown("Edge","msedge.exe",Path.Combine(pf86,@"Microsoft\Edge\Application\msedge.exe"));
  AddKnown("LM Studio","LM Studio.exe",programs+@"LMStudio\LM Studio\LM Studio.exe",Path.Combine(local,@"Programs\LM Studio\LM Studio.exe"));
  AddKnown("Zetasizer","NanoApplication.exe",programs+@"Zeta\Zetasizer Software\NanoApplication.exe",Path.Combine(pf86,@"Malvern Instruments\Zetasizer Software\NanoApplication.exe"));
  AddKnown("Fiji","fiji-windows-x64.exe",programs+@"Fiji.app\fiji-windows-x64.exe");
  AddKnown("Mendeley","Mendeley Reference Manager.exe",programs+@"Mendeley Reference Manager\Mendeley Reference Manager.exe");
  AddKnown("Word","WINWORD.EXE");
  AddKnown("Excel","EXCEL.EXE");
  AddKnown("VS Code","Code.exe",Path.Combine(local,@"Programs\Microsoft VS Code\Code.exe"));
  AddKnown("Notepad++","notepad++.exe",programs+@"Notepad++\notepad++.exe");
  AddKnown("qBittorrent","qbittorrent.exe",programs+@"qBittorrent\qbittorrent.exe");
  AddKnown("VLC","vlc.exe",programs+@"VideoLAN\VLC\vlc.exe");
  AddKnown("OBS Studio","obs64.exe",programs+@"obs-studio\bin\64bit\obs64.exe",Path.Combine(pf,@"obs-studio\bin\64bit\obs64.exe"));
  AddKnown("Audacity","Audacity.exe",programs+@"Audacity\Audacity.exe");
  AddKnown("Zoom","Zoom.exe",programs+@"Zoom\bin\Zoom.exe",Path.Combine(roaming,@"Zoom\bin\Zoom.exe"));
  AttachApp("Проводник",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"));
  AttachApp("Блокнот",Path.Combine(Environment.SystemDirectory,"notepad.exe"));
 }

 internal void Attach(Island parent,Telemetry t){
  island=parent;stats=t;
  string happ=AppFile("Happ");
  if(!File.Exists(happ)){
   string cmd=Convert.ToString(Registry.GetValue(@"HKEY_CLASSES_ROOT\happ\shell\open\command","",""));
   if(cmd.StartsWith("\"")&&cmd.IndexOf('"',1)>0){
    var candidate=cmd.Split('"')[1];
    if(Path.GetFileName(candidate).Equals("Happ.exe",StringComparison.OrdinalIgnoreCase)&&
       Path.GetFullPath(candidate).StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)+@"\",StringComparison.OrdinalIgnoreCase))happ=candidate;
   }
  }
  FindPrograms();
  AttachApp("Happ",happ);
  string steam=Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamExe",""));
  AttachApp("Steam",steam);if(paths.ContainsKey("Steam"))launchers.Add("CS2");
  AttachApp("Opera",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Opera\opera.exe"));
  AttachApp("PowerPoint",Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\Software\Microsoft\Windows\CurrentVersion\App Paths\POWERPNT.EXE","","")));

  AttachApp("Калькулятор",Path.Combine(Environment.SystemDirectory,"calc.exe"));
  try{RefreshModes();}catch{}
 }
 static string AppFile(string name){
  foreach(var p in Process.GetProcessesByName(name))using(p)try{return p.MainModule.FileName;}catch{}
  return "";
 }
 bool Launch(string name){
  if(name=="Codex"&&launchers.Contains(name)&&HasCodex()){
   using(var app=Process.Start(new ProcessStartInfo(@"shell:AppsFolder\"+CodexFamily+"!App"){UseShellExecute=true,ErrorDialog=false})){}
   return true;
  }
  string path;bool game=name=="CS2";
  if(!paths.TryGetValue(game?"Steam":name,out path)||!File.Exists(path))return false;
  using(var p=Process.Start(new ProcessStartInfo(path,game?"-applaunch 730":""){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)})){}
  return true;
 }
 internal static string HappCommand(bool on){return on?"happ://connect":"happ://disconnect";}
 internal static bool MatchesHapp(Telemetry.VpnSnapshot observation,DateTime sent,bool on){
  if(observation==null||observation.started<sent)return false;
  return on?observation.server||(observation.tun&&observation.core):!observation.tun&&!observation.core&&!observation.server;
 }
 bool Happ(bool on){
  string path;
  if(!paths.TryGetValue("Happ",out path)||!File.Exists(path))return false;
  var reg=Convert.ToString(Registry.GetValue(@"HKEY_CLASSES_ROOT\happ\shell\open\command","",""));
  if(reg.IndexOf(path,StringComparison.OrdinalIgnoreCase)<0)return false;
  if(!on){autoConnect=false;hadLink=false;}
  if(happCheck!=DateTime.MinValue&&wantedHapp==on)return true;
  if(!on&&Process.GetProcessesByName("Happ").Length==0){
   note="Happ не запущен";happNotice=DateTime.UtcNow.AddSeconds(15);return true;
  }
  using(var p=Process.Start(new ProcessStartInfo(path,HappCommand(on)){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)})){}
  wantedHapp=on;happSent=DateTime.UtcNow;happCheck=happSent.AddSeconds(18);happNotice=happSent.AddSeconds(55);
  note=on?"Happ · подключаю…":"Happ · отключаю…";return true;
 }
 void CheckInternet(bool ipOnly){
  if(checks=="Проверка…")return;
  checks="Проверка…";
  Task.Run(()=>{
   var parts=new List<string>();
   foreach(string site in ipOnly?new[]{"api.ipify.org"}:new[]{"github.com","store.steampowered.com","www.microsoft.com"})try{
    var req=(HttpWebRequest)WebRequest.Create("https://"+site+"/");req.Timeout=4200;req.ReadWriteTimeout=4200;req.Method=ipOnly?"GET":"HEAD";
    req.AllowAutoRedirect=false;req.UserAgent="Desktop-Island";var time=Stopwatch.StartNew();
    using(var res=(HttpWebResponse)req.GetResponse()){
     if(ipOnly){using(var input=new StreamReader(res.GetResponseStream())){
      IPAddress ip;if(IPAddress.TryParse(input.ReadLine(),out ip))parts.Add("IP · "+ip.ToString());}}
     else parts.Add(site+" · HTTP "+(int)res.StatusCode+" · "+time.ElapsedMilliseconds+" мс");
    }
   }catch{parts.Add(site+" · нет ответа");}
   checks=String.Join("\n",parts);
  });
 }
 static long SecondsLeft(DateTime target){return Math.Max(0,(long)Math.Ceiling((target-DateTime.UtcNow).TotalSeconds));}
 // Only the paired native client on the LAN may cache a short-lived wake target.
 // Reading this file never opens a port or modifies the router.
 internal static object ReadWakeWindow(string path,bool roaming,DateTime now){
  if(roaming)return null;
  try{
   var f=new FileInfo(path);
   if(!f.Exists||f.Length>128)return null;
   string[] args=File.ReadAllText(path).Trim().Split('|');
   IPAddress address;int port;long end;
   if(args.Length!=3||!IPAddress.TryParse(args[0],out address)||address.ToString()!=args[0]||
     address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork||
     !Int32.TryParse(args[1],out port)||port<49152||port>65535||
     !long.TryParse(args[2],out end))return null;
   var ip=address.GetAddressBytes();
   if(ip[0]==0||ip[0]==10||ip[0]==127||ip[0]>=224||ip[0]==169&&ip[1]==254||
      ip[0]==100&&ip[1]>=64&&ip[1]<=127||ip[0]==192&&ip[1]==168||ip[0]==172&&ip[1]>=16&&ip[1]<=31)return null;
   long start=(long)(now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
   if(end<=start||end>start+86400)return null;
   return new {ip=args[0],port=port,until=end};
  }catch{return null;}
 }
 // No network address, MAC, tunnel token or port in the background readiness reply.
 [DllImport("kernel32.dll",EntryPoint="GetTickCount64")]static extern ulong WakeTicks();
 static long BootTime(){return DateTimeOffset.UtcNow.ToUnixTimeSeconds()-(long)(WakeTicks()/1000);}
 long WakeEnd(){return !testing&&wake.Expires>DateTimeOffset.UtcNow.ToUnixTimeSeconds()?wake.Expires:0;}
 Result WakeReady(){return Json(new{ready=true,boot=BootTime(),wakeId=wake.marker,wakeEnd=WakeEnd(),wakeDisabled=!wake.Enabled});}
 static object[] WithGpuFans(int[] g,object[] original){
  if(g==null||g.Length!=4)return original;
  var list=new List<object>();
  for(int i=0;i<2;i++){
   int speed=g[i]>=0?g[i]:g[i+2];
   if(speed>=0)list.Add(new {name="GPU · "+(i+1),value=speed,unit=g[i]>=0?"об/мин":"%"});
  }
  return list.Concat(original??new object[0]).ToArray();
 }
 string ExtendedState(bool roaming){
  if(island==null)return "";
  var now=DateTime.UtcNow;
  stats.Update(true);stats.UpdateVpn();diag.Tick();
  if(now>=nextAudio){
   nextAudio=now.AddSeconds(4);
   bool changed;sessionsAudio=mixer.Mix(0,-2,out changed);mic=mixer.Mic(false);
  }
  var cooling=coolingProfiles.GetStatus();
  var data=new {
   api=2,devices=island.Peripherals(),events=island.deviceEvents.ToArray(),night=island.NightActive,canNight=island.CanNight,
   vpn=new {up=stats.Tunnel,verified=stats.Verified,server=stats.Server,delay=stats.VpnDelay,automatic=autoConnect,checks=checks},
   net=new {wakeId=wake.marker,wakeEnd=WakeEnd(),wakeDisabled=!wake.Enabled,boot=BootTime(),wakeStatus=roaming?"":wake.status,wake=ReadWakeWindow(Path.Combine(folder,"wake-window.txt"),roaming||testing||!wake.active,now),delay=stats.Delay,loss=stats.Loss,delta=stats.Jitter,n=stats.TotalSamples,mac=roaming?"":diag.mac,broadcast=roaming?"":diag.broadcast},
   gpu=new {mhz=stats.Clock,watts=stats.Watts,fan=stats.Fan,used=stats.VUsed,total=stats.VTotal,hot=stats.Thermal},
   cpu=diag.freqs,ramSpeed=diag.ramSpeed,whea=diag.whea,ioErrors=diag.diskEvents,disks=diag.disks,volumes=diag.drives,fans=cooling.Readings(stats.FanReadings,WithGpuFans(stats.GpuFans,diag.fans)),cooling=cooling.Info(),
   driveAt=diag.storageAt,processes=diag.tasks,at=diag.sampled,apps=QuietScene.Shared.Actions(CaseLights.Actions(cooling.Apps(launchers))),plan=diag.plan,plans=diag.plans,
   mic=mic,mix=sessionsAudio,game=frames.State(),timer=SecondsLeft(untilPower),task=scheduled,pause=SecondsLeft(untilPause),
   refresh=refreshHz,rates=modes.Keys.ToArray(),revert=SecondsLeft(revertAt),live=true,fastFrames=true,idleMinutes=IdleMinutes,access=fromLaptop?0:ShareSeconds(),trustedDesk=AutoDesk(),shareMessage=shareMessage,offer=fileLabel,bytes=offered==null?0:offered.Length,note=note
  };
  return ",\"plus\":"+serializer.Serialize(data);
 }
 void RevokePlus(){
  if(!fromLaptop)EndSharing();happCheck=DateTime.MinValue;note="";checks="";pendingCommand=challenge="";autoConnect=false;untilPower=untilPause=DateTime.MinValue;scheduled="";
  RestoreRate();
 }
 void ClosePlus(){EndSharing();RevokePlus();frames.Dispose();mixer.Dispose();}
 void PulsePlus(){
  if(island==null)return;
  try{
   var now=DateTime.UtcNow;
   if(sessions[2].Length>0&&DateTime.UtcNow.Ticks>=valid[2]){sessions[2]="";ForgetTrust();RevokePlus();}
   if(!testing){
    if(ip!="")wake.Pulse(ip);
    if(scheduled!=""&&untilPower>now&&(untilPower-now).TotalSeconds<=12&&prepareFor!=untilPower){
     prepareFor=untilPower;if(wake.Enabled)wake.Run(ip,null);
    }
   }
   ViewerPulse();
   if(showing!=null)ShareTick();
   if(revertAt!=DateTime.MinValue&&now>=revertAt)RestoreRate();
   if(untilPause!=DateTime.MinValue&&now>=untilPause){untilPause=DateTime.MinValue;bridge.Pause();}
   if(scheduled!=""&&now>=untilPower){string cmd=scheduled;scheduled="";PowerAction(cmd);}
   frames.Tick();
   if(happCheck!=DateTime.MinValue){
    stats.UpdateVpn(true);
    var state=stats.vpnSnapshot;
    bool ok=MatchesHapp(state,happSent,wantedHapp);
    if(ok||now>=happCheck){
     note=ok?(wantedHapp?(state.server?"Happ · подключён":"Happ · TUN активен, сервер проверяется"):"Happ · отключён"):
      "Happ · "+(wantedHapp?"подключение":"отключение")+" не подтверждено. Проверь окно на ПК.";
     happCheck=DateTime.MinValue;
    }
   }
   if(now>happNotice)note="";
   if(autoConnect){
    stats.UpdateVpn();
    if(stats.Verified){hadLink=true;lastLink=now;}
    if(hadLink&&!stats.Tunnel&&!stats.Verified&&now>retryLink&&(now-lastLink).TotalSeconds>18){
     retryLink=now.AddMinutes(2);hadLink=false;Happ(true);
    }
   }
  }catch{}
 }
 [DllImport("user32.dll")]static extern bool LockWorkStation();
 [DllImport("user32.dll")]static extern IntPtr PostMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);
 DateTime prepareFor;
 bool PowerAction(string cmd){
  if(testing)return false;
  if(cmd=="lock")return LockWorkStation();
  if(cmd=="display"){PostMessage(new IntPtr(0xffff),0x112,new IntPtr(0xF170),new IntPtr(2));return true;}
  if(cmd=="sleep"){Task.Run(()=>{try{wake.BeforePower(ip);}catch{}Application.SetSuspendState(PowerState.Suspend,false,false);});return true;}
  if(cmd!="off"&&cmd!="restart")return false;
  try{wake.BeforePower(ip);}catch{}
  // A zero timeout avoids shutdown.exe's implicit forced application close for positive timeouts.
  using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),cmd=="off"?"/s /t 0":"/r /t 0"){UseShellExecute=false,CreateNoWindow=true})){}
  return true;
 }
 DateTime revertAt;int previousRate,refreshHz;
 readonly Dictionary<int,byte[]> modes=new Dictionary<int,byte[]>();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplaySettings(string name,int index,[In,Out]byte[] mode);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int ChangeDisplaySettings([In]byte[] mode,uint flags);
 static byte[] Mode(int i){
  var d=new byte[220];d[68]=220;
  return EnumDisplaySettings(null,i,d)?d:null;
 }
 void RefreshModes(){
  var start=Mode(-1);if(start==null)return;
  refreshHz=BitConverter.ToInt32(start,184);modes.Clear();
  for(int i=0;i<2048;i++){
   var candidate=Mode(i);if(candidate==null)break;
   int hz=BitConverter.ToInt32(candidate,184);
   if(hz<24||hz>1000||new[]{84,168,172,176,180}.Any(k=>BitConverter.ToInt32(candidate,k)!=BitConverter.ToInt32(start,k)))continue;
   var d=(byte[])start.Clone();BitConverter.GetBytes(0x400000).CopyTo(d,72);BitConverter.GetBytes(hz).CopyTo(d,184);
   modes[hz]=d;
  }
 }
 bool Rate(int hz){
  if(revertAt!=DateTime.MinValue||testing)return false;
  RefreshModes();
  if(!modes.ContainsKey(hz)||!modes.ContainsKey(refreshHz)||hz==refreshHz||ChangeDisplaySettings(modes[hz],2)!=0)return false;
  if(ChangeDisplaySettings(modes[hz],0)!=0)return false;
  previousRate=refreshHz;refreshHz=hz;revertAt=DateTime.UtcNow.AddSeconds(20);return true;
 }
 void RestoreRate(){
  if(revertAt==DateTime.MinValue)return;
  revertAt=DateTime.MinValue;
  if(modes.ContainsKey(previousRate)&&ChangeDisplaySettings(modes[previousRate],0)==0)refreshHz=previousRate;
 }
 Result Json(object data){return new Result(200,serializer.Serialize(data));}
 Result Report(bool ok){return ok?new Result(200):new Result(409);}
 static bool Protected(string action){
  string id=action.Split('=')[0];
  return new[]{"off","restart","sleep","timer","lock","close","rate","vpn","auto","desk","mic","ip","launch","plan","record"}.Contains(id);
 }
 Result ActionFromPhone(string input,bool roaming){
  if(island==null)return new Result(404);
  var now=DateTime.UtcNow;
  bool share=input.StartsWith("desk:");
  if(share)return fromLaptop?new Result(403):Desk(input.Substring(5));
  if(input.Length>256)return new Result(400);
  if((now-lastAct).TotalMilliseconds<45&&!input.StartsWith("accept="))return new Result(429);
  lastAct=now;
  if(input.StartsWith("accept=")){
   if(challenge==""||now>confirmUntil||!Equal(input.Substring(7),challenge))return new Result(403);
   input=pendingCommand;pendingCommand=challenge="";
  }else if(Protected(input)){
   pendingCommand=input;challenge=RandomValue(16);confirmUntil=now.AddSeconds(35);
   return Json(new {challenge=challenge});
  }
  if(testing)return new Result(409);
  var parts=input.Split(new[]{'='},2);string arg=parts.Length==2?parts[1]:"";
  int n;bool number=Int32.TryParse(arg,out n);
  try{
   switch(parts[0]){
    case "desk":return Report(RequestSharing(roaming));
    case "night":if(!island.CanNight||QuietScene.Shared.Busy||QuietScene.Shared.Active)return new Result(409);island.NightSwitch();return new Result(200);
    case "mic":mic=mixer.Mic(true);return Report(mic>=0);
    case "mix":{
     var pair=arg.Split(':');uint id;int level;bool ok;
     if(pair.Length!=2||!uint.TryParse(pair[0],out id)||id==0||!int.TryParse(pair[1],out level)||level< -1||level>100)return new Result(400);
     sessionsAudio=mixer.Mix(id,level,out ok);return Report(ok);}
    case "launch":{
     var scene=QuietScene.Decode(arg);
     if(scene.HasValue)return Report(island.SwitchQuiet(scene.Value));
     var light=CaseLights.Decode(arg);
     if(light.HasValue)return Report(CaseLights.Request(light.Value));
     var choice=CoolingProfiles.Decode(arg);
     return Report(choice==CoolingProfiles.Mode.None?Launch(arg):coolingProfiles.Request(choice));
    }
    case "vpn":if(arg!="on"&&arg!="off")return new Result(400);return Report(Happ(arg=="on"));
    case "auto":autoConnect=arg=="on";hadLink=stats.Verified;lastLink=now;return new Result(200);
    case "sites":case "ip":CheckInternet(input=="ip");return new Result(200);
    case "record":return Report(frames.Start(diag.tasks.FirstOrDefault(x=>x.window&&x.tag==arg)));
    case "stopgame":return Report(frames.Stop());
    case "close":return Report(diag.CloseWindow(arg));
    case "plan":return Report(diag.Select(arg));
    case "rate":return Report(number&&Rate(n));
    case "keep":revertAt=DateTime.MinValue;return new Result(200);
    case "pause":if(!number||n<0||n>240)return new Result(400);untilPause=n==0?DateTime.MinValue:now.AddMinutes(n);return new Result(200);
    case "timer":{
     var item=arg.Split(':');if(item.Length!=2||!new[]{"off","sleep"}.Contains(item[0])||!int.TryParse(item[1],out n)||n<1||n>240)return new Result(400);
     scheduled=item[0];untilPower=now.AddMinutes(n);return new Result(200);}
    case "stop":scheduled="";untilPower=DateTime.MinValue;return new Result(200);
    case "display":case "lock":case "sleep":return Report(PowerAction(input));
    case "off":case "restart":scheduled=parts[0];untilPower=now.AddSeconds(30);return new Result(200);
    case "brightness":if(QuietScene.Shared.Busy)return new Result(409);return Report(bridge.Command(input));
    case "volume":case "play":case "mute":case "device":case "next":case "prev":return Report(bridge.Command(input));
    default:return new Result(404);
   }
  }catch{return new Result(409);}
 }
}
}
