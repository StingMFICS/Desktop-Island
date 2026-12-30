using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace PeripheralBattery {
#if !UNIFIED
internal static class L { public static string T(string ru,string en){return ru;} }
#endif
internal sealed class Bridge:IDisposable {
 [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
 [DllImport("kernel32.dll")]static extern ulong GetTickCount64();
 [StructLayout(LayoutKind.Sequential)]struct Memory {public uint size,load;public ulong total,available,p,q,r,s,t;}
 [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Memory memory);
 readonly Sound audio;
 readonly Player player;
 readonly Telemetry sensors;
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 Sound.Out[] outputs=new Sound.Out[0];
 List<int[]> history=new List<int[]>();
 ulong time,idle;
 int cpu=-1,brightness=-1;
 bool changing,disposed;
 double received=-1,sent=-1;
#if !UNIFIED
 double prevRx=-1,prevTx=-1;
 string nic="";
 DateTime last;
#endif
 DateTime sampled=DateTime.MinValue,screens,refresh;
 string image="";
 Bitmap art;
#if UNIFIED
 public Bridge(Sound output,Player media,Telemetry shared){audio=output;player=media;sensors=shared;}
#else
 public Bridge(){audio=new Sound();player=new Player();sensors=new Telemetry();Task.Run(()=>Hardware.Detect());}
#endif
 public void Tick(){
  if(disposed)return;
  DateTime now=DateTime.UtcNow;
  if((now-sampled).TotalMilliseconds<900)return;
  sampled=now;
#if UNIFIED
  sensors.Update(false);
#else
  sensors.Sensors();
#endif
  ulong a,b,c;if(GetSystemTimes(out a,out b,out c)){
   if(time!=0&&b+c>time)cpu=Math.Max(0,Math.Min(100,(int)Math.Round(100-100d*(a-idle)/(b+c-time))));
   time=b+c;idle=a;
  }
#if UNIFIED
  received=Math.Round(sensors.Down,2);sent=Math.Round(sensors.Up,2);
#else
  try{
   var card=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&
    (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet||n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)
     &&!n.Name.StartsWith("vEthernet")&&n.GetIPProperties().GatewayAddresses.Count>0).OrderByDescending(n=>n.Speed).FirstOrDefault();
   received=sent=-1;
   if(card!=null){
    var stats=card.GetIPStatistics();double seconds=(now-last).TotalSeconds;
    if(card.Id==nic&&seconds>0&&seconds<8){
     received=Math.Round(Math.Max(0,(stats.BytesReceived-prevRx)/seconds/125000d),2);
     sent=Math.Round(Math.Max(0,(stats.BytesSent-prevTx)/seconds/125000d),2);
    }
    prevRx=stats.BytesReceived;prevTx=stats.BytesSent;nic=card.Id;last=now;
   }else nic="";
  }catch{received=sent=-1;}

#endif
  if(history.Count>0&&(now-new DateTime(1970,1,1)).TotalSeconds-history.Last()[0]>8)history.Clear();
  history.Add(new[]{(int)(now-new DateTime(1970,1,1)).TotalSeconds,cpu,sensors.GpuUse,sensors.Cpu,sensors.Gpu});
  if(history.Count>61)history.RemoveAt(0);
  audio.CheckDevice();audio.Read();
  player.Poll();
  if(now>screens&&!changing){screens=now.AddSeconds(15);Level(-1);}
  if(now>refresh){refresh=now.AddMilliseconds(900);outputs=audio.List();}
 }
 async void Level(int val){
  if(changing)return;changing=true;
  try{brightness=await Task.Run(()=>val<0?Brightness.Get():Brightness.Set(val));}catch{brightness=-1;}finally{changing=false;}
 }
 public string State(string address){
  Tick();
  audio.Read();
  var m=new Memory();m.size=(uint)Marshal.SizeOf(m);GlobalMemoryStatusEx(ref m);
  if(art!=player.Art){
   art=player.Art;image="";
   if(art!=null)try{using(var ms=new MemoryStream()){art.Save(ms,System.Drawing.Imaging.ImageFormat.Jpeg);image=Convert.ToBase64String(ms.ToArray());}}catch{}
  }
  return json.Serialize(new{
   remote=address,cpu=cpu,gpu=sensors.GpuUse,ct=sensors.Cpu,gt=sensors.Gpu,
   cn=Hardware.Cpu,gn=Hardware.Gpu,ram=m.load,total=Math.Round(m.total/1073741824d,1),
   used=Math.Round((m.total-m.available)/1073741824d,1),down=received,up=sent,
   uptime=(long)(GetTickCount64()/1000),samples=history,light=brightness,pending=changing,
   volume=audio.Volume,muted=audio.Muted,device=audio.Name,
#if UNIFIED
   multi=audio.CopyCount,endpointLevels=true,outputs=outputs.Select(OutputDetails).ToArray(),
#else
   outputs=outputs.Select(o=>new {key=Key(o.Id),label=o.Name,active=o.Id==audio.Id}),
#endif
   title=player.Title,artist=String.IsNullOrEmpty(player.Artist)?player.Source:player.Artist,
   playing=player.Playing,play=player.CanPlay,prev=player.CanBack,next=player.CanNext,
   length=(int)player.Length,pos=(int)player.Position,seek=player.Seek,cover=image
  });
 }
 static string Key(string id){
  using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(id)),0,10).Replace("-","");
 }
 public void Pause(){if(player.Playing&&player.CanPlay)player.Act(0);}
#if UNIFIED
 object OutputDetails(Sound.Out o){
  var r=audio.CopyFor(o.Id);
  bool muted=false;int level=o.Id==audio.Id||r!=null?audio.OutputLevel(o.Id,out muted):-1;
  int initial=audio.StartLevel(outputs.FirstOrDefault(x=>x.Id==audio.Id),o);
  return new {key=Key(o.Id),label=o.Name,active=o.Id==audio.Id,eligible=audio.Eligible(o),copy=r!=null,
   level=level,muted=muted,initial=initial,gain=r==null?(initial>=0?initial:audio.Volume):level,delay=r==null?0:r.Delay,status=r==null?0:r.Status};
 }
 bool CopyCommand(string input){
  if(input=="stop"){audio.ClearCopies();return true;}
  var p=input.Split(':');int gain,delay;
  if(p.Length!=4||!int.TryParse(p[3],out delay))return false;
  var source=outputs.FirstOrDefault(o=>Key(o.Id)==p[0]);
  var target=outputs.FirstOrDefault(o=>Key(o.Id)==p[1]);
  if(source==null||target==null)return false;
  var current=audio.CopyFor(target.Id);
  if(p[2]=="join")gain=Sound.JoinCopy;
  else if(p[2]=="delay")gain=Sound.KeepLevel;
  else if(p[2]=="level"){
   if(current==null||delay<0||delay>100)return false;
   gain=delay;delay=current.Delay;
  }else if(!int.TryParse(p[2],out gain)||gain< -1)return false;
  return audio.SetCopy(source.Id,target.Id,gain,delay);
 }
#endif
 public bool Command(string arg){
  var parts=arg.Split('=');int n;
  if(parts.Length==1){
   if(arg=="mute"&&audio.Volume>=0){bool prev=audio.Muted;audio.Toggle();return prev!=audio.Muted;}
   if(arg=="play"&&player.CanPlay){player.Act(0);return true;}
   if(arg=="prev"&&player.CanBack){player.Act(-1);return true;}
   if(arg=="next"&&player.CanNext){player.Act(1);return true;}
   return false;
  }
  if(parts.Length!=2)return false;
#if UNIFIED
  if(parts[0]=="multi")return CopyCommand(parts[1]);
#endif
  if(parts[0]=="device"){
   var choice=outputs.FirstOrDefault(o=>Key(o.Id)==parts[1]);if(choice==null)return false;
   bool ok=audio.Switch(choice.Id);audio.Read();return ok;
  }
  if(!Int32.TryParse(parts[1],out n)||n<0||n>100)return false;
  if(parts[0]=="volume"&&audio.Volume>=0){audio.Set(n);return Math.Abs(audio.Volume-n)<=1;}
  if(parts[0]=="brightness"&&n>=1&&brightness>=0&&!changing){Level(n);return true;}
  if(parts[0]=="seek"&&player.Seek&&player.Length>0){player.Act(2,n/100d);return true;}
  return false;
 }
 public void Dispose(){disposed=true;
#if !UNIFIED
  audio.Dispose();player.Dispose();sensors.Dispose();
#endif
 }
}
}
