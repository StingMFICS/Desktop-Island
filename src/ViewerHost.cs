using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Linq;
namespace PeripheralBattery {
internal sealed partial class Host {
 string viewerKey="",viewerPin="",viewerSession="";
 long viewerUntil;
 int viewerFailures;
 DateTime viewerDeadline,viewerActive;
 Form pairWindow;
 Label pairStatus;
 bool fromLaptop;
 bool HasViewer(){return !testing&&viewerKey.Length==64&&DateTime.UtcNow.Ticks<viewerUntil;}
 bool HasController(){return fromLaptop?HasViewer():HasPhone();}
 string ControllerLabel(){return fromLaptop?"Ноутбук":"Телефон";}
 void RestoreViewer(){
  if(testing)return;
  try{
   var data=Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Ticket(3)),null,DataProtectionScope.CurrentUser)).Split('|');
   if(data.Length==2&&data[0].Length==64&&long.TryParse(data[1],out viewerUntil)&&viewerUntil>DateTime.UtcNow.Ticks)viewerKey=data[0];
  }catch{}
 }
 void DropViewer(){
  if(fromLaptop)EndSharing();
  viewerKey=viewerPin=viewerSession="";viewerUntil=0;
  if(!testing)try{File.Delete(Ticket(3));}catch{File.WriteAllBytes(Ticket(3),new byte[0]);}
  if(pairStatus!=null)pairStatus.Text="Доступ ноутбука отозван";
 }
 void LaptopPair(){
  if(testing||showing!=null||pairWindow!=null||!InteractiveDesktop()||!local){
   MessageBox.Show("Для привязки нужна локальная сеть и завершённый сеанс управления.","Desktop Viewer");return;
  }
  using(var f=new Form{Text="Desktop Viewer  ·  Ноутбук Windows",ClientSize=new Size(508,340),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterParent,BackColor=BackColor,ForeColor=Color.White,Font=Font}){
   var info=new Label{Bounds=new Rectangle(22,16,468,120),Text="Доступ до отзыва, дома и через интернет. Экран отключается через 30 минут бездействия. Новый ноутбук заменит предыдущий. Не передавай код другим.\n\nIP   "+ip+"      Отпечаток   "+Fingerprint()};
   pairStatus=new Label{Bounds=new Rectangle(22,143,462,64),ForeColor=C(0xbdfb77),TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Segoe UI Semibold",17,GraphicsUnit.Pixel)};
   pairStatus.Text=HasViewer()?"Ноутбук привязан до отзыва":"На ноутбуке открой DesktopViewer.exe";
   var create=new Button{Bounds=new Rectangle(22,218,226,46),FlatStyle=FlatStyle.Flat,Text="Получить код",ForeColor=Color.Black,BackColor=C(0xbdfb77)};
   var revoke=new Button{Bounds=new Rectangle(260,218,224,46),FlatStyle=FlatStyle.Flat,Text="Отозвать доступ"};
   var footer=new Label{Bounds=new Rectangle(22,276,464,48),ForeColor=C(0xa8b5c5),Text="Первое подключение — в домашней сети. Для интернета нужен активный приватный туннель и временный ключ."};
   create.Click+=(s,e)=>{viewerPin=NewPin();viewerFailures=0;viewerDeadline=DateTime.UtcNow.AddMinutes(3);pairStatus.Text="Код на 3 минуты     "+viewerPin.Insert(4," ");};
   revoke.Click+=(s,e)=>DropViewer();
   f.Controls.AddRange(new Control[]{info,pairStatus,create,revoke,footer});
   pairWindow=f;
   try{f.ShowDialog(this);}finally{viewerPin="";pairStatus=null;pairWindow=null;}
  }
 }
 void ViewerPulse(){
  if(viewerPin!=""&&(DateTime.UtcNow>=viewerDeadline||!InteractiveDesktop())){
   viewerPin="";if(pairStatus!=null)pairStatus.Text="Код истёк";
  }
  if(fromLaptop&&DateTime.UtcNow>viewerActive.AddSeconds(25))EndSharing();
 }
 Result ViewerApi(string route,string credential,string input,string external){
  bool away=external!="";
  var now=DateTime.UtcNow;
  if(testing)return new Result(403);
  if(route=="/pair"){
   if(away||pairWindow==null||!pairWindow.Visible||viewerPin==""||now>=viewerDeadline||viewerFailures>=5||!InteractiveDesktop()||showing!=null)return new Result(403);
   if(!Equal(input,viewerPin)){
    if(++viewerFailures>=5){viewerPin="";pairStatus.Text="Слишком много попыток. Получи новый код.";}
    return new Result(403);
   }
   string key=RandomValue(32);long until=DateTime.MaxValue.Ticks;
   try{WritePair(3,key,until);}catch{return new Result(409);}
   viewerKey=key;viewerUntil=until;DeviceContact(3,false,true);viewerPin="";pairStatus.Text="Ноутбук привязан · код использован";pairWindow.Close();
   return Json(new {token=viewerKey});
  }
  if(!HasViewer()||!Equal(credential,away?MobileProof(viewerKey,external):viewerKey))return new Result(401);
  if(route=="/logout"){try{RevokeDevice(3);return new Result(200);}catch{return new Result(409);}}
  if(route=="/status"&&input=="renew")return RenewalInfo();
  DeviceContact(3,away);
  if(route=="/status"){
   bool internet=mobile&&linked&&remote!="";
   var text=serializer.Serialize(new {viewer=1,idleMinutes=IdleMinutes,remote=internet?"https://"+remote+"/":"",busy=showing!=null});
   return new Result(200,internet?text.Substring(0,text.Length-1)+MobileDetails(input=="grant")+"}":text);
  }
  if(route!="/act")return new Result(403);
  if(input=="begin"){
   if(editingFolders||showing!=null||pairWindow!=null||!InteractiveDesktop())return new Result(409);
   if(Visible)Hide();
   fromLaptop=true;viewerActive=now;
   if(!StartTrustedDesk(away)){fromLaptop=false;return new Result(409);}
   viewerSession=RandomValue(16);
   return Json(new {id=viewerSession,seconds=ShareSeconds(),idleMinutes=IdleMinutes,fastFrames=true});
  }
  if(!fromLaptop||input.Length<34||input[32]!=':'||!Equal(input.Substring(0,32),viewerSession))return new Result(403);
  string cmd=input.Substring(33);
  switch(cmd.Split('=')[0]){
   case "av":case "files":case "begin":case "part":case "live":case "wide":case "swift":case "point":case "tap":case "righttap":case "scroll":case "paste":case "end":case "ping":
   case "enter":case "esc":case "backspace":case "up":case "down":case "left":case "right":case "next":case "prev":case "tabkey":
    viewerActive=now;return Desk(cmd);
   default:return new Result(403);
  }
 }
 static readonly ImageCodecInfo jpgEncoder=ImageCodecInfo.GetImageEncoders().First(x=>x.FormatID==ImageFormat.Jpeg.Guid);
 Result ScreenJpeg(Rectangle area,string mode){
  if(DateTime.UtcNow<pictureAt)return new Result(429);
  pictureAt=DateTime.UtcNow.AddMilliseconds(mode=="picture"?700:mode=="wide"?86:50);
  using(var bmp=new Bitmap(area.Width,area.Height,PixelFormat.Format24bppRgb))
  using(var canvas=Graphics.FromImage(bmp))
  using(var ms=new MemoryStream()){
   canvas.CopyFromScreen(area.Location,Point.Empty,area.Size);
   var p=Cursor.Position;
   if(area.Contains(p))Cursors.Arrow.Draw(canvas,new Rectangle(p.X-area.X,p.Y-area.Y,24,24));
   int max=mode=="wide"?1600:mode=="picture"?1120:mode=="swift"?896:1024;
   double ratio=Math.Min(1.0,max/(double)Math.Max(bmp.Width,bmp.Height));
   using(var thumb=new Bitmap(Math.Max(1,(int)(bmp.Width*ratio)),Math.Max(1,(int)(bmp.Height*ratio)),PixelFormat.Format24bppRgb))
   using(var opts=new EncoderParameters(1)){
    using(var g=Graphics.FromImage(thumb)){g.DrawImage(bmp,0,0,thumb.Width,thumb.Height);}
    opts.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,mode=="swift"?46L:mode=="live"?53L:76L);
    thumb.Save(ms,jpgEncoder,opts);
   }
   if(!HasController()||ShareSeconds()<=0||!InteractiveDesktop())return new Result(403);
   return new Result(200,ms.ToArray(),"image/jpeg");
  }
 }
}
}
