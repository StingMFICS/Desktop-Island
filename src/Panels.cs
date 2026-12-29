using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Collections.Generic;
namespace PeripheralBattery {
internal sealed partial class Island {
 int ExpandedHeight{get{return tab==0?BlockY('!')+11:tab==2?(CoolingProfiles.Present?SystemFanY+FanBlockHeight+10:HasTemps?348:300):tab==1?372:tab==6?398:tab==7?516:tab==5?384:356;}}
 static readonly int[] edge={10,76,127,201,262,323,360,398};
 static string[] pages{get{return new string[]{L.T("Главная","Home"),L.T("Звук","Audio"),L.T("Система","System"),L.T("Файлы","Files"),L.T("Буфер","Clips")};}}
 void Panel(){
  for(int i=0;i<7;i++){
   if(!NavVisible(i))continue;
   bool sel=i==(tab==7?returnTab:tab==6?2:tab==5?4:tab==4?-1:tab)||i==5&&night;
   int x=edge[i],w=edge[i+1]-x;
   if(sel||Over(x,10,w,36))Box(x+1,11,w-2,32,15,Color.FromArgb(sel?39:19,sel?Purple:Ink));
   if(i<5)TextAt(pages[i],x,27,w,12,sel?Purple:Soft,true,1);
   else Glyph(i==5?"\uE708":"\uE713",x+w/2,27,16,sel?Purple:Ink);
   if(i==3&&shelf.Count>0)Dot(x+w-4,17,2.4f,Mint);
  }
  Line(20,52,388,52,Color.FromArgb(95,Soft),.7f);
  var state=g.Save();
  g.TranslateTransform(tabShift,0);
  if(tab==0)Home();else if(tab==1)Outputs();else if(tab==2)Stats();else if(tab==3)Files();else if(tab==5)DrawClips();else if(tab==6)Graph();else if(tab==7)FloorEditor();else Styles();
  g.Restore(state);
 }
 void Heading(string t,string tag){
  TextAt(t,22,76,239,17,Ink,true);TextAt(tag,259,76,127,12,Purple,true,2);
 }
 void Outputs(){
  int count=sound.CopyCount;
  TextAt(AudioKernel.Enabled?"Multi Audio  ·  Rust":"Multi Audio  ·  C#",18,76,127,13,Ink,true);
  if(count>0){
   Box(147,62,107,28,12,Color.FromArgb(Over(147,62,107,28)?55:30,Mint));
   TextAt(L.T("Стоп","Stop")+"  ·  "+count,148,76,105,12,Mint,true,1);
  }
  Box(261,62,129,28,12,Color.FromArgb(Over(261,62,129,28)?55:27,Purple));
  TextAt(showVirtual?L.T("Все выходы","All outputs"):L.T("Устройства","Devices"),262,76,126,12,Purple,true,1);
  var main=outputs.FirstOrDefault(x=>x.Id==sound.Id);
  bool can=sound.Eligible(main);
  string tip=count>0?L.T("Колёсико над % или мс меняет значение","Scroll over % or ms to adjust"):L.T("Имя — основной выход    ·    + добавить второй","Name selects main output    ·    + adds a copy");
  if(outputs.Length==0)TextAt(L.T("Нет активных выходов","No active outputs"),18,186,372,14,Soft,false,1);
  for(int j=0;j<6&&j+outputScroll<outputs.Length;j++){
   var o=outputs[j+outputScroll];int y=118+j*40;
   bool current=o.Id==sound.Id,hover=Over(14,y-20,378,40);
   var r=sound.CopyFor(o.Id);
   if(current||hover||r!=null)Box(14,y-18,378,36,13,Color.FromArgb(hover?38:25,current?Purple:r!=null?Mint:Ink));
   var c=current?Purple:r!=null?Mint:Ink;
   Glyph(o.Priority==2?"\uE7F4":o.Priority==8?"\uE9E9":o.Priority==4?"\uE995":"\uE7F6",34,y,16,c);
   if(r!=null&&r.Status==1){
    Box(54,y+11,146,2,1,Color.FromArgb(52,Mint));
    Box(54,y+11,146*(float)Math.Sqrt(Math.Min(1,r.Peak)),2,1,Mint);
   }
   TextAt(o.Name,53,y,r!=null||current?165:286,13,c,current);
   if(current){
    TextAt(sound.Volume<0?"—":sound.Muted?L.T("Выкл.","Mute"):sound.Volume+"%",220,y,51,13,Over(220,y-18,51,36)?Ink:Purple,true,1);
    TextAt(L.T("Основной","Main"),282,y,94,12,Purple,true,2);
    if(hover)tip=L.T("Колёсико над % меняет громкость в Windows","Scroll over % to adjust Windows volume");
   }
   else if(r!=null || can && sound.Eligible(o)){
    if(r!=null){
     if(r.Status==1){
      string label;
      TextAt(copyLabels.TryGetValue(o.Id,out label)?label:"—",220,y,51,13,Over(220,y-18,51,36)?Ink:Mint,true,1);
      TextAt(r.Delay+L.T(" мс"," ms"),272,y,71,13,Over(272,y-18,71,36)?Ink:Blue,true,1);
     }else TextAt(r.Status<0?L.T("Повтор…","Retrying…"):L.T("Запуск…","Starting…"),221,y,120,12,Soft,false,1);
     if(hover)tip=L.T("Колёсико над % или мс меняет значение","Scroll over % or ms to adjust");
    }
    Box(349,y-14,35,28,12,Color.FromArgb(Over(345,y-19,45,38)?82:34,c));
    Glyph(r==null?"\uE710":"\uE738",366,y,14,c);
    if(Over(345,y-19,45,38)){
     int start=sound.StartLevel(main,o);
     tip=r!=null?L.T("Отключить копию","Remove copy"):start<0?L.T("Начать с меньшей громкости двух выходов","Start at the lower volume"):
       (count==0?L.T("Оба выхода Windows","Both Windows outputs"):L.T("Новый выход Windows","New Windows output"))+"   ·   "+start+"%";
    }
   }
   if(hover&&mouseX<220&&!current&&r==null)tip=count>0?L.T("Смена основного выхода отключит копии","Switching main output stops copies"):L.T("Нажми на имя, чтобы выбрать основной выход","Click the name to select the main output");
  }
  if(outputs.Length<=5&&count>0){
   TextAt(L.T("Громкость Windows   ·   Каждый выход отдельно","Windows volume   ·   Independent outputs"),18,316,372,12,Soft,false,1);
  }
  if(Over(261,62,129,28))tip=showVirtual?L.T("Скрыть виртуальные каналы","Hide virtual channels"):L.T("Показать и виртуальные каналы","Include virtual channels");
  if(outputs.Length>6)Box(397,102+outputScroll*209f/(outputs.Length-6),3,24,1.5f,Soft);
  TextAt(feedback!=""?feedback:tip,18,349,372,12,Soft,false,1);
 }
 string Rate(double v){return v<0?"—":v.ToString(v<10?"0.00":"0.#");}
 string Temp(int t){return t<0?"—":t+"°";}
 void Stats(){
  Heading(L.T("Система","System"),metrics.Nic);
  string[] vals={Temp(metrics.Cpu),Temp(metrics.Gpu),metrics.Ram<0?"—":metrics.Ram+"%"};
  string[] names={"CPU  ·  "+Hardware.Short(Hardware.Cpu),"GPU  ·  "+Hardware.Short(Hardware.Gpu),L.T("ОЗУ  ·  ","RAM  ·  ")+(metrics.Total>0?Math.Round(metrics.Total)+L.T(" ГБ"," GB"):"—")};
  Color[] colors={Purple,Mint,Blue};
  for(int i=0;i<3;i++){
   int x=19+i*126;Box(x,99,118,71,16,Color.FromArgb(18,colors[i]));
   TextAt(names[i],x+8,116,104,10.5f,Soft,true);
   if(i<2&&vals[i]=="—")TextAt(L.T("Нет данных","No reading"),x+10,143,99,12,Soft,true);
   else TextAt(vals[i],x+10,144,99,24,colors[i],true);
  }
  Glyph("\uE74B",29,193,15,Mint);
  TextAt(Rate(metrics.Down)+L.T(" Мбит/с"," Mbps"),44,193,148,15,Ink,true);
  Glyph("\uE74A",220,193,15,Blue);
  TextAt(Rate(metrics.Up)+L.T(" Мбит/с"," Mbps"),236,193,155,15,Ink,true);
  double[] xs;lock(metrics.History)xs=metrics.History.ToArray();
  Line(22,245,386,245,Track,1);
  if(xs.Length>=2){
   double max=Math.Max(0.1,xs.Max());var pts=xs.Select((v,i)=>new PointF(22+i*364f/(xs.Length-1),244-(float)(v/max)*30)).ToArray();
   using(var p=new GraphicsPath()){
    p.AddLines(pts);p.AddLine(386,245,22,245);p.CloseFigure();
    using(var brush=new LinearGradientBrush(new RectangleF(22,211,364,36),Color.FromArgb(85,Mint),Color.FromArgb(0,Mint),90f))g.FillPath(brush,p);
   }
   using(var pen=new Pen(Mint,1.7f)){pen.LineJoin=LineJoin.Round;g.DrawLines(pen,pts);}
  }
  TextAt(L.T("Отклик  ","Latency  ")+metrics.Delay,22,263,173,13,Ink,true);
  TextAt(L.T("Потери  ","Loss  ")+metrics.Loss,200,263,186,13,Ink,true,2);
  TextAt(L.T("DNS  ·  1.1.1.1   /   проб ","DNS  ·  1.1.1.1   /   samples ")+metrics.TotalSamples+L.T(" из 30"," of 30")+(metrics.Tunnel?L.T("   ·   через VPN","   ·   via VPN"):""),22,283,366,11,Soft);
  if(CoolingProfiles.Present)CoolingBlock(SystemFanY);
  if(!HasTemps)return;
  Box(18,301,372,33,13,Color.FromArgb(Over(18,301,372,33)?43:22,Purple));
  TextAt(L.T("История температур","Temperature history"),32,317,239,14,Purple,true);
  TextAt(recording?L.T("Последний час  ›","Last hour  ›"):L.T("Выключена  ›","Off  ›"),254,317,119,12,Soft,true,2);
 }
 void Files(){
  Heading(L.T("Полка файлов","File shelf"),shelf.Count+L.T(" на полке"," on shelf"));
  if(shelf.Count==0||dragIn){
   Box(19,104,370,189,19,Color.FromArgb(dragIn?42:16,Purple));
   Dot(204,159,27,Color.FromArgb(30,Purple));
   Glyph(dragIn?"\uE710":"\uE8B7",204,159,26,Purple);
   TextAt(dragIn?L.T("Отпусти, чтобы добавить","Drop to add"):L.T("Перетащи файлы на островок","Drag files onto the island"),21,210,366,16,Ink,true,1);
   TextAt(L.T("Потом перетащи их отсюда в другое окно","Then drag them from here into another window"),24,239,360,13,Soft,false,1);
  }else{
   for(int i=0;i<5&&i+fileScroll<shelf.Count;i++){
    int y=123+40*i;string path=shelf[fileScroll+i];
    if(Over(16,y-20,376,40))Box(15,y-18,378,36,12,Color.FromArgb(20,Ink));
    Glyph("\uE8A5",37,y,16,Purple);TextAt(Path.GetFileName(path),56,y,283,13,Ink);
    Glyph("\uE711",365,y,12,Over(345,y-19,40,38)?Ink:Soft);
   }
   if(shelf.Count>5)Box(398,106+fileScroll*168f/(shelf.Count-5),3,24,1.5f,Soft);
  }
  TextAt(feedback!=""?feedback:L.T("До выхода из программы","Kept until you quit"),21,327,260,12,Soft);
  if(shelf.Count>0)TextAt(L.T("Очистить","Clear"),288,327,96,13,Purple,true,2);
 }
 void Styles(){
  Heading(L.T("Оформление","Appearance"),styles[skin]);
  for(int i=0;i<4;i++){
   int x=19+(i%2)*189,y=99+(i/2)*63;
   Color b=new[]{C(0x302a49),Color.Black,C(0x374865),C(0x313336)}[i];
   Box(x,y,181,54,15,b);
   if(i==2){Box(x+4,y+2,171,18,11,Color.FromArgb(22,Ink));Line(x+17,y+2,x+157,y+2,Color.FromArgb(128,Ink),1);}
   if(i==skin)using(var path=Round(x,y,181,54,15))using(var pen=new Pen(Purple,1.4f))g.DrawPath(pen,path);
   Dot(x+18,y+27,5,new[]{C(0xcba6f7),Mint,Blue,Soft}[i]);
   TextAt(styles[i],x+32,y+27,112,14,Ink,true);
   if(i==skin)Glyph("\uE73E",x+158,y+27,14,Purple);
  }
  TextAt(L.T("Непрозрачность Glass","Glass opacity"),22,242,271,13,Soft);
  TextAt(opacity+"%",319,242,67,13,Ink,true,2);
  Slider(24,269,360,6,(opacity-40)/60.0,Purple,true);
  TextAt(L.T("Цвет из обложки трека","Use album colors"),22,311,290,14,Ink,true);
  Box(341,300,44,23,12,tint?Purple:Track);
  Dot(tint?373:353,311.5f,8.5f,tint?Dark:Ink);
 }
 void HappCard(){
  int y=BlockY('H')+6;
  bool pending=String.IsNullOrEmpty(metrics.Server);
  bool active=metrics.Tunnel||metrics.Verified;
  var c=active?Mint:Soft;
  Box(18,y,372,58,16,Color.FromArgb(17,Purple));
  Dot(37,y+18,7,Color.FromArgb(35,c));Dot(37,y+18,3.8f,c);
  TextAt("Happ",51,y+17,48,13,Ink,true);
  TextAt(pending?L.T("Проверка…","Checking…"):metrics.Tunnel?L.T("Туннель включён","Tunnel active"):metrics.Verified?L.T("Прокси включён","Proxy active"):L.T("Отключён","Disconnected"),96,y+17,162,12,c);
  TextAt(pending?"":metrics.VpnDelay,258,y+17,114,13,Purple,true,2);
  TextAt(pending?L.T("Проверяю подключение","Checking connection"):metrics.Server,34,y+39,338,13,Soft);
 }
 void Home(){
  if(ShownBlock('P')){var saved=g.Save();g.TranslateTransform(0,BlockY('P'));HomeTop();g.Restore(saved);}
  if(ShownBlock('V'))VolumeBlock();
  if(ShownBlock('F'))CoolingBlock(BlockY('F'));
  if(ShownBlock('H'))HappCard();
  if(ShownBlock('T')){
   int y=BlockY('T')+6;Box(18,y,372,42,14,Color.FromArgb(17,Blue));
   if(metrics.Cpu>0)TextAt("CPU   "+Temp(metrics.Cpu),32,y+21,105,14,Purple,true);
   if(metrics.Gpu>0)TextAt("GPU   "+Temp(metrics.Gpu),metrics.Cpu>0?140:32,y+21,110,14,Mint,true);
   TextAt(L.T("История  ›","History  ›"),252,y+21,120,13,Soft,true,2);
  }
  if(!ShownBlock('D'))return;
  if(RowCount==0)TextAt(L.T("Нет подключённых устройств","No devices connected"),20,BaseY+18,368,13,Soft,false,1);
  if(RowCount>0){
   Line(20,BaseY-4,388,BaseY-4,Track,1);
   for(int i=0;i<RowCount;i++){
    var d=devices[(scroll+i)%devices.Count];int cy=BaseY+20+48*i;Color col=ColorOf(d);
    float pulse=arrival!=null&&d.Key==arrival.Key&&Now-connectedAt<650?(float)Math.Sin((Now-connectedAt)*Math.PI/650):0;
    DeviceArt(d,40,cy,34,1+.22f*pulse);
    TextAt(Model(d),68,cy-8,192,13,Ink,true);
    TextAt(forecasts.Forecast(d),68,cy+9,186,11,Soft);
    if(d.Battery.Charging)Glyph("\uE945",250,cy,13,Mint);
    if(d.Battery.Level.HasValue)Slider(262,cy,72,5,d.Battery.Level.Value/100.0,col,false);
    TextAt(Percent(d),d.Battery.Level.HasValue?334:241,cy,d.Battery.Level.HasValue?52:145,13,col,true,2);
   }
   if(devices.Count>RowCount)Box(398,BaseY+6+scroll*48*RowCount/devices.Count,3,15,2,Soft);
  }
 }
 void DeviceArt(DeviceReading d,float x,float y,float side,float scale){
  var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(side/48*scale,side/48*scale);
  Color c=ColorOf(d),w=C(0xeeeef7),ink=C(0x272637);
  Dot(0,0,23,Color.FromArgb(28,c));
  if(d.Key=="mouse"){
   Box(-11,-17,22,35,11,w);Box(-11,-6,22,11,3,w);
   Line(0,-16,0,-6,ink,1.2f);Box(-2.2f,-12,4.4f,9,2,ink);Line(0,-10,0,-6,Mint,1.3f);
   Line(-11,-2,-11,3,c,2);Line(-4,8,-1,11,ink);Line(-1,11,3,7,ink);
  }else if(d.Key=="gamepad"){
   var st=g.Save();g.RotateTransform(16);Box(-16,-9,10,25,5,w);g.Restore(st);
   st=g.Save();g.RotateTransform(-16);Box(6,-9,10,25,5,w);g.Restore(st);
   Box(-17,-11,34,20,9,w);Dot(-10,-4,4,ink);Dot(-10,-4,2.5f,C(0x69667f));
   Dot(5,4,3.8f,ink);Dot(5,4,2.3f,C(0x69667f));Line(-8,4,-3,4,ink,2);Line(-5.5f,1.5f,-5.5f,6.5f,ink,2);
   Dot(11,-7,1.5f,C(0xf49454));Dot(8,-4,1.5f,C(0x5291ff));Dot(14,-4,1.5f,C(0xe45966));Dot(11,-1,1.5f,C(0x29b095));Dot(0,-6,1.5f,ink);
  }else if(Model(d).ToLowerInvariant().Contains("buds")){
   for(int sign=-1;sign<=1;sign+=2){
    var st=g.Save();g.ScaleTransform(sign,1);g.RotateTransform(-18);
    Dot(5,6,4,C(0x9ca1b9));Box(4,-11,14,21,7,w);Dot(11,-3,6.3f,C(0xd0d5e5));Dot(11,-5,4.7f,w);
    Dot(10,-6,1.2f,ink);Line(7,4,11,5,C(0x838ba7),1);g.Restore(st);
   }
  }else if(d.Key=="headset"){
   using(var pen=new Pen(w,3.5f))g.DrawArc(pen,-15,-15,30,30,165,210);
   for(int sign=-1;sign<=1;sign+=2){Box(sign*13-5,-3,10,18,4,w);Box(sign*10-2,-2,4,16,2,c);}
   Line(-14,9,-7,16,w,2);Line(-7,16,1,16,w,2);Dot(2,16,2,c);
  }else Glyph(Symbol(d),0,0,21,c);
  g.Restore(state);
 }
}
}
