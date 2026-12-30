using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace PeripheralBattery {
// OpenRGB SDK v3. No scans, zone resizing, device saves, global input events or fan commands.
internal sealed class LedBus:IDisposable {
 readonly TcpClient socket=new TcpClient(AddressFamily.InterNetwork);
 readonly NetworkStream stream;
 readonly Stopwatch budget=Stopwatch.StartNew();
 internal LedBus(){
  try{
   var t=socket.ConnectAsync(IPAddress.Loopback,6742);
   if(!t.Wait(950)||!socket.Connected)throw new IOException();
   socket.NoDelay=true;
   socket.ReceiveTimeout=1800;socket.SendTimeout=1400;
   stream=socket.GetStream();
   int v=Scalar(Get(0,40,BitConverter.GetBytes(3)));
   if(v<3)throw new InvalidDataException();
   Send(0,50,Encoding.ASCII.GetBytes("Desktop Island\0"));
  }catch{socket.Close();throw;}
 }
 public void Dispose(){socket.Close();}
 static int Scalar(byte[] b){if(b.Length!=4)throw new InvalidDataException();return BitConverter.ToInt32(b,0);}
 void Send(int index,int type,byte[] data){
  if(budget.ElapsedMilliseconds>10500)throw new TimeoutException();
  using(var buf=new MemoryStream())using(var w=new BinaryWriter(buf)){
   w.Write(0x4247524f);w.Write(index);w.Write(type);w.Write(data.Length);w.Write(data);
   stream.Write(buf.GetBuffer(),0,(int)buf.Length);
  }
 }
 byte[] Take(int length){
  if(length<0||length>512*1024)throw new InvalidDataException();
  byte[] a=new byte[length];
  for(int n=0;n<length;){
   if(budget.ElapsedMilliseconds>11000)throw new TimeoutException();
   int r=stream.Read(a,n,length-n);if(r==0)throw new EndOfStreamException();n+=r;
  }
  return a;
 }
 byte[] Get(int index,int type,byte[] data){
  Send(index,type,data);
  byte[] h=Take(16);
  if(BitConverter.ToInt32(h,0)!=0x4247524f||BitConverter.ToInt32(h,4)!=index||BitConverter.ToInt32(h,8)!=type)throw new InvalidDataException();
  return Take(BitConverter.ToInt32(h,12));
 }
 internal sealed class Effect{
  internal string Name;internal byte[] Bytes;internal uint[] Colors;
 }
 internal sealed class Device{
  internal string Key,Name,Location;internal int Type,Index,Active;
  internal Effect[] Modes;internal string[] Zones;internal uint[] Colors;
  internal string Desired{get{return Type==2?"Direct":"Static";}}
  internal int Target{get{return Array.FindIndex(Modes,m=>m.Name==Desired);}}
  internal uint[] Current{
   get{
    if(Type==0&&Modes[Active].Name=="Static"&&Modes[Active].Colors.Length==1)return Enumerable.Repeat(Modes[Active].Colors[0],Colors.Length).ToArray();
    return Colors;
   }
  }
  internal bool SameDevice(Device b){
   return b!=null&&Index==b.Index&&Type==b.Type&&Name==b.Name&&Location==b.Location&&b.Colors.Length==Colors.Length&&b.Zones.SequenceEqual(Zones);
  }
 }
 static int Count(BinaryReader r,int max){int n=r.ReadUInt16();if(n>max)throw new InvalidDataException();return n;}
 static string Text(BinaryReader r){
  int n=Count(r,8192);if(n==0)return "";
  var a=r.ReadBytes(n);if(a.Length!=n||a[n-1]!=0)throw new InvalidDataException();
  return Encoding.UTF8.GetString(a,0,n-1);
 }
 static uint[] Colors(BinaryReader r){
  var c=new uint[Count(r,4096)];for(int i=0;i<c.Length;i++)c[i]=r.ReadUInt32()&0xffffff;
  return c;
 }
 internal static Device Parse(byte[] data,int index){
  using(var ms=new MemoryStream(data))using(var r=new BinaryReader(ms)){
   if(r.ReadInt32()!=data.Length)throw new InvalidDataException();
   int kind=r.ReadInt32();string name=Text(r);
   if(!(kind==1&&name=="ENE DRAM"||kind==0&&name=="B850 AORUS ELITE WIFI7 ICE"||kind==2&&name=="Gigabyte GeForce RTX 4070 SUPER Eagle OC"))return null;
   Text(r);Text(r);Text(r);Text(r);
   var d=new Device{Index=index,Type=kind,Name=name,Location=Text(r)};
   d.Modes=new Effect[Count(r,128)];d.Active=r.ReadInt32();
   if(d.Active<0||d.Active>=d.Modes.Length)throw new InvalidDataException();
   for(int i=0;i<d.Modes.Length;i++){
    long start=ms.Position;
    var effect=new Effect{Name=Text(r)};
    ms.Position+=48;effect.Colors=Colors(r);
    effect.Bytes=new byte[ms.Position-start];
    Array.Copy(data,start,effect.Bytes,0,ms.Position-start);d.Modes[i]=effect;
   }
   d.Zones=new string[Count(r,128)];
   int num=0;
   for(int j=0;j<d.Zones.Length;j++){
    d.Zones[j]=Text(r);ms.Position+=12;num+=r.ReadInt32();
    int matrix=Count(r,65535);ms.Position+=matrix;
   }
   int nled=Count(r,4096);
   for(int i=0;i<nled;i++){Text(r);r.ReadUInt32();}
   d.Colors=Colors(r);
   if(ms.Position!=ms.Length||nled!=d.Colors.Length||num!=nled||num<1||d.Target<0)throw new InvalidDataException();
   if(kind==0&&(d.Modes[d.Target].Colors.Length!=1||!d.Zones.SequenceEqual(new[]{"ARGB_V2_1","ARGB_V2_2","ARGB_V2_3","Chipset Accent","LED_C"})))throw new InvalidDataException();
   if(kind==1&&(d.Zones.Length!=1||d.Zones[0]!="DRAM"||nled!=8))throw new InvalidDataException();
   if(kind==2&&(d.Zones.Length!=5||nled!=5))throw new InvalidDataException();
   return d;
  }
 }
 Device At(int i){return Parse(Get(i,1,BitConverter.GetBytes(3)),i);}
 internal List<Device> Inventory(){
  int n=Scalar(Get(0,0,new byte[0]));
  if(n<0||n>48)throw new InvalidDataException();
  var list=new List<Device>();
  for(int i=0;i<n;i++){var d=At(i);if(d!=null)list.Add(d);}
  var ram=list.Where(d=>d.Type==1).OrderBy(d=>d.Location,StringComparer.Ordinal).ToArray();
  if(ram.Length>2||list.Count(d=>d.Type==0)>1||list.Count(d=>d.Type==2)>1)throw new InvalidDataException();
  foreach(var d in list)d.Key=d.Type==0?"board":d.Type==2?"gpu":("ram"+Array.IndexOf(ram,d));
  return list;
 }
 internal void Apply(Device d,uint[] colors){
  var fresh=At(d.Index);
  if(!d.SameDevice(fresh)||colors==null||colors.Length!=fresh.Colors.Length||colors.Any(c=>c>0xffffff))throw new InvalidDataException();
  int mode=fresh.Target;
  var effect=(byte[])fresh.Modes[mode].Bytes.Clone();
  if(d.Type==0){
   if(colors.Any(c=>c!=colors[0]))throw new InvalidDataException();
   Array.Copy(BitConverter.GetBytes(colors[0]),0,effect,effect.Length-4,4);
  }
  // Update the controller's static-mode palette before refreshing its individual LED values.
  if(d.Type==0||fresh.Active!=mode){
   using(var b=new MemoryStream())using(var w=new BinaryWriter(b)){
    w.Write(effect.Length+8);w.Write(mode);w.Write(effect);Send(d.Index,1101,b.ToArray());
   }
  }
  using(var b=new MemoryStream())using(var w=new BinaryWriter(b)){
   w.Write(6+colors.Length*4);w.Write((ushort)colors.Length);
   foreach(uint c in colors)w.Write(c);Send(d.Index,1050,b.ToArray());
  }
 }
 internal bool Confirm(Device d,uint[] wanted){
  var v=At(d.Index);
  return d.SameDevice(v)&&v.Active==v.Target&&v.Current.SequenceEqual(wanted)&&v.Colors.SequenceEqual(wanted);
 }
}
internal static class CaseLights {
 internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"GIGABYTE\Control Center");
 internal static readonly string FileName=Path.Combine(Root,"usdata2.xml");
 internal sealed class Setting{
  internal readonly int Mode,Brightness,Speed;
  internal readonly string Color;
  internal bool Off{get{return Mode==8;}}
  internal Setting(int m,string rgb,int b,int s){Mode=m;Color=rgb;Brightness=b;Speed=s;}
  internal bool Same(Setting b){return b!=null&&b.Mode==Mode&&b.Color==Color&&b.Brightness==Brightness&&b.Speed==Speed;}
 }
 internal static Setting Parse(Stream data){
  var xml=new XmlDocument{XmlResolver=null};
  using(var reader=XmlReader.Create(data,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536}))xml.Load(reader);
  var nodes=xml.SelectNodes("/html/sync_setting/param");
  if(nodes==null||nodes.Count!=1)return null;
  var a=nodes[0].Attributes;
  int m,b,s;string c=a["color"].Value.ToUpperInvariant();
  if(!System.Text.RegularExpressions.Regex.IsMatch(c,@"\A00[A-F0-9]{6}\z")||!int.TryParse(a["mode"].Value,out m)||!int.TryParse(a["bri"].Value,out b)||!int.TryParse(a["sp"].Value,out s)||m<0||m>255||b<0||b>255||s<0||s>255)return null;
  return new Setting(m,c.Substring(2),b,s);
 }
 internal static Setting Read(){
  try{using(var file=new FileStream(FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))return Parse(file);}catch{return null;}
 }
 static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PCDashboard");
 static readonly string StateFile=Path.Combine(Folder,"case-lighting.json");
 internal const string OnCommand="Подсветка · Включить",OffCommand="Подсветка · Выключить";
 internal sealed class Saved {
  public string revision{get;set;}
  public string color{get;set;}
  public int brightness{get;set;}
  public bool dark{get;set;}
  public Dictionary<string,uint[]> palettes{get;set;}
 }
 static string Revision(){return File.GetLastWriteTimeUtc(FileName).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);}
 static Saved Load(){
  if(!File.Exists(StateFile))return null;
  if(new FileInfo(StateFile).Length>32768)throw new IOException();
  return new JavaScriptSerializer{MaxJsonLength=32768,RecursionLimit=10}.Deserialize<Saved>(File.ReadAllText(StateFile));
 }
 static void Save(Saved s){
  Directory.CreateDirectory(Folder);
  if((File.GetAttributes(Folder)&FileAttributes.ReparsePoint)!=0)throw new IOException();
  string tmp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
  try{
   using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   using(var w=new StreamWriter(f,new UTF8Encoding(false)))w.Write(new JavaScriptSerializer().Serialize(s));
   if(File.Exists(StateFile)){
    if((File.GetAttributes(StateFile)&FileAttributes.ReparsePoint)!=0)throw new IOException();
    File.Replace(tmp,StateFile,null);
   }else File.Move(tmp,StateFile);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 internal static uint Pack(string hex,int b){
  int value=Convert.ToInt32(hex,16);int brightness=Math.Max(0,Math.Min(10,b));
  int red=((value>>16)&255)*brightness/10,green=((value>>8)&255)*brightness/10,blue=(value&255)*brightness/10;
  return (uint)(red|(green<<8)|(blue<<16));
 }
 static bool Matches(Saved s,Setting a){
  return s!=null&&a!=null&&s.color==a.Color&&s.brightness==a.Brightness&&s.revision==Revision()&&s.palettes!=null;
 }
 static bool IsUniformStatic(LedBus.Device d){
  string name=d.Modes[d.Active].Name;
  return (name=="Direct"||name=="Static")&&(d.Type!=0||d.Current.All(v=>v==d.Current[0]));
 }
 // When OpenRGB starts before GCC it may retain this exact initial ENE and Gigabyte
 // snapshot even after RGB Fusion has set the static preset. Ignore only that signature.
 internal static bool BootPalette(List<LedBus.Device> list){
  if(list.Count!=4||list.Count(d=>d.Type==1)!=2||list.Count(d=>d.Type==2)!=1||list.Count(d=>d.Type==0)!=1)return false;
  uint[] start={255,16711680,255,255,255,255,255,255};
  return list.All(d=>d.Type==1?
    d.Modes[d.Active].Name=="Rainbow"&&d.Current.SequenceEqual(start):
    d.Modes[d.Active].Name=="Direct"&&d.Current.All(v=>v==0));
 }
 internal static Saved Plan(List<LedBus.Device> list,Setting a,Saved old,bool dark){
  if(a==null||a.Mode!=0||a.Brightness<1||a.Brightness>10||Pack(a.Color,a.Brightness)==0)throw new InvalidOperationException("preset");
  if(list.Count!=4&&(dark||list.Count==0||!Matches(old,a)||!old.dark))throw new InvalidOperationException("missing");
  var s=new Saved{color=a.Color,brightness=a.Brightness,dark=dark,revision=Revision(),palettes=new Dictionary<string,uint[]>()};
  bool startup=BootPalette(list);
  foreach(var d in list){
   if(!IsUniformStatic(d)&&!startup)throw new InvalidOperationException("effect");
   uint[] saved=null;
   if(Matches(old,a)&&old.dark)old.palettes.TryGetValue(d.Key,out saved);
   if(saved==null||saved.Length!=d.Colors.Length||saved.All(x=>x==0)||saved.Any(x=>x>0xffffff)||(d.Type==0&&saved.Any(x=>x!=saved[0]))){
    // Gigabyte SDK starts with black buffers even while RGB Fusion is lit.
    // Use the synchronized preset as authority. ENE can report its actual quantized color.
    bool hasColor=d.Current.Any(x=>x!=0);
    bool reuse=hasColor&&!startup&&(d.Type==1||Matches(old,a)&&!old.dark);
    saved=reuse?(uint[])d.Current.Clone():Enumerable.Repeat(Pack(a.Color,a.Brightness),d.Colors.Length).ToArray();
   }
   s.palettes[d.Key]=saved;
  }
  return s;
 }
 static int busy;
 static long failureUntil;
 static volatile string error="";
 static volatile string detail="";
 internal static string Explanation{get{return Error.Length==0?"":detail;}}
 static int status=-1;
 static long stamp;
 internal static bool Busy{get{return Interlocked.CompareExchange(ref busy,0,0)!=0;}}
 internal static string Error{get{return DateTime.UtcNow.Ticks<Interlocked.Read(ref failureUntil)?error:"";}}
 internal static bool IsOff{
  get{
   if(!Busy&&DateTime.UtcNow.Ticks>=Interlocked.Read(ref stamp)){
    Interlocked.Exchange(ref stamp,DateTime.UtcNow.AddSeconds(2).Ticks);
    try{
     var a=Read();var old=Load();
     Interlocked.Exchange(ref status,a!=null&&(a.Off||Matches(old,a)&&old.dark)?1:0);
    }catch{}
   }
   return Interlocked.CompareExchange(ref status,0,0)==1;
  }
 }
 static void Set(LedBus bus,List<LedBus.Device> all,Saved plan){
  var wanted=all.ToDictionary(d=>d.Key,d=>plan.dark?new uint[d.Colors.Length]:plan.palettes[d.Key]);
  foreach(var d in all)bus.Apply(d,wanted[d.Key]);
  for(int tries=0;tries<4;tries++){
   Thread.Sleep(150);
   if(all.All(d=>bus.Confirm(d,wanted[d.Key])))return;
  }
  throw new IOException("confirmation");
 }
 internal static void Switch(bool on){
  var before=Read();var old=Load();
  using(var bus=new LedBus()){
   var list=bus.Inventory();
   var plan=Plan(list,before,old,!on);
   if(!before.Same(Read()))throw new InvalidOperationException("changed");
   var pending=new Saved{dark=true,brightness=plan.brightness,color=plan.color,revision=plan.revision,palettes=plan.palettes};
   if(list.Count==4)Save(pending);
   try{
    Set(bus,list,plan);
    if(list.Count!=4)throw new InvalidOperationException("missing");
    if(!before.Same(Read()))throw new InvalidOperationException("changed");
    if(on)Save(plan);
    Interlocked.Exchange(ref status,on?0:1);
   }catch{
    // Do not strand a partially switched system. Keep the saved colours for a retry.
    if(!on&&before.Same(Read()))try{
     using(var rescue=new LedBus()){
      plan.dark=false;
      var found=rescue.Inventory();
      Set(rescue,found,plan);
      if(found.Count!=4)throw new InvalidOperationException("missing");
      Save(plan);Interlocked.Exchange(ref status,0);
     }
    }catch{}
    throw;
   }
  }
 }
 internal static bool ReadDark(){
  if(Busy)throw new IOException("lighting busy");
  var a=Read();
  if(a==null)throw new IOException("GCC unavailable");
  if(a.Off)return true;
  if(a.Mode!=0||a.Brightness<1)throw new IOException("static RGB required");
  var old=Load();
  return Matches(old,a)&&old.dark;
 }
 internal static void ForNight(bool dark){
  if(ReadDark()==dark)return;
  if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new IOException("lighting busy");
  try{error="";Switch(!dark);}
  finally{Interlocked.Exchange(ref stamp,0);Interlocked.Exchange(ref busy,0);}
  if(ReadDark()!=dark)throw new IOException("lighting verification");
 }
 internal static bool Request(bool on){
  if(QuietScene.Shared.Busy)return false;
  if(Interlocked.CompareExchange(ref busy,1,0)!=0)return false;
  error="";
  Task.Run(()=>{
   try{Switch(on);}
   catch(Exception ex){
    bool preset=ex.Message=="preset"||ex.Message=="effect";
    error=ex.Message=="missing"?"Не все в сети":preset?"Статичный · GCC":ex.Message=="changed"?"Свет изменён":"Нет связи RGB";
    detail=ex.Message=="missing"?"В OpenRGB должны быть плата, GPU и 2 модуля памяти":preset?"Выбери «Статичный» в RGB Fusion и повтори":ex.Message=="changed"?"Профиль изменился. Повтори команду.":"Проверь службу OpenRGB и повтори команду";
    Interlocked.Exchange(ref failureUntil,DateTime.UtcNow.AddSeconds(12).Ticks);
   }finally{Interlocked.Exchange(ref stamp,0);Interlocked.Exchange(ref busy,0);}
  });
  return true;
 }
 internal static string[] Actions(string[] apps){
  if(!File.Exists(FileName))return apps;
  bool off=IsOff;
  return apps.Take(4).Concat(new[]{OnCommand,OffCommand}.Select((name,i)=>(Busy?"… ":Error!=""?"! ":off==(i==1)?"✓ ":"")+name)).Concat(apps.Skip(4)).ToArray();
 }
 internal static bool? Decode(string arg){
  if(arg==null)return null;
  foreach(string prefix in new[]{"","✓ ","… ","! "}){
   if(arg==prefix+OnCommand)return true;
   if(arg==prefix+OffCommand)return false;
  }
  return null;
 }
}
}
