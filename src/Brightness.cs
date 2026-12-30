using System;
using System.Runtime.InteropServices;
namespace PeripheralBattery {
internal static class Brightness {
 [StructLayout(LayoutKind.Sequential)] struct Point {public int x,y;}
 [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Physical {
  public IntPtr handle;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string description;
 }
 [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point pt,uint flags);
 [DllImport("dxva2.dll")]static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr m,out uint count);
 [DllImport("dxva2.dll")]static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr m,uint count,[Out] Physical[] monitors);
 [DllImport("dxva2.dll")]static extern bool DestroyPhysicalMonitors(uint n,[In]Physical[] monitors);
 [DllImport("dxva2.dll")]static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr m,byte code,IntPtr type,out uint current,out uint max);
 [DllImport("dxva2.dll")]static extern bool SetVCPFeature(IntPtr m,byte code,uint value);
 public static int Get(){return Access(-1);}
 public static int Set(int value){return Access(Math.Min(100,Math.Max(0,value)));}
 static readonly object monitorGate=new object();
 static int Access(int target){lock(monitorGate)return Exchange(target);}
 static int Exchange(int target){
  IntPtr m=MonitorFromPoint(new Point(),1);uint count;
  if(!GetNumberOfPhysicalMonitorsFromHMONITOR(m,out count)||count!=1)return -1;
  var monitors=new Physical[count];if(!GetPhysicalMonitorsFromHMONITOR(m,count,monitors))return -1;
  try{
   var h=monitors[0].handle;uint current,max;
   if(!GetVCPFeatureAndVCPFeatureReply(h,0x10,IntPtr.Zero,out current,out max)||max<1||current>max)return -1;
   if(target>=0){
    uint req=(uint)Math.Round(max*target/100d);
    if(req!=current&&!SetVCPFeature(h,0x10,req))return -1;
    System.Threading.Thread.Sleep(300);
    if(!GetVCPFeatureAndVCPFeatureReply(h,0x10,IntPtr.Zero,out current,out max)||max<1)return -1;
   }
   return (int)Math.Round(100.0*current/max);
  }finally{DestroyPhysicalMonitors(count,monitors);}
 }
}
}
