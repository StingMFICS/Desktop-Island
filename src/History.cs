using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace PeripheralBattery {
internal sealed partial class Island {
 sealed class PointT{
  public DateTime time;public int cpu,gpu;public double load;public string name;
 }
 sealed class ProcessSample{
  DateTime last;Dictionary<int,long> usage=new Dictionary<int,long>();
  public void Measure(PointT pt){
   double gap=(pt.time-last).TotalMilliseconds;
   var next=new Dictionary<int,long>();
   foreach(var p in Process.GetProcesses()){
    using(p)try{
     if(p.Id==0)continue;
     long ticks=p.TotalProcessorTime.Ticks,prior;next[p.Id]=ticks;
     if(gap>0&&gap<16000&&usage.TryGetValue(p.Id,out prior)){
      double percent=(ticks-prior)/100d/gap/Environment.ProcessorCount;
      if(percent>pt.load&&percent<=101){pt.name=p.ProcessName;pt.load=Math.Min(100,percent);}
     }
    }catch{}
   }
   usage=next;last=pt.time;
  }
 }
 readonly Timer samples=new Timer();
 ProcessSample procSample=new ProcessSample();
 bool collecting;int historyMinutes=60;
 List<PointT> points=new List<PointT>();
 void Record(bool value){
  recording=value;
  if(value){metrics.Sensors();samples.Start();}
  else{samples.Stop();EmptyGraph();}
  Save();
 }
 void EmptyGraph(){points.Clear();procSample=new ProcessSample();draw=true;}
 async void Collect(){
  if(!recording||collecting||IsDisposed)return;
  if(metrics.Cpu<0&&metrics.Gpu<0){metrics.Sensors();return;}
  collecting=true;
  try{
   metrics.Sensors();
   var pt=new PointT{time=DateTime.UtcNow,cpu=metrics.Cpu,gpu=metrics.Gpu};
   var probe=procSample;
   await Task.Run(()=>probe.Measure(pt));
   if(!recording||IsDisposed||probe!=procSample)return;
   points.RemoveAll(p=>p.time<pt.time.AddHours(-1)||p.time>pt.time);
   points.Add(pt);
   if(panel&&(tab==6||tab==0&&ShownBlock('T')))draw=true;
  }catch{}finally{collecting=false;}
 }
 void Graph(){
  TextAt(L.T("‹   Температуры","‹   Temperatures"),21,76,225,17,Ink,true);
  TextAt(L.T("Замер раз в 5 с","Every 5 seconds"),241,76,144,12,Soft,false,2);
  if(!recording){TextAt(L.T("История выключена","History is off"),19,180,370,16,Ink,true,1);TextAt(L.T("Открыть настройки  ›","Open settings  ›"),19,218,370,14,Purple,true,1);return;}
  var end=DateTime.UtcNow;
  var start=end.AddMinutes(-historyMinutes);
  var data=points.Where(p=>p.time>=start&&p.time<=end).ToList();
  bool probe=Over(44,161,342,112);
  DateTime wanted=probe?start.AddMinutes(historyMinutes*(mouseX-44)/342d):end;
  PointT focus=probe?data.OrderBy(p=>Math.Abs((p.time-wanted).TotalSeconds)).FirstOrDefault():data.Where(p=>p.cpu>=0||p.gpu>=0).OrderByDescending(p=>p.cpu>=0?p.cpu:p.gpu-200).ThenByDescending(p=>p.time).FirstOrDefault();
  if(probe&&focus!=null&&Math.Abs((focus.time-wanted).TotalSeconds)>Math.Max(8,historyMinutes*.6))focus=null;
  float ceiling=100;if(data.Any(p=>p.cpu>100||p.gpu>100))ceiling=130;
  foreach(int temp in new[]{20,60,100}){
   float y=267-100*temp/ceiling;TextAt(temp+"°",8,y,31,10,Soft,false,2);
   Line(45,y,386,y,Color.FromArgb(78,Soft),.8f);
  }
  int card=0;
  for(int k=0;k<2;k++){
   Color col=k==0?Purple:Mint;int x=18+190*card;
   var series=data.Select(p=>k==0?p.cpu:p.gpu).Where(t=>t>=0).ToArray();
   if(series.Length==0&&(k==0?metrics.Cpu:metrics.Gpu)<0)continue;
   card++;
   Box(x,98,181,54,13,Color.FromArgb(19,col));
   int current=probe?(focus==null?-1:k==0?focus.cpu:focus.gpu):(k==0?metrics.Cpu:metrics.Gpu);
   TextAt((k==0?"CPU    ":"GPU    ")+Temp(current),x+12,114,155,15,col,true);
   TextAt(series.Length==0?L.T("Нет замеров","No data"):L.T("Средняя ","Avg ")+Math.Round(series.Average())+L.T("°    Пик ","°    Peak ")+series.Max()+"°",x+12,136,161,12,Soft);
   PointT prev=null;float px=0,py=0;
   foreach(var p in data){
    int v=k==0?p.cpu:p.gpu;if(v<0){prev=null;continue;}
    float a=44+(float)((p.time-start).TotalMinutes/historyMinutes*342);
    float b=267-100*v/ceiling;
    if(prev!=null&&(p.time-prev.time).TotalSeconds<13)Line(px,py,a,b,col,1.65f);
    else Dot(a,b,1.6f,col);
    prev=p;px=a;py=b;
   }
   if(prev!=null)Dot(px,py,2.4f,col);
  }
  if(probe&&focus!=null){float x=44+(float)((focus.time-start).TotalMinutes/historyMinutes*342);Line(x,162,x,267,Soft,1);}
  if(data.Count<2)TextAt(L.T("Собираю показания…","Collecting readings…"),40,222,341,14,Ink,true,1);
  TextAt("−"+historyMinutes+L.T(" мин"," min"),44,278,96,11,Soft);
  TextAt(L.T("Сейчас","Now"),270,278,116,11,Soft,false,2);
  if(focus!=null){
   TextAt((probe?L.T("Замер  ","Sample  "):focus.cpu<0?"GPU  ":L.T("Пик CPU  ","CPU peak  "))+focus.time.ToLocalTime().ToString("HH:mm:ss"),21,307,365,14,Ink,true);
   TextAt(focus.name==null?L.T("За этот интервал нет данных по процессам","No process data for this interval"):L.T("Больше всего CPU за интервал  ·  ","Top CPU process  ·  ")+focus.name+"   "+focus.load.ToString("0.#")+"%",21,328,365,12,Soft);
  }else TextAt(probe?L.T("За это время нет данных","No readings for this time"):L.T("Жду показания CPU","Waiting for CPU data"),21,315,365,13,Soft);
  Box(18,348,372,34,13,Color.FromArgb(22,Purple));
  TextAt(L.T("Показать последние ","Show last ")+(historyMinutes==60?"10":"60")+L.T(" минут"," minutes"),22,365,364,13,Purple,true,1);
 }
}
}
