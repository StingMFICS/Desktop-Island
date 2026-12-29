using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Globalization;
using System.Diagnostics;
namespace PeripheralBattery {
internal sealed class Discharge {
 internal sealed class Series {
  public int Level=-1,Drops,Steps; public double Seconds,SinceDrop;public long Last;public bool Running;
  public void Record(int level,long now){
   double dt=(now-Last)/10000000d;
   bool gap=!Running||dt<0||dt>200;
   if(gap||level>Level){SinceDrop=0;}
   else{
    SinceDrop+=dt;
    int fall=Level-level;
    if(fall>0){
     if(fall<=25&&SinceDrop>=30){
      if(Seconds>360000){Seconds*=.6;Drops=(int)(Drops*.6);}
      Seconds+=SinceDrop;Drops+=fall;Steps++;
     }
     SinceDrop=0;
    }
   }
   Level=level;Last=now;Running=true;
  }
  public string Estimate(){
   if(!Running||Steps<2||Drops<3||Seconds<600)return L.T("Сбор данных","Learning");
   double h=Level*Seconds/Drops/3600;
   return h<1?"≈ "+Math.Max(1,Math.Round(h*60))+L.T(" мин"," min"):"≈ "+h.ToString(h>10?"0":"0.#")+L.T(" ч"," h");
  }
 }
 Dictionary<string,Series> data=new Dictionary<string,Series>();
 string path;long saved;
 public Discharge(string path){
  this.path=path;
  try{
   foreach(string s in File.ReadAllLines(path)){
    var a=s.Split('|');if(a.Length==4)data[a[0]]=new Series{Steps=int.Parse(a[1]),Drops=int.Parse(a[2]),Seconds=double.Parse(a[3],CultureInfo.InvariantCulture)};
   }
  }catch{}
 }
 string Key(DeviceReading d){uint id=2166136261;foreach(char c in d.Key)id=unchecked((id^c)*16777619);return id.ToString("X8");}
 public void Feed(List<DeviceReading> list){
  long now=DateTime.UtcNow.Ticks;var online=new HashSet<string>();
  foreach(var d in list){
   if(!d.Battery.Level.HasValue||d.Battery.Stale||d.Battery.Charging)continue;
   string key=Key(d);online.Add(key);Series s;
   if(!data.TryGetValue(key,out s))data[key]=s=new Series();
   s.Record(d.Battery.Level.Value,now);
  }
  foreach(var pair in data)if(!online.Contains(pair.Key))pair.Value.Running=false;
  if(now-saved>TimeSpan.FromMinutes(2).Ticks){Save();saved=now;}
 }
 public void Save(){try{if(path==null)return;File.WriteAllLines(path,data.Where(p=>p.Value.Steps>0).Select(p=>p.Key+"|"+p.Value.Steps+"|"+p.Value.Drops+"|"+p.Value.Seconds.ToString(CultureInfo.InvariantCulture)));}catch{}}
 public string Forecast(DeviceReading device){
  if(device.Battery.Charging)return L.T("Зарядка","Charging");
  if(device.Battery.Stale)return L.T("Последний замер","Last reading");
  if(!device.Battery.Level.HasValue)return L.T("Нет показаний","No readings");
  Series s;return data.TryGetValue(Key(device),out s)?s.Estimate():L.T("Сбор данных","Learning");
 }
}
internal sealed partial class Island {
 int tab,skin,opacity=83,outputScroll,fileScroll,held=-1;
 bool tint=true,adjusting,dragIn,sending;
 Point dragStart;
 long lastStats=-5000,lastOutputs=-5000,connectedAt;
 readonly Telemetry metrics=new Telemetry();
 readonly List<string> shelf=new List<string>();
 Sound.Out[] outputs=new Sound.Out[0];
 Discharge forecasts;
 Bitmap lastArt;
 Color accent=C(0xcba6f7);
 DeviceReading arrival;
 string feedback="";long feedbackEnd;
 static readonly string[] styles={"Bento","OLED Black","Glass","Minimal"};
 static string Model(DeviceReading d){return d.Name=="Bluetooth"||d.Name==L.T("USB-приёмник","USB receiver")?d.Label:d.Name;}
 void SetupPlus(){
  forecasts=new Discharge(Path.Combine(Path.GetDirectoryName(prefs),"discharge-v2.dat"));
  AllowDrop=true;
  DragEnter+=(s,e)=>{if(!sending&&e.Data.GetDataPresent(DataFormats.FileDrop)){
    dragIn=true;e.Effect=e.AllowedEffect&DragDropEffects.Copy;panel=true;tab=3;notice="";draw=true;Choose();
  }};
  DragOver+=(s,e)=>{if(dragIn)e.Effect=e.AllowedEffect&DragDropEffects.Copy;};
  DragLeave+=(s,e)=>{dragIn=false;leaveSince=Now;draw=true;};
  DragDrop+=(s,e)=>{
   try{if(dragIn&&(e.AllowedEffect&DragDropEffects.Copy)!=0){AddFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);e.Effect=DragDropEffects.Copy;}}
   finally{dragIn=false;leaveSince=Now;draw=true;Choose();}
  };
 }
 void AddFiles(string[] paths){
  if(paths==null)return;
  foreach(string path in paths.Reverse()){
   if(String.IsNullOrEmpty(path)||(!File.Exists(path)&&!Directory.Exists(path)))continue;
   shelf.RemoveAll(p=>String.Equals(p,path,StringComparison.OrdinalIgnoreCase));shelf.Insert(0,path);
  }
  fileScroll=0;draw=true;
 }
 void Feedback(string text){feedback=text;feedbackEnd=Now+2600;draw=true;}
 void TryDrag(){
  if(held<0||held>=shelf.Count||!panel||tab!=3||sending)return;
  if((Control.MouseButtons&MouseButtons.Left)==0){held=-1;return;}
  if(Math.Abs(mouseX-dragStart.X)+Math.Abs(mouseY-dragStart.Y)<6)return;
  string file=shelf[held];held=-1;
  if(!File.Exists(file)&&!Directory.Exists(file)){Feedback(L.T("Файл перемещён или удалён","File was moved or deleted"));return;}
  try{
   sending=true;Capture=false;var data=new DataObject();data.SetData(DataFormats.FileDrop,new[]{file});
   DoDragDrop(data,DragDropEffects.Copy);
  }catch{Feedback(L.T("Перенос недоступен","Drag unavailable"));}finally{sending=false;leaveSince=Now;}
 }
 void EnterTab(int t){
  if(tab==5)ClearClips();
  tabDirection=Math.Sign(t-tab);if(t==5)LoadClips();
  tab=t;draw=true;held=-1;adjusting=sliding=false;feedback="";
  if(tab==1){outputs=AudioRows();outputScroll=0;lastOutputs=Now;}
  if(tab==2||tab==0||tab==7)lastStats=-5000;
  dragFan=-1;
  Choose();
  if(tabDirection!=0&&bounce){tabBegin=Now;frame.Start();}
 }
 void MoreUpdates(){
  if(player.Art!=lastArt){lastArt=player.Art;accent=Palette(lastArt);draw=true;}
  if(tab!=5||!panel){if(clipOpen)ClearClips();}
  if(!panel){tab=0;adjusting=false;return;}
  if(tab==0||tab==2||tab==7){if(Now-lastStats>=1000){if(tab==0){if(ShownBlock('H'))metrics.UpdateVpn();if(hidden.IndexOf('T')<0||ShownBlock('F'))metrics.Sensors();}else if(tab==7)metrics.Sensors();else metrics.Update();lastStats=Now;draw=true;}}
  if(tab==1&&sound.CopyCount>0)draw=true;
  if(tab==1&&Now-lastOutputs>=300){outputs=AudioRows();outputScroll=Math.Min(outputScroll,Math.Max(0,outputs.Length-6));lastOutputs=Now;draw=true;}
  if(feedback!=""&&Now>feedbackEnd){feedback="";draw=true;}
 }
 void SlideOpacity(){opacity=Math.Min(100,Math.Max(40,40+(int)Math.Round((mouseX-24)*60d/360)));draw=true;}
 bool ExtraClick(){
  if(mouseY<52){
   for(int i=0;i<7;i++)if(NavVisible(i)&&Over(edge[i],6,edge[i+1]-edge[i],40)){
    if(i==6)OpenSettings();else if(i==5)NightSwitch();else EnterTab(i==4?5:i);break;
   }
   return true;
  }
  if(tab==5){ClickClip();return true;}
  if(tab==6){if(mouseY<98)EnterTab(2);else if(!recording)OpenSettings(3);else if(mouseY>=340){historyMinutes=historyMinutes==60?10:60;draw=true;}return true;}
  if(tab==7){FloorClick();return true;}
  if(tab==2&&CoolingProfiles.Present&&CoolingClick(SystemFanY))return true;
  if(tab==2&&HasTemps&&(Over(18,299,372,37)||Over(19,99,247,71))){EnterTab(6);return true;}
  if(tab==0){
   if(ShownBlock('F')&&CoolingClick(BlockY('F')))return true;
   if(Hardware.Audio&&Over(12,BlockY('P')+7,Media?68:375,71)){EnterTab(1);return true;}
   if(Over(18,BlockY('T'),372,54)){EnterTab(6);return true;}
   return false;
  }
  if(tab==1){
   if(Over(261,62,129,28)){showVirtual=!showVirtual;outputs=AudioRows();outputScroll=0;}
   else if(sound.CopyCount>0&&Over(147,62,107,28)){sound.ClearCopies();Feedback(L.T("Копирование остановлено","Copies stopped"));}
   else if(mouseY>=98&&mouseY<338&&mouseX>=14&&mouseX<392){
    int i=(mouseY-98)/40+outputScroll;
    if(i<outputs.Length){
     var output=outputs[i];var r=sound.CopyFor(output.Id);
     if(output.Id!=sound.Id){
      if(mouseX>=345&&sound.Eligible(output)){
       if(!sound.SetCopy(sound.Id,output.Id,r==null?Sound.JoinCopy:-1,0))Feedback(L.T("Не удалось настроить выход. Проверь подключение.","Could not set output. Check connection."));
       else if(r==null)Feedback(L.T("Громкость Windows   ·   ","Windows volume   ·   ")+sound.Volume+L.T("%   ·   Теперь раздельно","%   ·   Now independent"));
       lastOutputs=-1000;
      }else if(r!=null&&mouseX>=220)AdjustCopy(1);
      else if(r==null){
       bool ok=sound.Switch(output.Id);Feedback(ok?L.T("Звук переключён","Output changed"):L.T("Не удалось переключить выход","Could not change output"));
      }else Feedback(L.T("Сначала отключи копию кнопкой −","Remove the copy with − first"));
     }else if(mouseX>=220&&mouseX<272)AdjustCopy(1);
    }
   }
  }else if(tab==3){
   if(mouseY>=103&&mouseY<303){
    int i=(mouseY-103)/40+fileScroll;
    if(i<shelf.Count){
     if(mouseX>=346){shelf.RemoveAt(i);fileScroll=Math.Min(fileScroll,Math.Max(0,shelf.Count-5));}
     else{held=i;dragStart=new Point(mouseX,mouseY);Capture=true;}
    }
   }else if(shelf.Count>0&&Over(284,312,110,34)){shelf.Clear();fileScroll=0;}
  }else if(tab==4){
   if(mouseY>=98&&mouseY<=224&&mouseX>=19&&mouseX<389){skin=(mouseX>=204?1:0)+(mouseY>=161?2:0);Save();}
   else if(Over(18,255,372,31)){skin=2;adjusting=true;Capture=true;SlideOpacity();}
   else if(Over(18,291,372,43)){tint=!tint;Save();}
  }
  draw=true;return true;
 }
 bool showVirtual;
 readonly Dictionary<string,string> copyLabels=new Dictionary<string,string>();
 Sound.Out[] AudioRows(){
  var rows=sound.List().Where(o=>showVirtual||o.Priority!=8||o.Id==sound.Id).OrderBy(o=>o.Id==sound.Id?0:1).ToArray();
  copyLabels.Clear();
  foreach(var row in rows)if(sound.CopyFor(row.Id)!=null){
   bool muted;int n=sound.OutputLevel(row.Id,out muted);
   copyLabels[row.Id]=n<0?"—":muted?L.T("Выкл.","Mute"):n+"%";
  }
  return rows;
 }
 bool AdjustCopy(int step){
  if(mouseY<98||mouseY>=338||mouseX<220||mouseX>=345)return false;
  int i=(mouseY-98)/40+outputScroll;if(i>=outputs.Length)return false;
  var id=outputs[i].Id;var r=sound.CopyFor(id);
  if(id==sound.Id&&mouseX<272){
   sound.Read();if(sound.Volume>=0)sound.Set(sound.Volume+step*2);
  }else if(r==null)return false;
  else if(mouseX<272){
   bool muted;int n=sound.OutputLevel(id,out muted);
   if(n<0||!sound.SetCopy(sound.Id,id,Math.Max(0,Math.Min(100,n+step*2)),r.Delay))
    Feedback(L.T("Громкость выхода недоступна","Output volume unavailable"));
   lastOutputs=-1000;
  }else r.Delay=Math.Max(0,Math.Min(400,r.Delay+step*10));
  draw=true;return true;
 }
 bool MoreWheel(int d){
  if(!panel||tab==0)return false;
  if(tab==7){if(Over(18,101,372,85))FanChange(0,d*5);if(Over(18,194,372,85))FanChange(1,d*5);return true;}
  if(tab==5)clipScroll=Math.Max(0,Math.Min(Math.Max(0,clips.Count-5),clipScroll-d));
  if(tab==1&&AdjustCopy(d))return true;
  if(tab==1)outputScroll=Math.Max(0,Math.Min(Math.Max(0,outputs.Length-6),outputScroll-d));
  if(tab==3)fileScroll=Math.Max(0,Math.Min(Math.Max(0,shelf.Count-5),fileScroll-d));
  if(tab==4){skin=2;opacity=Math.Max(40,Math.Min(100,opacity+d*3));Save();}
  draw=true;return true;
 }
 static Color Mix(Color a,Color b,float t){return Color.FromArgb((int)(a.R*(1-t)+b.R*t),(int)(a.G*(1-t)+b.G*t),(int)(a.B*(1-t)+b.B*t));}
 static Color Palette(Bitmap img){
  if(img==null)return C(0xcba6f7);
  var bins=new int[24,4];
  for(int x=2;x<img.Width;x+=4)for(int y=2;y<img.Height;y+=4){
   var c=img.GetPixel(x,y); if(c.A<120||c.GetBrightness()<.09||c.GetBrightness()>.94||c.GetSaturation()<.17)continue;
   int k=(int)(c.GetHue()/15)%24,w=1+(int)(c.GetSaturation()*4);
   bins[k,0]+=w;bins[k,1]+=w*c.R;bins[k,2]+=w*c.G;bins[k,3]+=w*c.B;
  }
  int top=0;for(int i=1;i<24;i++)if(bins[i,0]>bins[top,0])top=i;
  int n=bins[top,0];if(n==0)return C(0xcba6f7);
  var col=Color.FromArgb(bins[top,1]/n,bins[top,2]/n,bins[top,3]/n);
  return Mix(col,Color.White,Math.Max(.14f,.63f-col.GetBrightness()*.58f));
 }
 Color Purple {get{return tint&&player.Art!=null&&Media?accent:skin==1?C(0xbaffd7):skin==2?C(0xa6eaff):skin==3?C(0xe4e5e9):C(0xcba6f7);}}
 Color Back(bool end){
  Color c=skin==1?Color.Black:skin==2?(end?C(0x101c34):C(0x445470)):skin==3?C(0x202126):end?C(0x11111d):C(0x262338);
  if(skin!=1&&tint&&Media&&player.Art!=null)c=Mix(c,accent,end?.04f:.17f);
  return Color.FromArgb(skin==2?opacity*255/100:255,c);
 }
 void Glass(GraphicsPath shape,float w,float h){
  if(skin!=2)return;
  using(var wave=new GraphicsPath()){
   wave.AddEllipse(-w*.26f,-h*.67f,w*1.48f,h*1.13f);
   using(var b=new LinearGradientBrush(new RectangleF(0,0,w,h),Color.FromArgb(43,255,255,255),Color.FromArgb(0,130,220,255),76f))g.FillPath(b,wave);
  }
  using(var orb=new GraphicsPath()){
   float a=mouseX>0&&mouseX<w?mouseX:w*.74f;
   orb.AddEllipse(a-w*.52f,-h*.52f,w*1.04f,h*1.21f);
   using(var b=new PathGradientBrush(orb)){b.CenterColor=Color.FromArgb(45,Purple);b.SurroundColors=new[]{Color.Transparent};g.FillPath(b,orb);}
  }
  using(var rim=new LinearGradientBrush(new RectangleF(0,0,w,h),Color.White,Color.Transparent,55f)){
   rim.InterpolationColors=new ColorBlend(5){Colors=new[]{Color.FromArgb(200,255,255,255),Color.FromArgb(40,Purple),Color.Transparent,Color.FromArgb(65,Blue),Color.FromArgb(165,255,255,255)},Positions=new[]{0f,.26f,.49f,.78f,1f}};
   using(var p=new Pen(rim,2.4f))g.DrawPath(p,shape);
  }
 }
}
}
