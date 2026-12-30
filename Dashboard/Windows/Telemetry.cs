using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
namespace PeripheralBattery {
internal sealed class Telemetry:IDisposable {
 [DllImport("nvml.dll") ,DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlInit_v2();
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetHandleByIndex_v2(uint i,out IntPtr dev);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetTemperature(IntPtr dev,uint index,out uint result);
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlShutdown();
 [StructLayout(LayoutKind.Sequential)]struct Usage{public uint gpu,mem;}
 [DllImport("nvml.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]static extern int nvmlDeviceGetUtilizationRates(IntPtr dev,out Usage data);
 public volatile int GpuUse=-1;
 public volatile int Cpu=-1,Gpu=-1;
 volatile bool dead;
 int listener;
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
    if(temp>0){Cpu=temp;cpuSeen=DateTime.UtcNow;}
    uint t;Gpu=(gpu!=IntPtr.Zero&&nvmlDeviceGetTemperature(gpu,0,out t)==0&&t>0&&t<130)?(int)t:otherGpu;
    try{Usage u;GpuUse=gpu!=IntPtr.Zero&&nvmlDeviceGetUtilizationRates(gpu,out u)==0&&u.gpu<=100?(int)u.gpu:-1;}catch{GpuUse=-1;}
    bool needCpu=(DateTime.UtcNow-cpuSeen).TotalSeconds>4;
    if(needCpu||gpu==IntPtr.Zero)PollOther();
    if(needCpu)Cpu=otherCpu;
   }
  }catch{}finally{
   feed.Dispose();if(init)nvmlShutdown();
   Cpu=Gpu=GpuUse=-1;listener=0;
  }
 }
 public void Dispose(){dead=true;}
}
}
