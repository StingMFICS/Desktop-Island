using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PeripheralBattery {
internal static class AudioKernel {
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate float RenderBlock([In] float[] input,int inputLength,[Out] float[] output,int outputLength,
                             int start,int frames,int correction,float goal,ref float gain);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
  static extern IntPtr LoadLibraryExW(string path,IntPtr file,uint flags);
  [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
  static extern IntPtr GetProcAddress(IntPtr image,string name);
  static readonly Lazy<RenderBlock> loader=new Lazy<RenderBlock>(Load);
  static RenderBlock native {get{return loader.Value;}}
  internal static volatile bool Enabled;
  internal static bool Available {get{return native!=null;}}
  static RenderBlock Load(){
   try{
    string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"IslandAudio.dll");
    using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
    using(var sha=SHA256.Create()){
     if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!="79ED4F86674C5DC3AB8019E856A7B75E5B7DCEDF7EA34B03C43F6B3AF0D70AE1")return null;
     var image=LoadLibraryExW(path,IntPtr.Zero,0x800);
     if(image==IntPtr.Zero)return null;
     var address=GetProcAddress(image,"island_render_v1");
     if(address==IntPtr.Zero)return null;
     var fn=(RenderBlock)Marshal.GetDelegateForFunctionPointer(address,typeof(RenderBlock));
     var trial=new float[4];float g=1;
     float peak=fn(new float[]{2,-.25f,0,.5f},4,trial,4,1,2,0,1,ref g);
     if(peak!=2||trial[0]!=0||trial[1]!=.5f||trial[2]!=1||trial[3]!=-.25f)return null;
     return fn;
    }
   }catch{return null;}
  }
  internal static float Process(float[] fifo,float[] block,int head,int n,int correction,float goal,ref float gain){
   if(Enabled&&native!=null){
    float peak=native(fifo,fifo.Length,block,block.Length,head,n,correction,goal,ref gain);
    if(peak>=0)return peak;
    Enabled=false;
   }
   return Original(fifo,block,head,n,correction,goal,ref gain);
  }
  internal static float Original(float[] fifo,float[] block,int head,int n,int correction,float goal,ref float gain){
   int rate=fifo.Length/2;float high=0;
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

   return high;
  }
}
}
