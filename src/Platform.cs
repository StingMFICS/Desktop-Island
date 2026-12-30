using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Reflection;
using System.Globalization;
[assembly:AssemblyVersion("6.0.9.0")]
[assembly:AssemblyFileVersion("6.0.9.0")]
[assembly:AssemblyProduct("Desktop Island")]
[assembly:AssemblyTitle("Desktop Island")]
namespace PeripheralBattery {
internal static class Config {
 public static readonly bool Portable=File.Exists(Path.Combine(Application.StartupPath,"portable.flag"));
 public static string Folder=Portable?Path.Combine(Application.StartupPath,"Data"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PeripheralBattery");
 public static string FileName{get{return Path.Combine(Folder,"desktop-island.ini");}}
 internal static bool Phone;
 internal static int HeadphoneStart=-1;
 internal static bool English=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName!="ru",Auto,First=true,Hover=true,Widget=true;
 public static void Read(){
  Directory.CreateDirectory(Folder);
  var ini=Path.Combine(Folder,"island.ini");
  try{
   int n;var path=Path.Combine(Folder,"multi-audio.ini");
   if(File.Exists(path)&&int.TryParse(File.ReadAllText(path).Trim(),out n)&&n>=0&&n<=100)HeadphoneStart=n;
  }catch{HeadphoneStart=-1;}
  if(File.Exists(ini)){First=false;English=false;}
  if(File.Exists(FileName)){
   string[] p=File.ReadAllLines(FileName);
   if(p.Length>=2){English=p[0]=="en";Auto=p[1]=="1";Phone=p.Length>=3&&p[2]=="1";First=false;}
  }
 }
 public static void Save(){
  Directory.CreateDirectory(Folder);
  File.WriteAllLines(FileName,new[]{English?"en":"ru",Auto?"1":"0",Phone?"1":"0"});
 }
}
internal static class L {
 public static string T(string ru,string en){return Config.English?en:ru;}
}
internal sealed class Welcome:Form {
 readonly Color lilac=Color.FromArgb(207,177,255),paper=Color.FromArgb(244,242,255),soft=Color.FromArgb(184,183,208);
 int page;
 public Welcome(){
  Text="Desktop Island";ClientSize=new Size(568,428);FormBorderStyle=FormBorderStyle.FixedSingle;StartPosition=FormStartPosition.CenterScreen;
  BackColor=Color.FromArgb(23,23,36);ForeColor=paper;MaximizeBox=false;MinimizeBox=false;
  Font=new Font("Segoe UI",14,GraphicsUnit.Pixel);Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  DrawPage(0);
 }
 void Caption(string label,int y,int h,int size,Color c){
  var l=new Label{Bounds=new Rectangle(34,y,500,h),Text=label,ForeColor=c,UseMnemonic=false,
    TextAlign=ContentAlignment.MiddleLeft,Font=new Font(size>18?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel)};
  Controls.Add(l);
 }
 Button Btn(string t,int x,int y,int w,bool sel,Action press){
  var b=new Button{Bounds=new Rectangle(x,y,w,44),Text=t,FlatStyle=FlatStyle.Flat,BackColor=sel?lilac:Color.FromArgb(47,45,68),ForeColor=sel?BackColor:paper,Cursor=Cursors.Hand};
  b.FlatAppearance.BorderSize=0;b.Click+=(s,e)=>press();Controls.Add(b);return b;
 }
 void Check(string text,int y,bool yes,Action<bool> set){
  var b=new CheckBox{Bounds=new Rectangle(37,y,492,34),Text=text,Checked=yes};b.CheckedChanged+=(s,e)=>set(b.Checked);Controls.Add(b);
 }
 internal void DrawPage(int i){
  page=i;SuspendLayout();while(Controls.Count>0)Controls[0].Dispose();
  Caption("DESKTOP  ISLAND     /     6.0.9",23,26,13,lilac);
  for(int n=0;n<3;n++)Controls.Add(new Panel{Bounds=new Rectangle(441+n*32,34,25,4),BackColor=n<=i?lilac:Color.FromArgb(62,59,80)});
  if(i==0){
   Caption(L.T("Привет!","Welcome"),67,49,32,paper);
   Caption(L.T("Музыка, устройства и состояние ПК в одной панели.\nВыбери язык интерфейса.","Music, devices and PC health in one panel.\nChoose your language."),119,79,16,soft);
   Btn("Русский",35,223,243,!Config.English,()=>{Config.English=false;DrawPage(0);});
   Btn("English",290,223,243,Config.English,()=>{Config.English=true;DrawPage(0);});
  }else if(i==1){
   Caption(L.T("Твой компьютер","Your computer"),67,49,30,paper);
   Caption("CPU     "+Hardware.Cpu,132,54,15,paper);
   Caption("GPU     "+Hardware.Gpu,190,54,15,paper);
   Caption(L.T("Доступные блоки зависят от устройств, драйверов и программ для чтения датчиков.","Available blocks depend on connected devices, drivers and sensor software."),256,72,15,soft);
  }else{
   Caption(L.T("Последние штрихи","Make it yours"),67,49,30,paper);
   Check(L.T("Открывать при наведении","Expand on hover"),131,Config.Hover,v=>Config.Hover=v);
   Check(L.T("Показывать виджет батарей на рабочем столе","Show the battery widget on the desktop"),173,Config.Widget,v=>Config.Widget=v);
   Check(L.T("Получать подписанные обновления с GitHub","Get signed updates from GitHub"),215,Config.Auto,v=>Config.Auto=v);
   Caption(L.T("Все параметры можно изменить позже через шестерёнку или значок в трее.","You can change these later using the gear or tray icon."),268,52,15,soft);
  }
  if(i>0)Btn(L.T("Назад","Back"),35,352,126,false,()=>DrawPage(page-1));
  AcceptButton=Btn(i==2?L.T("Начать","Finish"):L.T("Далее  ›","Continue  ›"),343,352,190,true,()=>{if(page<2)DrawPage(page+1);else DialogResult=DialogResult.OK;});
  ResumeLayout();
 }
}
}
