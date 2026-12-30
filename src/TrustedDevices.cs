using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Drawing;
namespace PeripheralBattery {
internal sealed partial class Host {
 const int IdleMinutes=30;
 readonly DateTime[] deviceSeen=new DateTime[4], writtenSeen=new DateTime[4];
 readonly bool[] deviceAway=new bool[4];
 static string SeenFile(int lane){return Path.Combine(folder,"last-contact-"+lane+".txt");}
 Result RenewalInfo(){
  bool ok=mobile&&linked&&remote!="";
  var header=serializer.Serialize(new {viewer=1,remote=ok?"https://"+remote+"/":""});
  return new Result(200,ok?header.Substring(0,header.Length-1)+MobileDetails(true)+"}":header);
 }
 void TouchControl(){accessUntil=DateTime.UtcNow.AddMinutes(IdleMinutes);}
 static void WritePair(int lane,string secret,long deadline){
  var dest=Ticket(lane);
  string next=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
  var bytes=ProtectedData.Protect(Encoding.ASCII.GetBytes(secret+"|"+deadline),null,DataProtectionScope.CurrentUser);
  File.WriteAllBytes(next,bytes);
  if(File.Exists(dest))File.Replace(next,dest,null);else File.Move(next,dest);
 }
 void RestoreDevices(){
  if(testing)return;
  for(int n=2;n<=3;n++){
   // Only migrate a currently valid ticket. Never re-enable an expired one.
   if(n==2?!HasPhone():!HasViewer())continue;
   try{
    var fields=File.ReadAllText(SeenFile(n)).Split('|');long stamp;
    if(fields.Length==3&&fields[0]==TicketStamp(Ticket(n))&&long.TryParse(fields[1],out stamp)&&stamp>0&&stamp<=DateTime.UtcNow.Ticks){
     writtenSeen[n]=new DateTime(stamp,DateTimeKind.Utc);deviceAway[n]=fields[2]=="wan";
    }
   }catch{}
  }
 }
 void DeviceContact(int lane,bool away,bool fresh=false){
  if(testing)return;
  var now=DateTime.UtcNow;
  bool save=fresh||deviceAway[lane]!=away||(now-writtenSeen[lane]).TotalSeconds>=60;
  deviceSeen[lane]=now;deviceAway[lane]=away;
  if(save)SaveSeen(lane);
 }
 void SaveSeen(int lane){
  if(testing||deviceSeen[lane]==DateTime.MinValue||deviceSeen[lane]==writtenSeen[lane])return;
  try{
   File.WriteAllText(SeenFile(lane),TicketStamp(Ticket(lane))+"|"+deviceSeen[lane].Ticks+"|"+(deviceAway[lane]?"wan":"lan"),Encoding.ASCII);
   writtenSeen[lane]=deviceSeen[lane];
  }catch{}
 }
 void RevokeDevice(int lane){
  if(lane!=2&&lane!=3)throw new ArgumentException();
  if(!testing)File.Delete(Ticket(lane));
  if(lane==2){
   valid[2]=0;sessions[2]="";used[2]=true;codes[2]="";ForgetTrust();RevokePlus();
  }else DropViewer();
  deviceSeen[lane]=writtenSeen[lane]=DateTime.MinValue;
  if(!testing)try{File.Delete(SeenFile(lane));}catch{}
  UpdateStatus();
 }
 string Describe(int lane){
  bool phone=lane==2;
  if(!(phone?HasPhone():HasViewer()))return "Нет привязки";
  var seen=deviceSeen[lane]>writtenSeen[lane]?deviceSeen[lane]:writtenSeen[lane];
  bool live=approved&&ShareSeconds()>0&&fromLaptop==!phone;
  string state=live?"Идёт управление":(DateTime.UtcNow-deviceSeen[lane]).TotalSeconds<10?"На связи":"Привязан";
  string mode=phone&&!AutoDesk()?"Подтверждение на ПК":"Без запроса на ПК";
  string last=seen==DateTime.MinValue?"После обновления подключений ещё не было":"Последняя связь  "+seen.ToLocalTime().ToString("dd.MM.yyyy  HH:mm")+(deviceAway[lane]?"  ·  Интернет":"  ·  Дома");
  return state+"  ·  "+mode+"\n"+last;
 }
 void DevicesPanel(){
  using(var f=new Form{Text="Доверенные устройства",ClientSize=new Size(572,385),Font=Font,ForeColor=Color.White,BackColor=BackColor,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false})
  using(var timer=new Timer{Interval=1000}){
   f.Controls.Add(new Label{Text="Доверенные устройства",Font=new Font("Segoe UI Semibold",23,GraphicsUnit.Pixel),Bounds=new Rectangle(22,16,520,42)});
   var labels=new Label[2];var buttons=new Button[2];
   for(int j=0;j<2;j++){
    int lane=j+2,y=73+j*111;
    string name=j==0?"Телефон  ·  Android":"Ноутбук  ·  Windows";
    var title=new Label{Text=name,ForeColor=C(0xbdfb77),Bounds=new Rectangle(24,y,363,26)};
    labels[j]=new Label{ForeColor=C(0xd5dce7),Bounds=new Rectangle(24,y+28,386,64)};
    var btn=buttons[j]=new Button{FlatStyle=FlatStyle.Flat,Text="Отозвать",Bounds=new Rectangle(427,y+11,120,40),BackColor=C(0x392631)};
    btn.Click+=(sender,args)=>{
     if(MessageBox.Show(f,"Завершить сеанс и удалить привязку? Для нового подключения понадобится код на этом ПК.",name,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
     try{RevokeDevice(lane);}catch{MessageBox.Show(f,"Не удалось удалить запись. Проверь доступ к папке настроек.","PC Dashboard");}
    };
    f.Controls.AddRange(new Control[]{title,labels[j],btn});
   }
   f.Controls.Add(new Label{Text="Привязка действует до отзыва. Экран отключается после 30 минут без управления. Просмотр и фоновые запросы таймер не сбрасывают.",ForeColor=C(0xa8b5c5),Bounds=new Rectangle(24,301,530,70)});
   Action refresh=()=>{labels[0].Text=Describe(2);labels[1].Text=Describe(3);buttons[0].Enabled=HasPhone();buttons[1].Enabled=HasViewer();};
   refresh();timer.Tick+=(s,e)=>refresh();timer.Start();f.ShowDialog(this);
  }
 }
}
}
