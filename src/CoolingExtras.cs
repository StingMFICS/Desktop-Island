using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
namespace PeripheralBattery {
internal sealed partial class CoolingProfiles {
 System.Threading.Timer returnTimer;
 DateTime returnAt;
 Mode timed;
 int timerGeneration;
 internal int MinutesLeft{
  get{lock(gate)return timed==Mode.None?0:Math.Max(1,(int)Math.Ceiling((returnAt-clock()).TotalMinutes));}
 }
 void ClearReturn(){
  timerGeneration++;
  if(returnTimer!=null){returnTimer.Dispose();returnTimer=null;}
  timed=Mode.None;returnAt=DateTime.MinValue;
 }
 internal void CancelReturn(){lock(gate)ClearReturn();}
 internal bool Temporary(int minutes){
  if(QuietScene.Shared.Busy||minutes!=30&&minutes!=60&&minutes!=120)return false;
  lock(gate){
   var s=Refresh(true);
   if(starting||s.Pending!=Mode.None||s.Actual.Active==Mode.None||!s.Actual.Running)return false;
   var choice=s.Actual.Active;
   if(choice==Mode.Auto){
    choice=Mode.Quiet;
    if(!Queue(choice,null))return false;
   }
   ClearReturn();
   timed=choice;returnAt=clock().AddMinutes(minutes);
   int generation=timerGeneration;
   returnTimer=new System.Threading.Timer(_=>CheckReturn(generation),null,3000,10000);
   return true;
  }
 }
 void CheckReturn(int generation){
  lock(gate){
   if(generation!=timerGeneration||timed==Mode.None||starting)return;
   try{
    var status=Refresh(true);
    if(status.Pending!=Mode.None||generation!=timerGeneration)return;
    if(status.Actual.Active!=timed||!status.Actual.Running||status.Failed!=Mode.None){ClearReturn();return;}
    if(clock()<returnAt)return;
    ClearReturn();Queue(Mode.Auto,null);
   }catch{ClearReturn();}
  }
 }
 void ExtraMenu(ToolStripMenuItem section){
  var timer=new ToolStripMenuItem();
  var light=new ToolStripMenuItem();
  section.DropDownItems.Add(timer);section.DropDownItems.Add(new ToolStripSeparator());
  section.DropDownItems.Add(light);
  section.DropDownOpening+=(s,e)=>{
   var status=GetStatus();
   timer.Text=MinutesLeft>0?L.T("Отменить таймер · ","Cancel timer · ")+MinutesLeft+L.T(" мин"," min"):
    status.Actual.Active==Mode.Auto?L.T("Тихий на час","Quiet for an hour"):L.T("Вернуть Авто через час","Return to Auto in an hour");
   timer.Enabled=MinutesLeft>0||status.Actual.Active!=Mode.None&&status.Pending==Mode.None;
   light.ToolTipText=CaseLights.Explanation;
   light.Text=CaseLights.Busy?L.T("Переключаю свет…","Switching lights…"):
    CaseLights.IsOff?L.T("Включить подсветку ПК","Turn PC lights on"):L.T("Выключить подсветку ПК","Turn PC lights off");
   light.Enabled=!CaseLights.Busy;
  };
  timer.Click+=(s,e)=>{if(MinutesLeft>0)CancelReturn();else Temporary(60);};
  light.Click+=(s,e)=>CaseLights.Request(CaseLights.IsOff);
 }
}
internal sealed partial class Island {
 bool linkCase;
 int[] beforeEdit={35,40};
 string SpeedPair(){
  int[] a=metrics.GpuFans;
  if(a==null||a.Length!=4)return "—";
  if(a[0]>=0&&a[1]>=0)return a[0]+" / "+a[1]+L.T(" об/мин"," RPM");
  if(a[2]>=0&&a[3]>=0)return a[2]+" / "+a[3]+"%";
  return "—";
 }
 void LightSwitch(int y){
  bool off=CaseLights.IsOff,busy=CaseLights.Busy;
  var err=CaseLights.Error;
  bool hovered=Over(248,y+78,134,48);
  Color color=err!=""?C(0xffad98):!off?Purple:Soft;
  Box(248,y+80,134,43,13,Color.FromArgb(hovered?55:!off?31:16,color));
  if(busy||err!=""){
   TextAt(busy?L.T("Переключаю…","Switching…"):err,252,y+101,126,12,color,true,1);
   return;
  }
  TextAt(L.T("Подсветка","PC lights"),258,y+101,80,13,off?Soft:Ink,true);
  Box(338,y+92,34,19,10,off?Track:color);
  Dot(off?348:362,y+101.5f,6.7f,off?Soft:Dark);
 }
 void Thermals(int y){
  int mins=CoolingProfiles.Shared.MinutesLeft;
  TextAt("CPU   "+Temp(metrics.Cpu),32,y+90,73,12.5f,Purple,true);
  TextAt(ReadRPM(0)+L.T(" об/мин"," RPM"),109,y+90,130,12.5f,Ink,true);
  TextAt("GPU   "+Temp(metrics.Gpu),32,y+113,73,12.5f,Blue,true);
  TextAt(SpeedPair(),109,y+113,136,12.5f,Ink,true);
  if(mins>0){
   Box(26,y+12,100,24,10,C(0x282639));
   TextAt(L.T("Авто · ","Auto · ")+mins+L.T(" мин"," min"),27,y+23,98,12.5f,Purple,true,1);
  }
  LightSwitch(y);
 }
 void TimerRow(){
  var profiles=CoolingProfiles.Shared;
  var st=profiles.GetStatus();int remaining=profiles.MinutesLeft;
  Box(18,400,372,45,14,Color.FromArgb(16,Purple));
  var txt=remaining>0?L.T("До Авто · ","Auto in ")+remaining+L.T(" мин"," min"):st.Actual.Active==CoolingProfiles.Mode.Auto?L.T("Тихий на","Quiet for"):L.T("Авто через","Auto in");
  TextAt(txt,31,422,146,13,Ink,true);
  if(remaining>0){
   Box(229,407,152,31,11,Color.FromArgb(Over(229,404,152,38)?70:36,Purple));
   TextAt(L.T("Отменить таймер","Cancel timer"),229,422,152,13,Purple,true,1);
  }else{
   var labels=new[]{L.T("30 мин","30 min"),L.T("1 ч","1 h"),L.T("2 ч","2 h")};
   for(int i=0;i<3;i++){
    int x=155+i*77;
    Box(x,407,71,31,11,Color.FromArgb(Over(x,404,71,38)?70:36,Purple));
    TextAt(labels[i],x,422,71,13,st.Actual.Active==CoolingProfiles.Mode.None?Soft:Purple,true,1);
   }
  }
  TextAt(L.T("Помпа  ","Pump  ")+ReadRPM(3)+L.T(" об/мин"," RPM"),24,491,172,12,Soft,true);
  TextAt("CPU  "+Temp(metrics.Cpu)+"    GPU  "+Temp(metrics.Gpu),194,491,190,12,Soft,true,2);
 }
 void TimerClick(){
  var manager=CoolingProfiles.Shared;
  if(manager.MinutesLeft>0){
   if(Over(229,403,152,39))manager.CancelReturn();
  }else for(int i=0;i<3;i++)if(Over(155+i*77,403,71,39)){
   bool result=manager.Temporary(new[]{30,60,120}[i]);
   fanHint=result?L.T("Таймер включён. Смена режима отменяет его.","Timer enabled. A profile change cancels it."):L.T("Сначала выбери режим охлаждения","Select a cooling mode first");
   fanHintUntil=Now+5000;
  }
  draw=true;
 }
 void SetEdited(int i,int amount){
  editFans[i]=Math.Max(0,Math.Min(100,amount));
  if(linkCase)editFans[1-i]=editFans[i];
  fanHint="";draw=true;
 }
 void LinkedRow(){
  Color c=linkCase?Mint:Soft;
  Box(18,290,169,30,11,Color.FromArgb(Over(18,289,169,33)?55:linkCase?35:18,c));
  Box(29,298,14,14,4,linkCase?Mint:Track);
  if(linkCase){Line(32,305,35,308,Dark,2);Line(35,308,40,302,Dark,2);}
  TextAt(L.T("Оба вместе","Link sliders"),52,304,129,13,c,true);
  Box(196,290,194,30,11,Color.FromArgb(Over(196,289,194,33)?55:18,Blue));
  TextAt(L.T("Вернуть ","Revert ")+beforeEdit[0]+" / "+beforeEdit[1]+"%",196,304,194,13,Blue,true,1);
  TextAt(L.T("При нагреве обороты растут. 0% ≈ 294 и 224 об/мин.","Fans ramp up with heat. 0% ≈ 294 and 224 RPM."),21,333,366,12.5f,Soft,false,1);
 }
}
}
