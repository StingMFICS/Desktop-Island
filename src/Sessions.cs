using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace PeripheralBattery {
internal sealed partial class Sound {
 [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface SessionManager {void A();void B();void GetSessionEnumerator(out MixerList list);}
 [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface MixerList {void Count(out int n);void Get(int i,[MarshalAs(UnmanagedType.IUnknown)]out object s);}
 [ComImport,Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface MixerSession {void State(out int n);void A();void B();void C();void D();void E();void F();void G();void H();void I();void J();void Pid(out uint p);}
 [ComImport,Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface MixerVolume {void Set(float v,ref Guid g);void Get(out float v);void Mute([MarshalAs(UnmanagedType.Bool)]bool m,ref Guid g);void Muted([MarshalAs(UnmanagedType.Bool)]out bool m);}
 public int Mic(bool toggle){
  Device input=null;object value=null;
  try{
   if(devices==null)devices=(Devices)new EnumDevices();
   devices.GetDefaultAudioEndpoint(1,1,out input);
   Guid id=typeof(Endpoint).GUID,ctx=Guid.Empty;input.Activate(ref id,23,IntPtr.Zero,out value);
   var endpoint=(Endpoint)value;bool muted;endpoint.GetMute(out muted);
   if(toggle){endpoint.SetMute(!muted,ref ctx);endpoint.GetMute(out muted);}
   return muted?1:0;
  }catch{return -1;}
  finally{if(input!=null)Marshal.ReleaseComObject(input);if(value!=null)Marshal.ReleaseComObject(value);}
 }
 public object[] Mix(uint target,int level,out bool changed){
  changed=false;Device output=null;object obj=null;MixerList list=null;
  var items=new List<object>();var seen=new HashSet<uint>();
  try{
   if(devices==null)devices=(Devices)new EnumDevices();
   devices.GetDefaultAudioEndpoint(0,1,out output);
   Guid id=typeof(SessionManager).GUID;output.Activate(ref id,23,IntPtr.Zero,out obj);
   ((SessionManager)obj).GetSessionEnumerator(out list);
   int n;list.Count(out n);
   for(int i=0;i<n;i++){
    object raw=null;
    try{
     list.Get(i,out raw);var session=(MixerSession)raw;int state;session.State(out state);if(state==2)continue;
     uint pid;session.Pid(out pid);if(pid==0)continue;
     string name;using(var p=Process.GetProcessById((int)pid))name=p.ProcessName;
     var v=(MixerVolume)session;Guid ctx=Guid.Empty;float value;bool muted;v.Muted(out muted);
     if(target==pid&&level>=-1&&level<=100){
      if(level<0)v.Mute(!muted,ref ctx);else v.Set(level/100f,ref ctx);
      changed=true;v.Muted(out muted);
     }
     v.Get(out value);
     if(seen.Add(pid))items.Add(new {name=name,pid=pid,level=(int)Math.Round(value*100),muted=muted});
    }catch{}finally{if(raw!=null)Marshal.ReleaseComObject(raw);}
   }
  }catch{}finally{if(list!=null)Marshal.ReleaseComObject(list);if(obj!=null)Marshal.ReleaseComObject(obj);if(output!=null)Marshal.ReleaseComObject(output);}
  return items.ToArray();
 }
}
}
