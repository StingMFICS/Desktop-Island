using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Collections.Generic;
namespace PeripheralBattery {
internal sealed class Frames:IDisposable {
 const string Hash="809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
 const string Name="PresentMon-2.6.1-x64.exe";
 readonly string exe=Path.Combine(Config.Folder,"Tools",Name);
 readonly string file=Path.Combine(Config.Folder,"game-sessions.txt");
 readonly Queue<double> recent=new Queue<double>();
 readonly List<double> frames=new List<double>();
 readonly Queue<string> previous=new Queue<string>();
 readonly string session="DesktopIsland_"+Guid.NewGuid().ToString("N");
 Process process;string title="",chain="";int metric=-1,swap=-1;DateTime start,last;
 bool stopping;
 public Frames(){
  try{foreach(var s in File.ReadLines(file).Take(12))previous.Enqueue(s);}catch{}
 }
 internal static double Low(double[] desc,double part){
  if(desc.Length*part<1)return -1;
  return Math.Round(1000/desc.Take((int)Math.Ceiling(desc.Length*part)).Average(),1);
 }
 public object State(){
  lock(recent){
   var d=recent.ToArray();Array.Sort(d);Array.Reverse(d);
   return new {available=File.Exists(exe),active=process!=null,name=title,count=frames.Count,
    live=d.Length!=0&&(DateTime.UtcNow-last).TotalSeconds<3?Math.Round(1000/d.Average(),1):-1,
    low=Low(d,.01),rare=Low(d,.001),slow=recent.Reverse().Take(48).Reverse().Select(t=>Math.Round(t,2)).ToArray(),sessions=previous.Reverse().ToArray()};
  }
 }
 bool Verified(){
  if(!File.Exists(exe))return false;
  using(var f=File.OpenRead(exe))using(var sha=SHA256.Create()){
   if(BitConverter.ToString(sha.ComputeHash(f)).Replace("-","")!=Hash)return false;
  }
  return true;
 }
 public bool Start(Diagnostics.Row row){
  if(row==null||!row.window||process!=null||!Verified())return false;
  using(var target=Process.GetProcessById(row.pid))if(target.StartTime.ToUniversalTime().Ticks!=row.ticks)return false;
  var info=new ProcessStartInfo(exe,"--process_id "+row.pid+" --output_stdout --v1_metrics --no_console_stats --no_track_input --session_name "+session+" --terminate_on_proc_exit --timed 7200 --terminate_after_timed"){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(exe)};
  var p=new Process{StartInfo=info};
  p.OutputDataReceived+=(s,e)=>{if(e.Data!=null)lock(recent){if(process==p)Parse(e.Data);}};
  p.Start();
  lock(recent){recent.Clear();frames.Clear();process=p;title=row.name;chain="";metric=swap=-1;stopping=false;start=DateTime.UtcNow;}
  p.BeginOutputReadLine();p.BeginErrorReadLine();return true;
 }
 internal void Parse(string line){
  var a=line.Split(',');
  if(metric<0){metric=Array.FindIndex(a,k=>k.Trim().Equals("MsBetweenPresents",StringComparison.OrdinalIgnoreCase));swap=Array.IndexOf(a,"SwapChainAddress");return;}
  double value;if(metric>=a.Length||!double.TryParse(a[metric],NumberStyles.Float,CultureInfo.InvariantCulture,out value)||value<=0||value>10000||double.IsNaN(value))return;
  if(swap>=0&&swap<a.Length){
   if(chain.Length==0||(DateTime.UtcNow-last).TotalSeconds>3)chain=a[swap];
   if(chain!=a[swap])return;
  }
  recent.Enqueue(value);if(recent.Count>6000)recent.Dequeue();
  if(frames.Count<4000000)frames.Add(value);last=DateTime.UtcNow;
 }
 public void Tick(){
  var p=process;if(p==null||!p.HasExited)return;
  p.WaitForExit();p.Dispose();
  lock(recent){
   process=null;
   if(frames.Count>0){
    var d=frames.ToArray();Array.Sort(d);Array.Reverse(d);
    var a=Low(d,.01);var b=Low(d,.001);
    previous.Enqueue(start.ToLocalTime().ToString("dd.MM HH:mm")+"  "+title+" · "+Math.Round(1000/d.Average(),1)+" FPS · 1% "+(a<0?"—":a.ToString())+" · 0,1% "+(b<0?"—":b.ToString()));
    while(previous.Count>12)previous.Dequeue();
    try{File.WriteAllLines(file,previous.ToArray());}catch{}
   }
   frames.Clear();recent.Clear();
  }
 }
 public bool Stop(){
  if(process==null||stopping||!Verified())return false;
  stopping=true;
  using(var closer=Process.Start(new ProcessStartInfo(exe,"--session_name "+session+" --terminate_existing_session"){UseShellExecute=false,CreateNoWindow=true})){}
  return true;
 }
 public void Dispose(){try{if(process!=null){Stop();if(process.WaitForExit(3000))Tick();}}catch{}}
}
}
