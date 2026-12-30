using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
namespace PeripheralBattery {
internal sealed partial class Island {
 const string blocks="PVFHDT";
 string order=blocks,hidden="T";
 bool bounce=true,recording=true;
 long tabBegin=-1000;int tabDirection;float tabShift;
 static float Spring(double t){
  if(t>=1)return 1;
  double phase=t*8.6;
  return (float)(1-Math.Exp(-7*t)*(Math.Cos(phase)+7/8.6*Math.Sin(phase)));
 }
 static string TitleOf(char c){return new[]{L.T("Плеер и аудиовыход","Player and audio output"),L.T("Громкость","Volume"),L.T("Охлаждение и подсветка","Cooling and lighting"),"Happ VPN",L.T("Заряд устройств","Device batteries"),L.T("Температуры CPU и GPU","CPU and GPU temperatures")}[blocks.IndexOf(c)];}
 bool Available(char id){
  if(id=='F')return CoolingProfiles.Present;
  if(id=='T')return HasTemps;
  if(id=='H')return Hardware.Happ;
  if(id=='D')return devices.Count>0;
  if(id=='V')return Hardware.Audio;
  return true;
 }
 bool ShownBlock(char id){
  if(id=='P'&&!order.Any(c=>Available(c)&&!hidden.Contains(c)))return true;
  return Available(id)&&hidden.IndexOf(id)<0;
 }
 int BlockY(char id){
  int y=53;
  foreach(char c in order){
   if(!ShownBlock(c))continue;
   if(c==id)return y;
   y+=c=='P'?(Media?148:76):c=='V'?44:c=='F'?FanBlockHeight:c=='H'?70:c=='D'?Math.Max(47,RowCount*48+9):54;
  }
  return id=='!'?y:-2000;
 }
 void MoveBlock(char id,int by){
  int from=order.IndexOf(id),to=from+by;
  if(from<0||to<0||to>=order.Length)return;
  order=order.Remove(from,1).Insert(to,id.ToString());Save();
 }
 bool EnableBlock(char id,bool show){
  string next=hidden.Replace(id.ToString(),"")+(show?"":id.ToString());
  if(next.Length>=blocks.Length)return false;
  hidden=next;Save();return true;
 }
 void ReadExtra(string[] v){
  if(v.Length<14)return;
  if(v[8].Length==blocks.Length&&blocks.All(c=>v[8].Contains(c)))order=v[8];
  else if(v[8].Length==5&&"PVHDT".All(c=>v[8].Contains(c)))order=v[8].Insert(v[8].IndexOf('V')+1,"F");
  if(v[9].Length<blocks.Length&&v[9].All(c=>blocks.Contains(c)))hidden=v[9];
  bounce=v[10]=="1";recording=v[11]=="1";
  int n;
  if(int.TryParse(v[12],out n)&&n>=1&&n<=100)nightLight=n;
  if(int.TryParse(v[13],out n)&&n>=0&&n<=100)nightSound=n;
 }
 System.Threading.EventWaitHandle settingsEvent;
 void StartV3(){
  CoolingTray.Start(this);
  try{settingsEvent=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\DesktopIslandSettings");}catch{}
  ResumeNight();
  samples.Interval=5000;samples.Tick+=(s,e)=>Collect();
  if(recording){metrics.Sensors();samples.Start();}
 }
 void DisposeV3(){
  CoolingTray.End(this);
  if(settingsEvent!=null)settingsEvent.Dispose();
  if(options!=null&&!options.IsDisposed)options.Dispose();
  ClearClips();samples.Dispose();
  if(night&&!nightBusy){
   try{if(oldLight>=0&&Math.Abs(Brightness.Set(oldLight)-oldLight)<=1)oldLight=-1;}catch{}
   if(oldVolume>=0&&sound.RestoreVolume(oldDevice,oldVolume))oldVolume=-1;
   SaveNight();
  }
 }
 bool night,nightBusy;int nightLight=25,nightSound=20,oldLight=-1,oldVolume=-1;
 string oldDevice="",nightStatus="";
 string NightFile{get{return Path.Combine(Path.GetDirectoryName(prefs),"night-restore.ini");}}
 public string NightLabel{get{return QuietScene.Shared.Active?L.T("Вернуть настройки до тихой ночи","Restore before quiet night"):nightBusy?L.T("Переключение…","Switching…"):night?L.T("Выключить ночной режим","Turn off night mode"):L.T("Включить ночной режим","Turn on night mode");}}
 bool SaveNight(){
  try{
   if(oldLight<0&&oldVolume<0){if(File.Exists(NightFile))File.Delete(NightFile);return true;}
   Directory.CreateDirectory(Path.GetDirectoryName(prefs));
   File.WriteAllLines(NightFile,new[]{oldLight.ToString(),oldVolume.ToString(),oldDevice});return true;
  }catch{return false;}
 }
 void ResumeNight(){
  if(!File.Exists(NightFile))return;
  try{
   var v=File.ReadAllLines(NightFile);
   int light=int.Parse(v[0]),vol=int.Parse(v[1]);
   if(light< -1||vol< -1||light>100||vol>100||v.Length!=3)return;
   oldDevice=v[2];oldLight=light;oldVolume=vol;night=true;nightStatus=L.T("Можно вернуть сохранённые значения.","Previous levels can be restored.");
  }catch{}
 }
 void NightInfo(string message){
  nightStatus=message;draw=true;
  if(options!=null&&!options.IsDisposed)options.RefreshNight();
  if(SettingsChanged!=null)SettingsChanged();
 }
 public async void NightSwitch(){
  if(nightBusy||QuietScene.Shared.Busy)return;
  if(QuietScene.Shared.Active){SwitchQuiet(false);return;}
  bool restore=night;
  nightBusy=true;NightInfo(L.T("Проверяю монитор и аудиовыход…","Checking display and audio output…"));
  string status="";
  try{
   if(!restore){
    int light=await Task.Run(()=>Brightness.Get());if(IsDisposed)return;
    sound.CheckDevice();sound.Read();
    if(light<0||sound.Volume<0){status=L.T("Недоступен монитор или звук. Значения сохранены без изменений.","Display or audio unavailable. Nothing changed.");return;}
    oldLight=light;oldVolume=sound.Volume;oldDevice=sound.Id;
    if(!SaveNight()){oldLight=oldVolume=-1;status=L.T("Не удалось сохранить исходные настройки.","Could not save current levels.");return;}
    night=true;
    int target=Math.Min(light,nightLight);
    int actual=await Task.Run(()=>Brightness.Set(target));if(IsDisposed)return;
    sound.CheckDevice();sound.Read();
    if(Math.Abs(actual-target)<=1&&actual>=0&&oldDevice==sound.Id){
     sound.Set(nightSound);
     if(sound.Volume>=0&&Math.Abs(sound.Volume-nightSound)<=1){status=L.T("Яркость ","Brightness ")+actual+L.T("%   ·   Громкость ","%   ·   Volume ")+sound.Volume+"%";return;}
    }
    status=L.T("Включить не удалось. ","Could not enable. ");
   }
   if(oldLight>=0){
    int before=oldLight;
    int actual=await Task.Run(()=>Brightness.Set(before));if(IsDisposed)return;
    if(actual>=0&&Math.Abs(actual-before)<=1)oldLight=-1;
   }
   if(oldVolume>=0&&sound.RestoreVolume(oldDevice,oldVolume))oldVolume=-1;
   night=oldLight>=0||oldVolume>=0;SaveNight();
   status+=night?L.T("Возврат не завершён. Проверь устройства и повтори.","Restore incomplete. Check your devices and try again."):L.T("Прежние значения восстановлены.","Previous levels restored.");
  }catch{status=L.T("Ошибка связи с устройством. Попробуй ещё раз.","Device communication failed. Try again.");}
  finally{
   nightBusy=false;
   if(!IsDisposed){
    NightInfo(status);
    if(panel&&tab!=5){panel=pinned=false;}
    Note("\uE708",night?L.T("Ночной режим","Night mode"):"Desktop Island",status,"");
   }
  }
 }
}
}
