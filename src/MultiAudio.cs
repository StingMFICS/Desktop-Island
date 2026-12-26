using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace PeripheralBattery {
internal sealed partial class Sound {
 // Only explicit render-to-render routes, in memory, scoped to this source and this session.
 readonly Dictionary<string,CopyRoute> copies=new Dictionary<string,CopyRoute>();
 internal int CopyCount {get{return copies.Count;}}
 internal CopyRoute CopyFor(string id){CopyRoute r;copies.TryGetValue(id,out r);return r;}
 internal bool Eligible(Out o){return o!=null && o.Priority!=8 && o.Priority!=5;}
 internal void ClearCopies(){
  foreach(var r in copies.Values)r.Stop();
  copies.Clear();
 }
 internal void CheckCopies(){
  if(copies.Count==0)return;
  CheckDevice();
  if(copies.Values.Any(r=>r.Source!=Id))ClearCopies();
 }
 // Windows owns the level of each endpoint. Joining once never links subsequent changes.
 internal const int JoinCopy=-2,KeepLevel=-3;
 internal int OutputLevel(string id,out bool muted){
  muted=false;
  if(id==Id){Read();muted=Muted;return Volume;}
  Device d=null;Endpoint e=null;
  try{
   if(devices==null)devices=(Devices)new EnumDevices();
   devices.GetDevice(id,out d);Guid iid=typeof(Endpoint).GUID; object value;
   d.Activate(ref iid,23,IntPtr.Zero,out value);e=(Endpoint)value;
   float level;e.GetVolume(out level);e.GetMute(out muted);
   return (int)Math.Round(level*100);
  }catch{return -1;}
  finally{if(e!=null)Marshal.ReleaseComObject(e);if(d!=null)Marshal.ReleaseComObject(d);}
 }
 internal int StartLevel(Out main,Out target){
  if(main==null||target==null)return -1;
  if(copies.Count>0)return Volume;
#if UNIFIED
  return main.Priority<=1&&target.Priority<=1?Config.HeadphoneStart:-1;
#else
  return -1;
#endif
 }
 internal bool SetCopy(string source,string target,int volume,int delay){
  if(String.IsNullOrEmpty(target)||String.IsNullOrEmpty(source)||target==source)return false;
  if(volume==-1){
   var removed=CopyFor(target);
   if(removed==null||removed.Source!=source)return false;
   removed.Stop();copies.Remove(target);return true;
  }
  if(volume<KeepLevel||volume>100||delay<0||delay>400)return false;
  CheckDevice();
  if(source!=Id)return false;
  var old=CopyFor(target);
  if(old!=null){
   if(old.Source!=source||volume==JoinCopy)return false;
   if(volume!=KeepLevel&&!RestoreVolume(target,volume))return false;
   old.Delay=delay;return true;
  }
  if(volume==KeepLevel||copies.Count>=4)return false;
  Out[] all=List();
  var main=all.FirstOrDefault(o=>o.Id==source);var extra=all.FirstOrDefault(o=>o.Id==target);
  if(!Eligible(main)||!Eligible(extra))return false;
  bool muted;
  int original=OutputLevel(target,out muted);
  Read();
  if(Volume<0||original<0||Id!=source)return false;
  int start=StartLevel(main,extra);
  if(start<0)start=Math.Min(Volume,original);
  var route=new CopyRoute(source,target,delay);
  int previous=Volume;
  try{
   if(start!=original&&!RestoreVolume(target,start))throw new InvalidOperationException();
   if(previous!=start&&!RestoreVolume(source,start))throw new InvalidOperationException();
   copies.Add(target,route);route.Start();return true;
  }catch{
   copies.Remove(target);
   if(previous!=start)RestoreVolume(source,previous);
   if(start!=original)RestoreVolume(target,original);
   return false;
  }
 }

 [ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface AudioClient {
  void Initialize(int share,uint flags,long duration,long periodicity,IntPtr format,ref Guid session);
  void BufferSize(out uint frames);void Latency(out long time);void Padding(out uint frames);
  void Supported();void MixFormat(out IntPtr format);void Period();
  void Start();void Stop();void Reset();void EventHandle();
  void Service(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object service);
 }
 [ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface LoopCapture {
  void Read(out IntPtr buffer,out uint count,out uint flags,IntPtr position,IntPtr ticks);
  void Done(uint frames);void Available(out uint n);
 }
 [ComImport,Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface LoopRender {
  void Write(uint frames,out IntPtr buffer);void Done(uint frames,uint flags);
 }
 internal sealed class CopyRoute {
  internal readonly string Source,Target;
  internal volatile int Delay,Status,Error;
  internal long Frames,NonSilent;
  internal volatile float Peak;
  volatile bool stopped;
  readonly Thread thread;
  internal CopyRoute(string source,string target,int delay){
   Source=source;Target=target;Delay=delay;
   thread=new Thread(Run){Name="Multi Audio",IsBackground=true};
   thread.SetApartmentState(ApartmentState.MTA);
  }
  internal void Start(){thread.Start();}
  internal void Stop(){stopped=true;thread.Join(150);}
  void Run(){
   while(!stopped){
    try{Stream();}
    catch(Exception ex){Error=ex.HResult;Status=-1;Peak=0;}
    if(!stopped)for(int n=0;n<30&&!stopped;n++)Thread.Sleep(100);
   }
   Status=0;
  }
  static AudioClient Client(Device d){
   Guid id=typeof(AudioClient).GUID;object obj;d.Activate(ref id,23,IntPtr.Zero,out obj);
   return (AudioClient)obj;
  }
  static T Service<T>(AudioClient client){
   Guid id=typeof(T).GUID;object obj;client.Service(ref id,out obj);return (T)obj;
  }
  static void Release(object obj){if(obj!=null)Marshal.ReleaseComObject(obj);}
  // Each pair uses its own clock and bounded stereo FIFO. Windows handles sample rate conversion.
  void Stream(){
   Devices enumerator=null; Device from=null,to=null;AudioClient input=null,output=null;
   LoopCapture capture=null;LoopRender render=null;Endpoint level=null;
   IntPtr format=IntPtr.Zero,stereo=IntPtr.Zero;
   try{
    enumerator=(Devices)new EnumDevices();
    enumerator.GetDevice(Source,out from);enumerator.GetDevice(Target,out to);
    input=Client(from);output=Client(to);
    Guid id=typeof(Endpoint).GUID;object v;from.Activate(ref id,23,IntPtr.Zero,out v);level=(Endpoint)v;
    input.MixFormat(out format);
    int tag=(ushort)Marshal.ReadInt16(format,0),channels=Marshal.ReadInt16(format,2),rate=Marshal.ReadInt32(format,4);
    if(tag==65534)tag=Marshal.ReadInt32(format,24);
    if(tag!=3||Marshal.ReadInt16(format,14)!=32||channels<1||channels>32||rate<8000||rate>384000)
     throw new NotSupportedException("Unsupported mixer format");
    Guid session=Guid.Empty;
    input.Initialize(0,0x20000,800000,0,format,ref session);
    stereo=Marshal.AllocCoTaskMem(18);
    Marshal.WriteInt16(stereo,0,3);Marshal.WriteInt16(stereo,2,2);
    Marshal.WriteInt32(stereo,4,rate);Marshal.WriteInt32(stereo,8,8*rate);
    Marshal.WriteInt16(stereo,12,8);Marshal.WriteInt16(stereo,14,32);Marshal.WriteInt16(stereo,16,0);
    output.Initialize(0,0x88000000,800000,0,stereo,ref session);
    uint size,capacity;input.BufferSize(out size);output.BufferSize(out capacity);
    capture=Service<LoopCapture>(input);render=Service<LoopRender>(output);
    var raw=new float[size*channels];var block=new float[capacity*2];var fifo=new float[rate*2];
    int head=0,count=0,pre=rate/50,lastDelay=Delay,lastCheck=Environment.TickCount;
    int lastPacket=Environment.TickCount;
    bool primed=false,muted;level.GetMute(out muted);
    float gain=0;
    input.Start();output.Start();Error=0;Status=1;
    while(!stopped){
     int now=Environment.TickCount;
     if(unchecked(now-lastCheck)>=60){level.GetMute(out muted);lastCheck=now;}
     int delay=Delay;
     if(delay!=lastDelay||muted){count=0;primed=false;lastDelay=delay;}
     int hold=delay*rate/1000;
     uint pending;
     while(!stopped){
      capture.Available(out pending);if(pending==0)break;
      IntPtr ptr;uint frames,flags;
      capture.Read(out ptr,out frames,out flags,IntPtr.Zero,IntPtr.Zero);
      if(frames==0)break;
      try{
       if(muted)continue;
       lastPacket=now;
       if((flags&2)==0)Marshal.Copy(ptr,raw,0,(int)frames*channels);
       else Array.Clear(raw,0,(int)frames*channels);
       for(int n=0;n<frames;n++){
        int offset=n*channels,at=((head+count)%rate)*2;
        float left=raw[offset],right=raw[offset+(channels==1?0:1)];
        if(channels>2){
         float center=raw[offset+2]*.7071f;
         left+=center;right+=center;
         for(int c=4;c<channels;c++)if((c&1)==0)left+=raw[offset+c]*.5f;else right+=raw[offset+c]*.5f;
        }
        fifo[at]=left;fifo[at+1]=right;
        if(count<rate)count++;else head=(head+1)%rate;
       }
      }finally{capture.Done(frames);}
     }
     uint pad;output.Padding(out pad);
     // Keep a small reserve against jitter. Drain any delayed tail after playback stops.
     if(!primed && count>=hold+pre)primed=true;
     if(!primed && count>0 && unchecked(now-lastPacket)>hold*1000/rate+25)primed=true;
     if(primed && count>0 && pad<capacity){
      int reserve=hold+pre;
      if(count>reserve+rate/10){head=(head+count-reserve)%rate;count=reserve;}
      int n=Math.Min(count,Math.Min((int)(capacity-pad),Math.Max(0,rate/40-(int)pad)));
      if(n>0){
       float goal=muted?0:1f; // Short fade only. The Windows endpoint controls volume.
       float high=0;
       // Correct slow clock drift by blending across a block instead of dropping a packet.
       int correction=0;
       if(n>128 && count>n+1 && count+pad>reserve+rate/50)correction=1;
       if(n>128 && count>n && count+pad<reserve-rate/70 && delay>=20)correction=-1;
       for(int j=0;j<n;j++){
        gain+=Math.Max(-.001f,Math.Min(.001f,goal-gain));
        for(int ch=0;ch<2;ch++){
         float sample=fifo[head*2+ch]*gain;
         if(correction!=0){
          float t=(float)j/n;
          sample+=(fifo[((head+correction+rate)%rate)*2+ch]*gain-sample)*t;
         }
         if(float.IsNaN(sample)||float.IsInfinity(sample))sample=0;
         high=Math.Max(high,Math.Abs(sample));
         block[j*2+ch]=Math.Min(1,Math.Max(-1,sample));
        }
        head=(head+1)%rate;
       }
       head=(head+correction+rate)%rate;count-=n+correction;
       IntPtr dest;render.Write((uint)n,out dest);
       try{Marshal.Copy(block,0,dest,n*2);}finally{render.Done((uint)n,0);}
       float nextPeak=Math.Max(high,Peak*.85f);Peak=nextPeak>.00001f?nextPeak:0;
       Interlocked.Add(ref Frames,n);if(high>.00001f)Interlocked.Add(ref NonSilent,n);
      }
     }
     if(count==0 && pad==0 && unchecked(now-lastPacket)>30){primed=false;Peak=0;}
     Thread.Sleep(5);
    }
   }finally{
    try{if(input!=null)input.Stop();}catch{}try{if(output!=null)output.Stop();}catch{}
    Release(capture);Release(render);Release(level);Release(input);Release(output);
    Release(from);Release(to);Release(enumerator);
    Marshal.FreeCoTaskMem(format);Marshal.FreeCoTaskMem(stereo);
   }
  }
 }
}
}
