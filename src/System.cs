using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Drawing;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
namespace PeripheralBattery {
internal sealed partial class Sound : IDisposable {
 [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class EnumDevices {}
 [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Devices { void EnumEndpoints(int flow,int mask,out DeviceList collection); void GetDefaultAudioEndpoint(int flow,int role,out Device dev);void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id,out Device dev); }
 [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Device { void Activate(ref Guid iid,uint ctx,IntPtr ptr,[MarshalAs(UnmanagedType.IUnknown)] out object value); void OpenStore(); void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id); }
 [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Endpoint {void Register();void Unregister();void ChannelCount();void SetDb();void SetVolume(float v,ref Guid context);void GetDb();void GetVolume(out float v);void SetCD();void SetCS();void GetCD();void GetCS();void SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,ref Guid context);void GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);}

 [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface DeviceList{void Count(out int count);void Item(int i,out Device d);}
 [ComImport,Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyClass {}
 [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Policy{void A();void B();void C();void D();void E();void F();void G();void H();void I();void J();
 void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)]string id,int role);}
 public class Out {public string Name,Id; public int Priority;}
 public Out[] List(){
  var outputs=new System.Collections.Generic.List<Out>(); DeviceList list=null;
  try{
   if(devices==null)devices=(Devices)new EnumDevices();
   devices.EnumEndpoints(0,1,out list);int count;list.Count(out count);
   for(int i=0;i<count;i++){
    Device d=null;
    try{list.Item(i,out d);string id; d.GetId(out id);string path=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\"+id.Substring(id.LastIndexOf('{'))+@"\Properties";
     string full=Convert.ToString(Registry.GetValue(path,"{a45c254e-df1c-4efd-8020-67d146a850e0},14",""));
     string label=Convert.ToString(Registry.GetValue(path,"{b3f8fa53-0004-438e-9003-51a46e139bfc},6",""));
     if(String.IsNullOrEmpty(full))full=label;
     int rank=full.Contains("Hands-Free")?5:(full.Contains("Galaxy Buds")||label.StartsWith("Redmi Buds",StringComparison.OrdinalIgnoreCase)||label.Equals("MAJOR IV",StringComparison.OrdinalIgnoreCase))?0:full.Contains("MCHOSE")?1:full.Contains("NVIDIA")?2:full.Contains("Voicemeeter")?8:4;
     if(rank==0||rank==1)full=label;
     string shortName=Convert.ToString(Registry.GetValue(path,"{a45c254e-df1c-4efd-8020-67d146a850e0},2",""));
     if(rank==2)full=(shortName==""?"NVIDIA":shortName)+L.T("  ·  Монитор","  ·  Display");
     if(rank==8&&shortName!="")full=shortName;
     outputs.Add(new Out{Id=id,Name=full,Priority=rank});
    }finally{if(d!=null)Marshal.ReleaseComObject(d);}
   }
  }catch{}finally{if(list!=null)Marshal.ReleaseComObject(list);}
  return outputs.OrderBy(x=>x.Priority).ThenBy(x=>x.Name).ToArray();
 }
 public bool SameRoles(){
  if(String.IsNullOrEmpty(Id))return false;
  for(int role=0;role<3;role++){
   Device d=null;
   try{devices.GetDefaultAudioEndpoint(0,role,out d);string current;d.GetId(out current);if(current!=Id)return false;}
   catch{return false;}finally{if(d!=null)Marshal.ReleaseComObject(d);}
  }
  return true;
 }
 public bool Switch(string id){
  if(!List().Any(x=>x.Id==id))return false;
  Policy policy=null;
  try{
   policy=(Policy)new PolicyClass();
   for(int i=0;i<3;i++)policy.SetDefaultEndpoint(id,i);
   CheckDevice();Read();return Id==id;
  }catch{return false;}finally{if(policy!=null)Marshal.ReleaseComObject(policy);}
 }
 Devices devices; Endpoint endpoint;
 public string Name=L.T("Аудиовыход","Audio output"),Id=""; public int Volume=-1; public bool Muted;
 public void CheckDevice(){
  Device device=null;
  try {
   if(devices==null)devices=(Devices)new EnumDevices();
   devices.GetDefaultAudioEndpoint(0,1,out device);
   string id;device.GetId(out id); if(Id==id && endpoint!=null)return;if(Id!=id)ClearCopies();
   Guid key=typeof(Endpoint).GUID; object value; device.Activate(ref key,23,IntPtr.Zero,out value);
   if(endpoint!=null)Marshal.ReleaseComObject(endpoint);
   endpoint=(Endpoint)value; Id=id;
   string path=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\"+id.Substring(id.LastIndexOf('{'))+@"\Properties";
   Name=(string)Registry.GetValue(path,"{b3f8fa53-0004-438e-9003-51a46e139bfc},6","")??"";
   if(Name=="")Name=(string)Registry.GetValue(path,"{a45c254e-df1c-4efd-8020-67d146a850e0},14",L.T("Аудиовыход","Audio output"));
   Name=Name.Replace("( Stereo )","").Trim();
  } catch { Id=""; Volume=-1; Name=L.T("Нет аудиовыхода","No audio output"); }
  finally { if(device!=null)Marshal.ReleaseComObject(device); }
 }
 public void Read(){if(Id=="")return;try{float v;endpoint.GetVolume(out v);endpoint.GetMute(out Muted);Volume=(int)Math.Round(v*100);}catch{Id="";Volume=-1;}}
 public bool RestoreVolume(string key,int previous){
  if(previous<0)return true;
  Device d=null;Endpoint e=null;
  try{
   if(devices==null)devices=(Devices)new EnumDevices();
   devices.GetDevice(key,out d);Guid iid=typeof(Endpoint).GUID; object v;d.Activate(ref iid,23,IntPtr.Zero,out v);
   e=(Endpoint)v;Guid context=Guid.Empty;e.SetVolume(previous/100f,ref context);float level;e.GetVolume(out level);
   Read();return Math.Abs(level*100-previous)<1.1;
  }catch{return false;}finally{if(e!=null)Marshal.ReleaseComObject(e);if(d!=null)Marshal.ReleaseComObject(d);}
 }
 public void Set(int n){if(Volume<0 || Id=="")return;try{ Guid g=Guid.Empty;endpoint.SetVolume(Math.Max(0,Math.Min(100,n))/100f,ref g);Read(); }catch{}}
 public void Toggle(){if(Volume<0 || Id=="")return;try{Guid g=Guid.Empty;endpoint.SetMute(!Muted,ref g);Read();}catch{}}
 public void Dispose(){ClearCopies();if(endpoint!=null)Marshal.ReleaseComObject(endpoint);if(devices!=null)Marshal.ReleaseComObject(devices);}
}
internal sealed class Player:IDisposable {
 internal static async Task<T> Wait<T>(Windows.Foundation.IAsyncOperation<T> operation){
  int checks=0;
  while(operation.Status==Windows.Foundation.AsyncStatus.Started){
   if(++checks>150){operation.Cancel();throw new TimeoutException();}
   await Task.Delay(32);
  }
  return operation.GetResults();
 }
 Manager manager; Session session; bool busy,dead; volatile bool dirty=true; DateTime lastMeta; DateTime retry;
 public string Title="", Artist="",Source=""; public bool Playing,CanPlay,CanNext,CanBack,Seek; public double Position,Length;
 public Bitmap Art; public bool Ready { get {return manager!=null;} }
 public event Action<bool> Change;
 void OnChanged(Session s, MediaPropertiesChangedEventArgs args){dirty=true;}
 static string App(string a){
  if(String.IsNullOrEmpty(a))return L.T("Медиа","Media");
  foreach(string n in new[]{"Spotify","Opera","Chrome","Firefox","Edge","Yandex","Telegram","VLC","Music","Discord"})if(a.IndexOf(n,StringComparison.OrdinalIgnoreCase)>=0)return n;
  return L.T("Медиа","Media");
 }
 void Clear(){if(Art!=null)Art.Dispose();Art=null;Title=Artist=Source="";Playing=CanPlay=CanNext=CanBack=Seek=false;Position=Length=0;}
 void Select(Session s){if(session!=null)try{session.MediaPropertiesChanged-=OnChanged;}catch{} session=s;dirty=true;Clear();if(s!=null)session.MediaPropertiesChanged+=OnChanged;}
 static async Task<Bitmap> ImageOf(IRandomAccessStreamReference thumb){
  if(thumb==null)return null;
  try {
   using(var stream=await Wait(thumb.OpenReadAsync())){
    if(stream.Size==0 || stream.Size>6000000)return null;
    using(var reader=new DataReader(stream)){
     uint n=await Wait(reader.LoadAsync((uint)stream.Size));byte[] bytes=new byte[n];reader.ReadBytes(bytes);
     return await Task.Run(()=>{using(var m=new MemoryStream(bytes))using(var img=Image.FromStream(m))return new Bitmap(img,128,128);});
    }
   }
  }catch{return null;}
 }
 public async void Poll(){
  if(busy||dead||retry>DateTime.UtcNow)return;busy=true;
  try{
   if(manager==null)manager=await Wait(Manager.RequestAsync());
   var s=manager.GetCurrentSession();if(dead)return;
   bool switched=!Object.ReferenceEquals(session,s);
   if(switched&&session!=null&&s!=null&&session.SourceAppUserModelId==s.SourceAppUserModelId&&DateTime.UtcNow-lastMeta<TimeSpan.FromSeconds(5)){s=session;switched=false;}
   if(switched){if(session!=null&&s!=null&&session.SourceAppUserModelId==s.SourceAppUserModelId){session.MediaPropertiesChanged-=OnChanged;session=s;session.MediaPropertiesChanged+=OnChanged;dirty=true;switched=false;}else Select(s);}
   if(s==null){if(switched&&Change!=null)Change(false);return;}
   var info=s.GetPlaybackInfo();var controls=info.Controls;
   bool play=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
   bool toggled=Playing!=play;Playing=play;
   CanPlay=controls.IsPlayPauseToggleEnabled||controls.IsPlayEnabled||controls.IsPauseEnabled;
   CanNext=controls.IsNextEnabled;CanBack=controls.IsPreviousEnabled;Seek=controls.IsPlaybackPositionEnabled;
   var t=s.GetTimelineProperties();
   Length=t.EndTime.TotalSeconds;
   Position=t.Position.TotalSeconds;
   if(play && Length>0 && t.LastUpdatedTime.Year>2010)Position+=Math.Max(0,(DateTimeOffset.UtcNow-t.LastUpdatedTime).TotalSeconds)*(info.PlaybackRate??1);
   Position=Math.Max(0,Math.Min(Position,Length));
   bool changed=false;
   if(dirty||switched||toggled||DateTime.UtcNow-lastMeta>TimeSpan.FromSeconds(15)){
    lastMeta=DateTime.UtcNow;
    dirty=false;
    var prop=await Wait(s.TryGetMediaPropertiesAsync());
    if(dead)return;
    string title=(prop.Title??"").Trim(), artist=(prop.Artist??"").Trim();
    changed=title!=Title||artist!=Artist;
    Title=title; Artist=artist;Source=App(s.SourceAppUserModelId);
    if(changed||Art==null){
     if(Art!=null)Art.Dispose();Art=null;
     var art=await ImageOf(prop.Thumbnail); if(dead){if(art!=null)art.Dispose();return;} Art=art;
    }
   }
   if(Change!=null)Change(Playing&&(changed||toggled));
  }catch{dirty=true;retry=DateTime.UtcNow.AddSeconds(4);if(manager!=null){Select(null);manager=null;if(!dead&&Change!=null)Change(false);}}
  finally{busy=false;}
 }
 public async void Act(int op,double pos=0){
  try{var s=session;if(s==null)return;
   if(op==0&&CanPlay){if(s.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled)await Wait(s.TryTogglePlayPauseAsync());else if(Playing)await Wait(s.TryPauseAsync());else await Wait(s.TryPlayAsync());}
   if(op==1&&CanNext)await Wait(s.TrySkipNextAsync());
   if(op==-1&&CanBack)await Wait(s.TrySkipPreviousAsync());
   if(op==2&&Seek&&Length>0)await Wait(s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(Length*pos).Ticks));
   dirty=true;Poll();
  }catch{}
 }
 public void Dispose(){dead=true;Select(null);}
}
}
