using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace PeripheralBattery {
internal sealed partial class Host {
 Cast movie;
 void StopMedia(){var m=movie;movie=null;if(m!=null)m.Stop();}
 Result MediaRequest(string arg,Rectangle area){
  if(arg=="stop"){StopMedia();return new Result(200);}
  var parts=arg.Split(':');
  if(parts.Length!=2||(parts[0]!="0"&&parts[0]!="1")||parts[1].Length<8||parts[1].Length>48)return new Result(400);
  if(movie==null||movie.Key!=arg){
   StopMedia();movie=new Cast(arg,area);ShareTick();if(movie==null)return new Result(403);movie.Start();
  }
  var current=movie;
  if(!current.Alive())return new Result(409);
  current.Poll();
  return new Result(200){wait=()=>{
    var data=current.Batch();
    if(data==null||!InteractiveDesktop())return new Result(409);
    bool ok=(bool)Invoke(new Func<bool>(()=>approved&&movie==current&&HasController()&&ShareSeconds()>0&&showing!=null&&showing.Visible&&showing.WindowState!=FormWindowState.Minimized&&current.Alive()));
    return ok?new Result(200,data,"application/octet-stream"):new Result(403);
  }};
 }
 internal sealed class Cast {
  readonly Rectangle area;readonly int w,h;
  internal readonly string Key;internal bool Audio{get{return Key.StartsWith("1:");}}
  volatile int last;volatile bool stopped;
  readonly MemoryStream queue=new MemoryStream();bool video;
  internal Cast(string key,Rectangle bounds){
   Key=key;area=bounds;double scale=Math.Min(1,Math.Min(1280.0/area.Width,720.0/area.Height));
   w=((int)(area.Width*scale))&~1;h=((int)(area.Height*scale))&~1;Poll();
  }
  internal void Poll(){last=Environment.TickCount;}
  internal bool Alive(){return !stopped&&unchecked((uint)(Environment.TickCount-last))<2600;}
  internal void Stop(){lock(queue){stopped=true;queue.SetLength(0);Monitor.PulseAll(queue);}}
  void Worker(Action run){new Thread(()=>{try{run();}catch{}finally{Stop();}}){IsBackground=true}.Start();}
  internal void Start(){
   Worker(Encode);
   if(Audio)Worker(()=>Sound.OutputAudio(Alive,b=>Packet(65,b,b.Length)));
  }
  void Packet(byte type,byte[] buf,int length){
   lock(queue){
    if(!Alive())return;
    if(queue.Length+length>1850000){Stop();return;}
    queue.WriteByte(type);queue.WriteByte((byte)(length>>16));queue.WriteByte((byte)(length>>8));queue.WriteByte((byte)length);queue.Write(buf,0,length);
    if(type==86){video=true;Monitor.PulseAll(queue);}
   }
  }
  internal byte[] Batch(){
   lock(queue){
    if(!video&&Alive())Monitor.Wait(queue,1600);
    if(!Alive()||!video)return null;
    byte[] b=new byte[4+queue.Length];b[0]=(byte)(w>>8);b[1]=(byte)w;b[2]=(byte)(h>>8);b[3]=(byte)h;
    Buffer.BlockCopy(queue.GetBuffer(),0,b,4,(int)queue.Length);queue.SetLength(0);video=false;return b;
   }
  }
  internal void Parse(Stream stream){
   var temp=new byte[65536];var frame=new byte[1500000];int count=0;bool aud=false;
   while(Alive()){
    int n=stream.Read(temp,0,temp.Length);if(n==0)break;
    for(int j=0;j<n;j++){
     if(count==frame.Length)throw new IOException();
     frame[count++]=temp[j];
     if(count>=5&&(frame[count-1]&31)==9&&frame[count-2]==1&&frame[count-3]==0&&frame[count-4]==0&&frame[count-5]==0){
      if(aud){Packet(86,frame,count-5);Buffer.BlockCopy(frame,count-5,frame,0,5);count=5;}aud=true;
     }
    }
   }
  }
  [DllImport("user32")]static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32")]static extern int ReleaseDC(IntPtr h,IntPtr dc);
  [DllImport("gdi32")]static extern int SetStretchBltMode(IntPtr dc,int mode);
  [DllImport("gdi32")]static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int a,int b,int c,int d,uint rop);
  void Encode(){
   string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"Codecs\ffmpeg.exe");
   string args="-nostdin -loglevel error -f rawvideo -pix_fmt bgr0 -s "+w+"x"+h+" -framerate 24 -i pipe:0 -an -pix_fmt yuv420p -c:v h264_nvenc -preset p2 -tune ull -zerolatency 1 -rc cbr -b:v 2600k -bufsize 300k -bf 0 -g 24 -aud 1 -flush_packets 1 -f h264 pipe:1";
   using(var p=Process.Start(new ProcessStartInfo(file,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true})){
    try{
     p.BeginErrorReadLine();Worker(()=>Parse(p.StandardOutput.BaseStream));
     var buf=new byte[w*h*4];
     using(var bmp=new Bitmap(w,h,PixelFormat.Format32bppRgb))
     using(var g=Graphics.FromImage(bmp)){
      while(Alive()&&InteractiveDesktop()){
       var timer=Stopwatch.StartNew();
       var dc=GetDC(IntPtr.Zero);var dest=g.GetHdc();
       try{SetStretchBltMode(dest,3);if(!StretchBlt(dest,0,0,w,h,dc,area.X,area.Y,area.Width,area.Height,0xCC0020))break;}
       finally{g.ReleaseHdc(dest);ReleaseDC(IntPtr.Zero,dc);}
       var pt=Cursor.Position;if(area.Contains(pt))Cursors.Arrow.Draw(g,new Rectangle((pt.X-area.X)*w/area.Width,(pt.Y-area.Y)*h/area.Height,20,20));
       var bits=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
       try{Marshal.Copy(bits.Scan0,buf,0,buf.Length);}finally{bmp.UnlockBits(bits);}
       if(!Alive())break;p.StandardInput.BaseStream.Write(buf,0,buf.Length);
       Thread.Sleep(Math.Max(1,42-(int)timer.ElapsedMilliseconds));
      }
     }
    }finally{try{p.Kill();}catch{}}
   }
  }
 }
}
internal sealed partial class Sound {
 internal static void OutputAudio(Func<bool> alive,Action<byte[]> send){
  Devices devices=null;Device device=null;AudioClient input=null;LoopCapture cap=null;Endpoint level=null;IntPtr format=IntPtr.Zero;
  try{
   devices=(Devices)new EnumDevices();devices.GetDefaultAudioEndpoint(0,1,out device);
   Guid id=typeof(AudioClient).GUID;object o;device.Activate(ref id,23,IntPtr.Zero,out o);input=(AudioClient)o;
   id=typeof(Endpoint).GUID;device.Activate(ref id,23,IntPtr.Zero,out o);level=(Endpoint)o;
   input.MixFormat(out format);
   int tag=(ushort)Marshal.ReadInt16(format,0),ch=Marshal.ReadInt16(format,2),rate=Marshal.ReadInt32(format,4);
   if(tag==65534)tag=Marshal.ReadInt32(format,24);
   if(tag!=3||Marshal.ReadInt16(format,14)!=32||ch<1||ch>32||rate<24000||rate>384000)throw new NotSupportedException();
   Guid session=Guid.Empty;input.Initialize(0,0x20000,800000,0,format,ref session);
   id=typeof(LoopCapture).GUID;input.Service(ref id,out o);cap=(LoopCapture)o;input.Start();
   int phase=0,count=0;float sum=0;
   while(alive()){
    uint n;cap.Available(out n);if(n==0){Thread.Sleep(6);continue;}
    bool muted;level.GetMute(out muted);IntPtr ptr;uint flags;cap.Read(out ptr,out n,out flags,IntPtr.Zero,IntPtr.Zero);
    try{
     if(n==0)continue;
     var buf=new float[n*ch];if(!muted&&(flags&2)==0)Marshal.Copy(ptr,buf,0,buf.Length);
     using(var pcm=new MemoryStream()){
      for(int k=0;k<buf.Length;k+=ch){
       sum+=ch==1?buf[k]:(buf[k]+buf[k+1])*0.5f;count++;phase+=24000;
       if(phase>=rate){phase-=rate;short x=(short)(Math.Max(-1f,Math.Min(1f,sum/count))*32767);sum=0;count=0;pcm.WriteByte((byte)x);pcm.WriteByte((byte)(x>>8));}
      }
      if(pcm.Length>0)send(pcm.ToArray());
     }
    }finally{cap.Done(n);}
   }
  }finally{
   if(input!=null)try{input.Stop();}catch{}
   if(format!=IntPtr.Zero)Marshal.FreeCoTaskMem(format);
   foreach(object o in new object[]{cap,level,input,device,devices})if(o!=null)Marshal.ReleaseComObject(o);
  }
 }
}
}
