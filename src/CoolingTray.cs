using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Microsoft.Win32;
namespace PeripheralBattery {
internal static partial class CoolingTray {
 internal static readonly string[] Paths={
  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Desktop Island Cooling\FanControl.exe"),
  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"DeepCool\DeepCool.exe"),
  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"GIGABYTE\Control Center\GCC.exe")
 };
 [StructLayout(LayoutKind.Sequential)]internal struct IconId{
  internal int size;internal IntPtr window;internal uint id;internal Guid guid;
 }
 [StructLayout(LayoutKind.Sequential)]struct Bounds{public int x,y,x2,y2;}
 [DllImport("shell32.dll")]static extern int Shell_NotifyIconGetRect(ref IconId icon,out Bounds rect);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 delegate bool WindowVisitor(IntPtr h,IntPtr l);
 [DllImport("user32.dll")]static extern bool EnumWindows(WindowVisitor visit,IntPtr param);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
 internal sealed class Item{
  internal IconId Icon;
  internal int Pid;internal string Path;
  internal int State(){Bounds rect;return Shell_NotifyIconGetRect(ref Icon,out rect);}
 }
 static string Expand(string path){
  return path.Replace("{6D809377-6AF0-444B-8957-A3773F02200E}",Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
 }
 internal static Dictionary<string,List<IconId>> Ids(){
  var known=new Dictionary<string,List<IconId>>(StringComparer.OrdinalIgnoreCase);
  using(var key=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings")){
   if(key==null)return known;
   foreach(string id in key.GetSubKeyNames())using(var entry=key.OpenSubKey(id)){
    if(entry==null)continue;
    string name=Expand(entry.GetValue("ExecutablePath","") as string??"");
    if(!Paths.Contains(name,StringComparer.OrdinalIgnoreCase))continue;
    Guid guid;uint uid;
    var o=new IconId{size=Marshal.SizeOf(typeof(IconId))};
    if(Guid.TryParse(Convert.ToString(entry.GetValue("IconGuid")),out guid)&&guid!=Guid.Empty)o.guid=guid;
    else if(uint.TryParse(Convert.ToString(entry.GetValue("UID")),out uid))o.id=uid;
    else continue;
    if(!known.ContainsKey(name))known.Add(name,new List<IconId>());
    known[name].Add(o);
   }
  }
  return known;
 }
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct NotifyData{
  internal int size;internal IntPtr window;internal uint id,flags,message;internal IntPtr icon;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string tip;
  internal uint state,mask;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]internal string info;
  internal uint timeout;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]internal string title;
  internal uint infoFlags;internal Guid guid;internal IntPtr balloonIcon;
 }
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern bool Shell_NotifyIcon(uint action,ref NotifyData data);
 internal static bool Visibility(Item item,bool hidden){
  if(item==null||!Paths.Contains(item.Path))return false;
  uint owner;var ic=item.Icon;
  GetWindowThreadProcessId(ic.window,out owner);
  if(owner!=item.Pid||owner==0)return false;
  using(var p=Process.GetProcessById(item.Pid))
   if(!string.Equals(p.MainModule.FileName,item.Path,StringComparison.OrdinalIgnoreCase))return false;
  var data=new NotifyData{size=Marshal.SizeOf(typeof(NotifyData)),window=ic.window,id=ic.id,guid=ic.guid,
   flags=8u|(ic.guid==Guid.Empty?0u:32u),state=hidden?1u:0u,mask=1};
  return Shell_NotifyIcon(1,ref data);
 }
 internal static List<Item> Locate(){
  var list=new List<Item>();
  var known=Ids();var processes=new Dictionary<uint,string>();
  int session;
  using(var self=Process.GetCurrentProcess())session=self.SessionId;
  foreach(string path in Paths){
   if(!known.ContainsKey(path))continue;
   foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))using(p)try{
    if(p.SessionId==session&&String.Equals(p.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))processes[(uint)p.Id]=path;
   }catch{}
  }
  var found=new HashSet<string>();
  WindowVisitor visit=delegate(IntPtr h,IntPtr l){
   uint pid;GetWindowThreadProcessId(h,out pid);string path;
   if(!processes.TryGetValue(pid,out path)||found.Contains(path))return true;
   foreach(var id in known[path]){
    var copy=id;copy.window=h;
    var item=new Item{Icon=copy,Pid=(int)pid,Path=path};
    if(item.State()<0)continue;
    if(found.Add(path))list.Add(item);
    break;
   }
   return true;
  };
  EnumWindows(visit,IntPtr.Zero);
  IntPtr next=IntPtr.Zero;
  for(int n=0;n<512&&found.Count<processes.Values.Distinct().Count();n++){
   next=FindWindowEx(new IntPtr(-3),next,null,null);if(next==IntPtr.Zero)break;visit(next,IntPtr.Zero);
  }
  return list;
 }
}
}
