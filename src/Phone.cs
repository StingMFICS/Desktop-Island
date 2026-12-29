using System;
using System.Windows.Forms;
using System.Linq;

namespace PeripheralBattery {
internal sealed partial class Island {
 Host phone;
 System.Threading.Mutex phoneLock;
 string phoneError="";
 internal bool NeedsTunnelLogin{get{return phone!=null&&phone.SignInRequired;}}
 internal void PhoneStateChanged(Host sender,bool warn){
  if(phone!=sender||IsDisposed||Disposing)return;
  if(options!=null&&!options.IsDisposed&&options.section==7)options.UpdatePhoneLabels();
  if(warn)Note("\uE774","Dashboard",L.T("Войди в Dev Tunnels на ПК","Sign in to Dev Tunnels on PC"),"");
  if(SettingsChanged!=null)SettingsChanged();
 }
 internal void StartPhone(){
  if(!Config.Phone||phone!=null)return;
  phoneError="";
  try{
   bool available;
   phoneLock=new System.Threading.Mutex(false,@"Local\PCDashboardServer",out available);
   if(!available)throw new System.Net.Sockets.SocketException(10048);
   phone=new Host(false,new Bridge(sound,player,metrics));
   phone.Attach(this,metrics);
   phone.Start();phone.InitWake();
  }catch(Exception e){
   StopPhone();
   phoneError=e is System.Net.Sockets.SocketException
    ?L.T("Порт 47321 занят. Закрой отдельный Dashboard и повтори запуск.","Port 47321 is busy. Close standalone Dashboard and try again.")
    :L.T("Не удалось запустить пульт. Проверь настройки сети.","Unable to start the remote. Check network settings.");
  }
 }
 internal object[] Peripherals(){
  return devices.Select(d=>(object)new {name=d.Name,label=d.Label,level=d.Battery.Level??-1,charging=d.Battery.Charging,stale=d.Battery.Stale,
    forecast=forecasts==null?"":forecasts.Forecast(d),trend=BatteryTrend(d)}).ToArray();
 }
 readonly System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<int>> trends=new System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<int>>();
 internal readonly System.Collections.Generic.Queue<string> deviceEvents=new System.Collections.Generic.Queue<string>();
 int[] BatteryTrend(DeviceReading d){
  System.Collections.Generic.List<int> v;
  if(!trends.TryGetValue(d.Key,out v))trends[d.Key]=v=new System.Collections.Generic.List<int>();
  int level=d.Battery.Level??-1;
  if(!d.Battery.Stale&&level>=0&&(v.Count==0||v.Last()!=level)){v.Add(level);if(v.Count>24)v.RemoveAt(0);}
  return v.ToArray();
 }
 internal void TrackDevices(System.Collections.Generic.List<DeviceReading> current){
  foreach(var device in current)BatteryTrend(device);
  foreach(var d in devices.Where(x=>!current.Any(y=>x.Key==y.Key))){
   deviceEvents.Enqueue(DateTime.Now.ToString("HH:mm")+"  "+d.Name+" · связь потеряна");
   while(deviceEvents.Count>8)deviceEvents.Dequeue();
  }
 }
 internal bool NightActive{get{return night;}}
 void StopPhone(){
  var host=phone;phone=null;
  if(host!=null)host.Dispose();
  if(phoneLock!=null){phoneLock.Dispose();phoneLock=null;}
  if(!IsDisposed&&!Disposing&&SettingsChanged!=null)SettingsChanged();
 }
 internal void OpenPhone(){
  if(!Config.Phone){OpenSettings(7);return;}
  StartPhone();
  if(phone!=null)phone.Display();
  else MessageBox.Show(phoneError,"Desktop Island");
 }
 void SetPhone(bool value){
  Config.Phone=value;Config.Save();phoneError="";
  if(value)StartPhone();else StopPhone();
 }
 void RestartPhone(){
  StopPhone();OpenPhone();
 }
}
}
