using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
namespace DesktopViewer {
internal sealed partial class Viewer {
 MediaPipe pipe;bool movie,audio;
 string channel="";
 void SwitchMovie(bool enable,bool sound){
  movie=enable;audio=enable&&sound;channel=Guid.NewGuid().ToString("N");
  if(pipe!=null){pipe.Dispose();pipe=null;}
 }
 void More(Button anchor){
  var m=new ContextMenuStrip();
  m.Items.Add("Файлы ПК…",null,(s,e)=>Browse());
  m.Items.Add(new ToolStripSeparator());
  m.Items.Add((!movie?"✓  ":"")+"Обычный экран",null,(s,e)=>SwitchMovie(false,false));
  m.Items.Add((movie&&!audio?"✓  ":"")+"Видео H.264",null,(s,e)=>SwitchMovie(true,false));
  m.Items.Add((audio?"✓  ":"")+"H.264 и системный звук",null,(s,e)=>SwitchMovie(true,true));
  m.Closed+=(s,e)=>BeginInvoke(new Action(m.Dispose));
  m.Show(anchor,new Point(0,anchor.Height));
 }
 async Task MovieStep(int rev){
  string id=channel;
  try{
   var data=await link.Fetch(away,"act",session+":av="+(audio?"1:":"0:")+id);
   if(rev!=revision||id!=channel||IsDisposed)return;
   if(pipe==null)pipe=new MediaPipe(audio,bmp=>{
    if(IsDisposed||id!=channel||revision!=rev){bmp.Dispose();return;}
    try{BeginInvoke(new Action(()=>{if(id==channel&&revision==rev&&!IsDisposed)picture.Replace(bmp);else bmp.Dispose();}));}catch{bmp.Dispose();}
   });
   var local=pipe;await Task.Run(()=>local.Feed(data));
   if(rev==revision&&id==channel&&!IsDisposed&&DateTime.UtcNow>=notice)connection.Text="●  H.264"+(audio?" + звук":"")+"   ·   "+(until-DateTime.UtcNow).ToString(@"mm\:ss");
  }catch{
   if(rev!=revision||id!=channel||IsDisposed)return;
   SwitchMovie(false,false);notice=DateTime.UtcNow.AddSeconds(4);connection.Text="H.264 недоступен. Обычный экран";
  }
 }
 public sealed class Entry {public string name{get;set;}public string id{get;set;}public long size{get;set;}public bool dir{get;set;}
  public override string ToString(){return dir?"▸   "+name:name+"     ·     "+((size+1023)/1024)+" КиБ";}
 }
 public sealed class Listing{public Entry[] items{get;set;}public int next{get;set;}}
 Form fileBox;
 void Browse(){
  if(fileBox!=null&&!fileBox.IsDisposed){fileBox.Activate();return;}
  if(session=="")return;
  int rev=revision;var f=fileBox=new Form{Text="Папки ПК    /    до 8 МиБ",StartPosition=FormStartPosition.CenterParent,BackColor=Bg,ForeColor=Color.White,Font=Font,ClientSize=new Size(650,436),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false};
  var list=new ListBox{Bounds=new Rectangle(16,54,618,300),BackColor=Surface,ForeColor=Color.White,HorizontalScrollbar=true,IntegralHeight=false};
  var label=new Label{Bounds=new Rectangle(16,16,620,30),ForeColor=Mint,AutoEllipsis=true};f.Controls.Add(list);f.Controls.Add(label);
  bool working=false;string path="root";int next=-1;
  Func<string,Task<byte[]>> call=async cmd=>{
   if(revision!=rev||f.IsDisposed||session=="")throw new IOException();
   var data=await link.Fetch(away,"act",session+":"+cmd);
   if(revision!=rev||f.IsDisposed)throw new IOException();
   if(idleMinutes>0)until=DateTime.UtcNow.AddMinutes(idleMinutes);return data;
  };
  Action<Func<Task>> run=async work=>{
   if(working)return;working=true;list.Enabled=false;label.Text="Передача…";
   try{await work();}catch{if(!f.IsDisposed)label.Text="Проверь доступ, имя и размер файла. Лимит 8 МиБ.";}
   finally{working=false;if(!f.IsDisposed)list.Enabled=true;}
  };
  Action<string,int> load=(dir,pos)=>run(async()=>{
   var data=await call("files=list:"+dir+":"+pos);
   var page=new JavaScriptSerializer().Deserialize<Listing>(Encoding.UTF8.GetString(data));
   if(pos==0)list.Items.Clear();
   list.Items.AddRange(page.items);path=dir;next=page.next;
   label.Text="Двойной щелчок открывает папку или скачивает файл   ·   "+list.Items.Count;
  });
  list.DoubleClick+=(s,e)=>{
   var item=list.SelectedItem as Entry;if(working||item==null)return;
   if(item.dir){load(item.id,0);return;}
   if(item.size<1||item.size>8388608){label.Text="Допустимый размер от 1 байта до 8 МиБ";return;}
   if(Path.GetFileName(item.name)!=item.name||item.name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return;
   using(var save=new SaveFileDialog{FileName=item.name,Title="Сохранить на ноутбуке",OverwritePrompt=true}){
    if(save.ShowDialog(f)!=DialogResult.OK)return;string file=save.FileName;
    run(async()=>{
     using(var mem=new MemoryStream()){
      while(mem.Length<item.size){
       byte[] data=await call("files=get:"+item.id+":"+mem.Length);
       if(data.Length==0||data.Length+mem.Length>item.size)throw new IOException();
       mem.Write(data,0,data.Length);label.Text="Скачано   "+mem.Length*100/item.size+" %";
      }
      using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write))mem.WriteTo(stream);
     }
     label.Text="Сохранено   ·   "+item.name;
    });
   }
  };
  ButtonAt(f,"Все папки",16,374,143,()=>load("root",0));
  ButtonAt(f,"Ещё",169,374,94,()=>{if(next>=0)load(path,next);});
  ButtonAt(f,"Загрузить в обмен",392,374,242,()=>{
   if(working)return;
   using(var open=new OpenFileDialog{Title="Выбери файл для обмена",CheckFileExists=true}){
    if(open.ShowDialog(f)!=DialogResult.OK)return;string file=open.FileName;
    run(async()=>{
     using(var stream=File.OpenRead(file)){
      long length=stream.Length;if(length==0||length>8388608)throw new IOException();
      await call("begin="+length);byte[] block=new byte[45000];
      while(stream.Position<length){
       long pos=stream.Position;int n=stream.Read(block,0,block.Length);if(n==0)throw new IOException();
       await call("part="+pos+":"+Convert.ToBase64String(block,0,n));label.Text="Загружено   "+stream.Position*100/length+" %";
      }
      await call("files=put:"+Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFileName(file))));
      label.Text="Файл сохранён в обмене на ПК";
     }
    });
   }
  },true);
  f.Shown+=(s,e)=>load("root",0);f.Show(this);
 }
}
internal sealed class MediaPipe:IDisposable {
 readonly Action<Bitmap> frame;readonly bool sound;
 Process decoder;WaveSink sink;int w,h;volatile bool closed;volatile int last=Environment.TickCount;
 internal MediaPipe(bool audio,Action<Bitmap> draw){sound=audio;frame=draw;}
 void Start(){
  var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"Codecs\ffmpeg.exe");
  string args="-nostdin -loglevel error -probesize 32 -analyzeduration 0 -flags low_delay -threads 1 -f h264 -i pipe:0 -filter_threads 1 -pix_fmt bgr0 -threads:v 1 -fps_mode passthrough -flush_packets 1 -f rawvideo pipe:1";
  decoder=Process.Start(new ProcessStartInfo(path,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true});
  decoder.BeginErrorReadLine();
  Task.Run(()=>{try{
   var output=decoder.StandardOutput.BaseStream;var buf=new byte[w*h*4];
   while(!closed){
    for(int pos=0;pos<buf.Length;){int n=output.Read(buf,pos,buf.Length-pos);if(n==0)return;pos+=n;}
    var bmp=new Bitmap(w,h,PixelFormat.Format32bppRgb);var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,bmp.PixelFormat);
    try{Marshal.Copy(buf,0,data.Scan0,buf.Length);}finally{bmp.UnlockBits(data);}
    last=Environment.TickCount;frame(bmp);
   }
  }catch{}});
 }
 internal void Feed(byte[] b){
  if(closed||b.Length<8||unchecked((uint)(Environment.TickCount-last))>4500)throw new IOException();
  int x=b[0]*256+b[1],y=b[2]*256+b[3];
  if(x<2||y<2||x>1280||y>720)throw new IOException();
  lock(this){
   if(closed)throw new IOException();
   if(decoder==null){w=x;h=y;Start();if(sound)sink=new WaveSink();}
  }
  if(w!=x||h!=y)throw new IOException();
  for(int k=4;k<b.Length;){
   if(k+4>b.Length)throw new IOException();
   int t=b[k],n=b[k+1]*65536+b[k+2]*256+b[k+3];k+=4;
   if(n<1||k+n>b.Length)throw new IOException();
   if(t==86)decoder.StandardInput.BaseStream.Write(b,k,n);
   else if(t==65&&sound){lock(this){if(!closed)sink.Play(b,k,n);}}
   else throw new IOException();k+=n;
  }
 }
 public void Dispose(){
  lock(this){
   closed=true;if(decoder!=null){try{decoder.Kill();}catch{}decoder.Dispose();}if(sink!=null)sink.Dispose();
  }
 }
}
sealed class WaveSink:IDisposable {
 [StructLayout(LayoutKind.Sequential,Pack=2)]struct Format{public ushort type,ch;public uint rate,bps;public ushort align,bits,extra;}
 [StructLayout(LayoutKind.Sequential)]struct Header{public IntPtr data;public uint len,recorded;public IntPtr user;public uint flags,loops;public IntPtr next,reserved;}
 [DllImport("winmm")]static extern int waveOutOpen(out IntPtr h,int device,ref Format f,IntPtr cb,IntPtr obj,int flags);
 [DllImport("winmm")]static extern int waveOutPrepareHeader(IntPtr h,IntPtr p,int size);
 [DllImport("winmm")]static extern int waveOutUnprepareHeader(IntPtr h,IntPtr p,int size);
 [DllImport("winmm")]static extern int waveOutWrite(IntPtr h,IntPtr p,int size);
 [DllImport("winmm")]static extern int waveOutReset(IntPtr h);
 [DllImport("winmm")]static extern int waveOutClose(IntPtr h);
 IntPtr dev;readonly IntPtr[] slots=new IntPtr[22];int index;readonly int size=Marshal.SizeOf(typeof(Header));
 internal WaveSink(){
  var f=new Format{type=1,ch=1,rate=24000,bps=48000,align=2,bits=16};
  if(waveOutOpen(out dev,-1,ref f,IntPtr.Zero,IntPtr.Zero,0)!=0)throw new IOException();
 }
 internal void Play(byte[] b,int at,int n){
  if(n>8192||n%2!=0)return;
  var ptr=slots[index];if(ptr==IntPtr.Zero)ptr=slots[index]=Marshal.AllocHGlobal(size+8192);
  else if(waveOutUnprepareHeader(dev,ptr,size)!=0)return;
  var h=new Header{data=IntPtr.Add(ptr,size),len=(uint)n};
  Marshal.Copy(b,at,h.data,n);Marshal.StructureToPtr(h,ptr,false);
  if(waveOutPrepareHeader(dev,ptr,size)!=0||waveOutWrite(dev,ptr,size)!=0)throw new IOException();
  index=(index+1)%slots.Length;
 }
 public void Dispose(){
  waveOutReset(dev);
  foreach(var p in slots)if(p!=IntPtr.Zero&&waveOutUnprepareHeader(dev,p,size)==0)Marshal.FreeHGlobal(p);
  waveOutClose(dev);
 }
}
}
