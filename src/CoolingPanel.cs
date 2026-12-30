using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Reflection;
using System.Windows.Forms;
namespace PeripheralBattery {
internal sealed partial class CoolingProfiles {
 internal static bool Present {get{return File.Exists(Exe)&&File.Exists(Path.Combine(Config,"Minimum.json"))&&Array.IndexOf(typeof(CoolingProfiles).Assembly.GetManifestResourceNames(),"case-curve")>=0;}}
 static string CustomPath{get{return Path.Combine(Config,"Manual.json");}}
 internal static bool Allowed(int x){return x>=0&&x<=100&&x%5==0;}
 static Dictionary<string,object> ParseCurve(string json,out Dictionary<string,object>[] channels){
  var parser=new JavaScriptSerializer {MaxJsonLength=65536,RecursionLimit=32};
  var data=parser.DeserializeObject(json) as Dictionary<string,object>;
  var conf=(Dictionary<string,object>)data["FanControl"];
  channels=((object[])conf["Controls"]).Cast<Dictionary<string,object>>().ToArray();
  if(channels.Length!=8)throw new FormatException();
  for(int i=0;i<8;i++){
   if((bool)channels[i]["Enable"]!=(i<3)||(bool)channels[i]["ManualControl"]||(bool)channels[i]["ForceApply"])throw new FormatException();
   if(i<3&&(string)channels[i]["Identifier"]!="/lpc/it8696e/control/"+i)throw new FormatException();
  }
  return data;
 }
 internal static int[] SavedFloors(){
  try{
   if(new FileInfo(CustomPath).Length>65536)throw new FormatException();
   Dictionary<string,object>[] ch;ParseCurve(File.ReadAllText(CustomPath),out ch);
   var vals=new[]{(int)ch[1]["MinimumPercent"],(int)ch[2]["MinimumPercent"]};
   if(vals.All(Allowed))return vals;
  }catch{}
  return new[]{35,40};
 }
 internal static string CustomJson(int[] limits){
  if(limits==null||limits.Length!=2||!limits.All(Allowed))throw new ArgumentOutOfRangeException();
  if(!Present)throw new InvalidOperationException("A hardware-specific fan profile is required.");
  string json;
  using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("case-curve"))
  using(var reader=new StreamReader(stream,Encoding.UTF8,true)){json=reader.ReadToEnd();}
  Dictionary<string,object>[] ch;
  var data=ParseCurve(json,out ch);
  for(int i=0;i<2;i++){
   ch[i+1]["MinimumPercent"]=limits[i];
   // Both installed case channels keep turning even at 0. A 40% start threshold
   // would suppress requests between 5% and 35% after a profile reload.
   ch[i+1]["SelectedStart"]=0;
   ch[i+1]["SelectedStop"]=0;
  }
  return new JavaScriptSerializer().Serialize(data);
 }
 static void WriteFloors(int[] values){
  foreach(string path in new[]{Folder,Config,CustomPath})
   if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
  string tmp=Path.Combine(Config,Guid.NewGuid().ToString("N")+".tmp");
  try{
   using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))writer.Write(CustomJson(values));
   File.Replace(tmp,CustomPath,null);
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
}
internal sealed partial class Island {
 int returnTab,dragFan=-1;
 int[] editFans=new[]{35,40};
 bool awaitingSave;
 long fanHintUntil;
 string fanHint="";
 const int FanBlockHeight=179;
 int SystemFanY{get{return HasTemps?340:295;}}
 static readonly CoolingProfiles.Mode[] FanButtons={CoolingProfiles.Mode.Auto,CoolingProfiles.Mode.Quiet,CoolingProfiles.Mode.Minimum,CoolingProfiles.Mode.Manual};
 static string FanCaption(int i){
  return i==0?L.T("Авто","Auto"):i==1?L.T("Тихий","Quiet"):i==2?L.T("Минимум","Minimum"):L.T("Свои  ›","Custom  ›");
 }
 string ReadRPM(int id){
  var a=metrics.FanReadings;
  return a==null||a.Length<=id||a[id]<0?"—":a[id].ToString();
 }
 void FanIcon(float x,float y,Color color){
  var s=g.Save();g.TranslateTransform(x,y);
  using(var b=new SolidBrush(color))for(int i=0;i<5;i++){
   g.FillEllipse(b,-2,-9,4.7f,7);g.RotateTransform(72);
  }
  Dot(0,0,1.6f,color);g.Restore(s);
 }
 string FanLine(CoolingProfiles.Status st){
  if(st.Actual.Conflict)return L.T("Конфликт Fan Control","Fan Control conflict");
  if(st.Pending!=CoolingProfiles.Mode.None)return L.T("Переключение…","Switching…");
  if(st.Failed!=CoolingProfiles.Mode.None)return L.T("Режим не подтверждён","Profile unconfirmed");
  if(!st.Actual.Running)return L.T("Fan Control выключен","Fan Control is off");
  return "SYS1  "+ReadRPM(1)+"     SYS2  "+ReadRPM(2)+L.T(" об/мин"," RPM");
 }
 void CoolingBlock(int y){
  var st=CoolingProfiles.Shared.GetStatus();
  Box(18,y+4,372,170,16,Color.FromArgb(17,Mint));
  if(CoolingProfiles.Shared.MinutesLeft==0){
   FanIcon(39,y+23,Mint);
   TextAt(L.T("Корпус","Case fans"),56,y+22,92,14,Ink,true);
  }
  Thermals(y);
  DrawQuiet(y);
  TextAt(FanLine(st),144,y+22,232,12.5f,Soft,true,2);
  Box(26,y+39,356,32,12,Color.FromArgb(70,Color.Black));
  for(int i=0;i<4;i++){
   int x=26+i*89;
   bool selected=st.Actual.Active==FanButtons[i];
   bool hover=Over(x,y+38,89,34);
   bool pending=st.Pending==FanButtons[i];
   Color c=i==0?Mint:i==1?Purple:i==2?Blue:Ink;
   if(selected||hover||pending)Box(x+1,y+40,87,30,11,selected?c:Color.FromArgb(pending?75:38,c));
   TextAt(pending?"…":FanCaption(i),x,y+55,89,13,selected?Dark:Ink,true,1);
  }
 }
 bool CoolingClick(int y){
  if(!Over(18,y+4,372,170))return false;
  if(QuietScene.Shared.Busy)return true;
  if(mouseY>=y+127){
   if(Over(26,y+128,356,38))SwitchQuiet(!QuietScene.Shared.Active);
   return true;
  }
  if(Over(248,y+78,134,48)){if(!CaseLights.Busy)CaseLights.Request(CaseLights.IsOff);draw=true;return true;}
  int i=Over(26,y+38,356,34)?(mouseX-26)/89:3;
  if(i==3){
   editFans=CoolingProfiles.SavedFloors();
   beforeEdit=(int[])editFans.Clone();linkCase=false;awaitingSave=false;
   dragFan=-1;returnTab=tab;fanHint="";EnterTab(7);
  }else CoolingProfiles.Shared.Request(FanButtons[i]);
  draw=true;return true;
 }
 static int FanLimit(int x){
  return Math.Max(0,Math.Min(100,(int)Math.Round((x-78)/12.6,MidpointRounding.AwayFromZero)*5));
 }
 void FanChange(int i,int amount){
  SetEdited(i,editFans[i]+amount);
 }
 void FanSlide(){
  if(tab!=7||dragFan<0)return;
  SetEdited(dragFan,FanLimit(mouseX));
 }
 void FloorClick(){
  if(Over(15,57,120,38)){EnterTab(returnTab);return;}
  if(Over(18,289,169,33)){linkCase=!linkCase;draw=true;return;}
  if(Over(196,289,194,33)){editFans=(int[])beforeEdit.Clone();linkCase=false;fanHint="";draw=true;return;}
  if(Over(18,400,372,45)){TimerClick();return;}
  for(int i=0;i<2;i++){
   int y=101+i*93;
   if(Over(25,y+35,47,45)){FanChange(i,-5);return;}
   if(Over(337,y+35,47,45)){FanChange(i,5);return;}
   if(Over(72,y+35,265,45)){dragFan=i;Capture=true;FanSlide();return;}
  }
  if(Over(18,347,118,39)){editFans=new[]{0,0};fanHint="";draw=true;return;}
  if(Over(143,347,247,39)){
   bool ok=CoolingProfiles.Shared.SaveAndApply(editFans[0],editFans[1]);
   if(ok)awaitingSave=true;
   fanHint=ok?L.T("Проверяю режим…","Checking mode…"):L.T("Не удалось применить","Unable to apply");
   fanHintUntil=Now+5000;draw=true;
  }
 }
 void FloorEditor(){
  var st=CoolingProfiles.Shared.GetStatus();
  if(awaitingSave&&st.Pending==CoolingProfiles.Mode.None){
   awaitingSave=false;
   if(st.Actual.Active==CoolingProfiles.Mode.Manual&&st.Failed==CoolingProfiles.Mode.None){
    beforeEdit=CoolingProfiles.SavedFloors();fanHint="";
   }
  }
  TextAt(L.T("‹  Назад","‹  Back"),22,76,108,14,Purple,true);
  TextAt(L.T("Корпусные вентиляторы","Case fans"),125,76,261,15,Ink,true,2);
  for(int i=0;i<2;i++){
   int y=101+i*93;Color color=i==0?Mint:Blue;
   Box(18,y,372,85,16,Color.FromArgb(19,color));
   FanIcon(39,y+22,color);
   TextAt("SYS"+(i+1)+"   ·   "+ReadRPM(i+1)+L.T(" об/мин"," RPM"),56,y+22,218,14,Ink,true);
   TextAt(editFans[i]+"%",274,y+22,98,17,color,true,2);
   for(int j=0;j<2;j++){
    int x=j==0?30:344;
    Box(x,y+40,34,32,11,Color.FromArgb(Over(x,y+40,34,32)?70:34,color));
    TextAt(j==0?"−":"+",x,y+55,34,21,color,true,1);
   }
   Box(78,y+53,252,6,3,Track);
   Box(78,y+53,252*editFans[i]/100f,6,3,color);
   Dot(78+252*editFans[i]/100f,y+56,7,color);
  }
  LinkedRow();TimerRow();
  Box(18,347,118,39,14,Color.FromArgb(Over(18,347,118,39)?55:28,Ink));
  TextAt(L.T("Оба на 0%","Both to 0%"),18,366,118,13,Ink,true,1);
  bool busy=st.Pending!=CoolingProfiles.Mode.None;
  Box(143,347,247,39,14,busy?Track:Over(143,347,247,39)?Ink:Mint);
  TextAt(busy?L.T("Применяю…","Applying…"):L.T("Применить «Свои»","Apply custom"),143,366,247,14,busy?Ink:Dark,true,1);
  string label=st.Failed!=CoolingProfiles.Mode.None?L.T("Не применено. Проверь Fan Control.","Failed. Check Fan Control."):
    Now<fanHintUntil&&fanHint!=""?fanHint:
    !editFans.SequenceEqual(beforeEdit)?L.T("Минимумы изменены. Нажми «Применить».","New minimums. Click Apply."):
    st.Actual.Active==CoolingProfiles.Mode.Manual&&!busy?L.T("Работает режим «Свои»","Custom is active"):
    L.T("Минимальный сигнал · шаг 5% · ползунок или колесо","Minimum signal · 5% steps · slider or wheel");
  TextAt(label,18,464,372,12,Soft,false,1);
 }
}
}
