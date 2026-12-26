using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PeripheralBattery {
internal sealed partial class Host {
 // A new pairing writes a new DPAPI ticket. Permissions must not carry over.
 static string TrustFile {get{return Path.Combine(folder,"desk-pair.sha256");}}
 CheckBox trustBox;
 bool trustedPair;
 static string TicketStamp(string file){
  using(var sha=System.Security.Cryptography.SHA256.Create())
   return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-","");
 }
 bool HasPhone(){return !testing&&sessions[2].Length==64&&valid[2]>DateTime.UtcNow.Ticks;}
 bool AutoDesk(){return trustedPair&&HasPhone();}
 void TrustControls(){
  trustBox=new CheckBox{Bounds=new Rectangle(28,642,552,33),ForeColor=C(0xbdfb77),Text="Управление с этого телефона без запроса на ПК",TabStop=true};
  Controls.Add(trustBox);
  trustBox.Click+=(s,e)=>{
   bool enable=trustBox.Checked;
   try{
    if(enable){
     if(!HasPhone()||showing!=null||!InteractiveDesktop())throw new InvalidOperationException();
     File.WriteAllText(TrustFile,TicketStamp(Ticket(2)),Encoding.ASCII);
     trustedPair=true;
    }else{
     File.Delete(TrustFile);trustedPair=false;EndSharing();
    }
   }catch{MessageBox.Show("Не удалось изменить доступ. Проверь привязку телефона.","PC Dashboard");}
   SyncTrust();
  };
 }
 void RestoreTrust(){
  trustedPair=false;
  try{trustedPair=HasPhone()&&File.Exists(TrustFile)&&Equal(File.ReadAllText(TrustFile),TicketStamp(Ticket(2)));}catch{}
  SyncTrust();
 }
 void SyncTrust(){
  if(trustBox==null)return;
  trustBox.Checked=AutoDesk();trustBox.Enabled=HasPhone()&&showing==null;
  trustBox.ForeColor=trustBox.Checked?C(0xbdfb77):C(0xa8b5c5);
 }
 void ForgetTrust(){
  trustedPair=false;
  if(!testing)try{File.Delete(TrustFile);}catch{}
  SyncTrust();
 }
 [DllImport("user32.dll")]static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
 [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desktop);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder buffer,int bytes,out int required);
 static bool InteractiveDesktop(){
  IntPtr desk=OpenInputDesktop(0,false,1);
  if(desk==IntPtr.Zero)return false;
  try{
   var name=new StringBuilder(128);int required;
   return GetUserObjectInformation(desk,2,name,name.Capacity*2,out required)&&String.Equals(name.ToString(),"Default",StringComparison.OrdinalIgnoreCase);
  }finally{CloseDesktop(desk);}
 }
 sealed class ShareIndicator:Form{
  protected override bool ShowWithoutActivation {get{return true;}}
 }
 bool StartTrustedDesk(bool roaming){
  if(!(fromLaptop?HasViewer():AutoDesk())||!InteractiveDesktop()||showing!=null)return false;
  var f=new ShareIndicator{Text="Desktop Island · "+ControllerLabel(),TopMost=true,FormBorderStyle=FormBorderStyle.FixedToolWindow,MaximizeBox=false,MinimizeBox=false,ClientSize=new Size(398,57),StartPosition=FormStartPosition.Manual,BackColor=BackColor,ForeColor=Color.White,Font=Font};
  var area=Screen.PrimaryScreen.WorkingArea;
  f.Location=new Point(area.Right-f.Width-10,area.Bottom-f.Height-10);
  shareTime=new Label{Bounds=new Rectangle(10,4,256,48)};
  var stop=new Button{Text="Остановить",Bounds=new Rectangle(272,8,116,40),FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(60,40,49)};
  f.Controls.AddRange(new Control[]{shareTime,stop});
  stop.Click+=(s,e)=>EndSharing();
  f.FormClosed+=(s,e)=>{if(showing==f)EndSharing();};
  showing=f;shareMessage="";approved=true;
  TouchControl();
  try{
   SystemEvents.SessionSwitch+=OnSession;f.Show();ShareTick();
   return approved;
  }catch{EndSharing();return false;}
 }

 Form showing; Label shareTime;
 DateTime accessUntil,requestUntil,askAfter,pictureAt;
 bool approved,picking;
 string shareMessage="",fileLabel="";
 byte[] offered;
 MemoryStream incoming;
 int incomingSize;
 const int Limit=8*1024*1024;
 int ShareSeconds(){return approved?(int)SecondsLeft(accessUntil):showing!=null?-1:0;}
 void EndSharing(){
  fromLaptop=false;viewerSession="";pictureAt=DateTime.MinValue;
  approved=false;accessUntil=DateTime.MinValue;requestUntil=DateTime.MinValue;
  var f=showing;showing=null;
  if(f!=null){SystemEvents.SessionSwitch-=OnSession;f.Dispose();}
  offered=null;fileLabel="";
  if(incoming!=null){incoming.Dispose();incoming=null;}
 }
 void OnSession(object sender,SessionSwitchEventArgs e){
  if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.ConsoleDisconnect||e.Reason==SessionSwitchReason.SessionLogoff)EndSharing();
 }
 bool RequestSharing(bool roaming){
  if(showing!=null||pairWindow!=null||DateTime.UtcNow<askAfter||testing)return false;
  if(!HasPhone()||!InteractiveDesktop())return false;
  if(AutoDesk())return StartTrustedDesk(roaming);
  askAfter=DateTime.UtcNow.AddSeconds(35);
  requestUntil=DateTime.UtcNow.AddSeconds(45);shareMessage="";
  var f=new Form{Text="Desktop Island · Доступ с телефона",TopMost=true,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ClientSize=new Size(490,227),StartPosition=FormStartPosition.CenterScreen,BackColor=BackColor,ForeColor=Color.White,Font=Font};
  var label=new Label{Bounds=new Rectangle(22,18,448,118),Text="Запрос с привязанного телефона "+(roaming?"через интернет":"из домашней сети")+".\n\nРазрешить видеть основной экран, управлять мышью и клавиатурой, обмениваться текстом и выбранными файлами? Отключение после 30 минут бездействия."};
  var yes=new Button{Text="Разрешить",Bounds=new Rectangle(22,160,230,44),FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(51,66,61)};
  var no=new Button{Text="Отклонить",Bounds=new Rectangle(266,160,200,44),FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(60,40,49)};
  showing=f;shareTime=label;
  f.Controls.AddRange(new Control[]{label,yes,no});f.CancelButton=no;no.Click+=(s,e)=>EndSharing();
  f.FormClosed+=(s,e)=>{if(showing==f)EndSharing();};
  yes.Click+=(s,e)=>{
   if(showing!=f||SecondsLeft(requestUntil)==0)return;
   approved=true;TouchControl();
   f.FormBorderStyle=FormBorderStyle.FixedToolWindow;f.ClientSize=new Size(365,57);
   label.Bounds=new Rectangle(10,4,232,48);no.Bounds=new Rectangle(244,8,110,40);no.Text="Остановить";yes.Visible=false;
   var area=Screen.PrimaryScreen.WorkingArea;f.Location=new Point(area.Right-f.Width-10,area.Bottom-f.Height-10);ShareTick();
  };
  SystemEvents.SessionSwitch+=OnSession;f.Show();f.Activate();no.Focus();return true;
 }
 void ShareTick(){
  if(!approved){if(SecondsLeft(requestUntil)==0)EndSharing();return;}
  int remain=ShareSeconds();
  if(!HasController()||!InteractiveDesktop()||remain<=0||showing==null||showing.IsDisposed||!showing.Visible||showing.WindowState==FormWindowState.Minimized){EndSharing();return;}
  shareTime.Text=ControllerLabel()+" · "+(remain/60)+":"+(remain%60).ToString("00")+"\nДо отключения без действий";
 }
 [DllImport("user32.dll")]static extern void mouse_event(uint flags,uint dx,uint dy,int data,UIntPtr info);
 [DllImport("user32.dll")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr info);
 static void PressSingle(byte key){keybd_event(key,0,0,UIntPtr.Zero);keybd_event(key,0,2,UIntPtr.Zero);}
 static void Chord(byte key){keybd_event(17,0,0,UIntPtr.Zero);PressSingle(key);keybd_event(17,0,2,UIntPtr.Zero);}
 static string Decode(string data){return Encoding.UTF8.GetString(Convert.FromBase64String(data));}
 void SelectFile(bool save){
  picking=true;var f=showing;
  BeginInvoke(new Action(()=>{
   try{
    if(f==null||f!=showing||ShareSeconds()<=0)return;
    using(FileDialog dialog=save?(FileDialog)new SaveFileDialog{FileName="С телефона.bin",OverwritePrompt=true,Title="Куда сохранить файл с телефона?"}:new OpenFileDialog{Title="Выбери файл для передачи на телефон",CheckFileExists=true}){
     if(dialog.ShowDialog(f)!=DialogResult.OK||ShareSeconds()<=0||f!=showing)return;
     if(save){
      if(incoming==null||incoming.Length!=incomingSize)return;
      using(var stream=new FileStream(dialog.FileName,FileMode.CreateNew,FileAccess.Write))incoming.WriteTo(stream);
      shareMessage="Сохранено на ПК";incoming.Dispose();incoming=null;
     }else{
      using(var stream=File.OpenRead(dialog.FileName)){
       if(stream.Length>Limit||stream.Length==0){shareMessage="Выбери файл до 8 МиБ";return;}
       using(var ms=new MemoryStream()){stream.CopyTo(ms);offered=ms.ToArray();}
      }
      fileLabel=Path.GetFileName(dialog.FileName);shareMessage="Файл готов";
     }
    }
   }catch{shareMessage="Ошибка файла. Выбери новое имя.";}finally{picking=false;}
  }));
 }
 Result Desk(string input){
  if(!approved||ShareSeconds()<=0||showing==null||!showing.Visible||testing)return new Result(403);
  if(!HasController()||!InteractiveDesktop()){EndSharing();return new Result(403);}
  if(input=="end"){EndSharing();return new Result(200);}
  if(picking)return new Result(409);
  var parts=input.Split(new[]{'='},2);var op=parts[0];var arg=parts.Length==2?parts[1]:"";
  var area=Screen.PrimaryScreen.Bounds;
  try{
   int pos;
   switch(op){
    case "picture":case "live":case "wide":return ScreenJpeg(area,op);
    case "ping":return Json(new {seconds=ShareSeconds()});
    case "enter":PressSingle(13);break;case "backspace":PressSingle(8);break;case "tabkey":PressSingle(9);break;
    case "left":PressSingle(37);break;case "up":PressSingle(38);break;case "right":PressSingle(39);break;case "down":PressSingle(40);break;
    case "move":case "tap":case "righttap":{
     var pair=arg.Split(',');int x,y;if(pair.Length!=2||!int.TryParse(pair[0],out x)||!int.TryParse(pair[1],out y))return new Result(400);
     var point=Cursor.Position;
     if(op!="move"){
      if(x<0||x>10000||y<0||y>10000)return new Result(400);
      point=new Point(area.Left+(area.Width-1)*x/10000,area.Top+(area.Height-1)*y/10000);
     }else point.Offset(Math.Max(-600,Math.Min(600,x)),Math.Max(-600,Math.Min(600,y)));
     Cursor.Position=point;if(op!="move"&&!showing.Bounds.Contains(point))mouse_event(op=="righttap"?24u:6u,0,0,0,UIntPtr.Zero);break;}
    case "click":if(!showing.Bounds.Contains(Cursor.Position))mouse_event(arg=="right"?24u:6u,0,0,0,UIntPtr.Zero);break;
    case "scroll":mouse_event(2048,0,0,arg=="up"?120:-120,UIntPtr.Zero);break;
    case "prev":PressSingle(33);break;case "next":PressSingle(34);break;case "start":PressSingle(116);break;
    case "esc":PressSingle(27);break;case "tab":Chord(9);break;case "lefttab":Chord(33);break;
    case "paste":case "text":{
     string value=Decode(arg);if(value.Length==0||value.Length>12000)return new Result(400);
     Clipboard.SetText(value);if(op=="paste")Chord(86);break;}
    case "clip":TouchControl();return Json(new {text=new string(Clipboard.GetText().Take(12000).ToArray())});
    case "pick":offered=null;fileLabel="";SelectFile(false);break;
    case "get":
     if(offered==null||!int.TryParse(arg,out pos)||pos<0||pos>=offered.Length)return new Result(400);
     return new Result(200,offered.Skip(pos).Take(65536).ToArray(),"application/octet-stream");
    case "begin":
     if(!int.TryParse(arg,out pos)||pos<1||pos>Limit)return new Result(400);
     if(incoming!=null)incoming.Dispose();incomingSize=pos;incoming=new MemoryStream();shareMessage="Приём на ПК";break;
    case "part":{
     int split=arg.IndexOf(':');
     if(incoming==null||split<1||!int.TryParse(arg.Substring(0,split),out pos)||pos!=incoming.Length)return new Result(409);
     byte[] block=Convert.FromBase64String(arg.Substring(split+1));if(incoming.Length+block.Length>incomingSize)return new Result(400);
     incoming.Write(block,0,block.Length);break;}
    case "save":if(incoming==null||incoming.Length!=incomingSize)return new Result(409);SelectFile(true);break;
    default:return new Result(404);
   }
   TouchControl();
   return new Result(200);
  }catch{return new Result(409);}
 }
}
}