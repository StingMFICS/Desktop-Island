using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Linq;

[assembly:System.Reflection.AssemblyProduct("Desktop Viewer")]
[assembly:System.Reflection.AssemblyTitle("Desktop Viewer")]
[assembly:System.Reflection.AssemblyFileVersion("1.3.0.0")]
namespace DesktopViewer {
internal sealed class RequestError:Exception {
 internal int Code;
 public RequestError(int code):base("HTTP "+code){Code=code;}
}
internal sealed class Link {
 public string Ip="",Pin="",Key="",Url="",Grant="";
 public long Until;
 static readonly string store=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DesktopViewer","host.bin");
 public static Link Load(){
  try{return new JavaScriptSerializer().Deserialize<Link>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(store),null,DataProtectionScope.CurrentUser)));}catch{return new Link();}
 }
 public void Save(){
  Directory.CreateDirectory(Path.GetDirectoryName(store));
  var text=new JavaScriptSerializer().Serialize(this);
  File.WriteAllBytes(store,ProtectedData.Protect(Encoding.UTF8.GetBytes(text),null,DataProtectionScope.CurrentUser));
 }
 public static void Forget(){File.Delete(store);}
 public static bool Local(string value){
  IPAddress ip;if(!IPAddress.TryParse(value,out ip)||ip.ToString()!=value)return false;
  byte[] b=ip.GetAddressBytes();
  return b.Length==4&&(b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31);
 }
 internal static bool Tunnel(string url){return Regex.IsMatch(url??"",@"\Ahttps://[a-z0-9-]+-47321\.[a-z0-9-]+\.devtunnels\.ms/\z");}
 public bool Ready {get{return Local(Ip)&&Regex.IsMatch(Key,@"\A[A-F0-9]{64}\z")&&Regex.IsMatch(Pin,@"\A[A-F0-9]{64}\z");}}
 public bool OnlineKey {get{return Tunnel(Url)&&Until>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+30&&Regex.IsMatch(Grant,@"\A[a-zA-Z0-9._-]{64,4096}\z");}}
 static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","");}
 public static string Digest(byte[] b){using(var h=SHA256.Create())return Hex(h.ComputeHash(b));}
 internal string Proof(){
  using(var h=new HMACSHA256(Encoding.ASCII.GetBytes(Key)))return Hex(h.ComputeHash(Encoding.ASCII.GetBytes("PC Dashboard/"+Url)));
 }
 public async Task<byte[]> Fetch(bool away,string path,string input){
  bool first=path=="identity";
  if(!Local(Ip)||away&&(!OnlineKey||first||path=="pair"))throw new InvalidOperationException();
  string address=away?Url:(first?"http://":"https://")+Ip+":47321/";
  var req=(HttpWebRequest)WebRequest.Create(address+path);
  req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=away&&path=="act"&&(input.Contains(":av=")||input.EndsWith(":live")||input.EndsWith(":wide")||input.EndsWith(":swift"));req.Method=first?"GET":"POST";
  req.ServicePoint.Expect100Continue=false;
  if(!first){
   if(!away){
    string expected=Pin;
    req.ServerCertificateValidationCallback=(s,c,chain,error)=>c!=null&&expected==Digest(c.GetRawCertData());
   }else req.Headers["X-Tunnel-Authorization"]="tunnel "+Grant;
   req.Headers["X-Desktop-Island"]=away?"viewer-remote":"viewer";
   if(path!="pair")req.Headers["X-Device-Key"]=away?Proof():Key;
   req.ContentType="text/plain";
  }
  using(var timer=new CancellationTokenSource(away?8500:3200))
  using(timer.Token.Register(req.Abort)){
   try{
    if(!first){
     byte[] bytes=Encoding.UTF8.GetBytes(input);req.ContentLength=bytes.Length;
     using(var stream=await req.GetRequestStreamAsync().ConfigureAwait(false))await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);
    }
    using(var resp=(HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false)){
     if(resp.StatusCode!=HttpStatusCode.OK)throw new RequestError((int)resp.StatusCode);
     int max=first?8192:2097152;
     if(resp.ContentLength>max)throw new IOException();
     using(var data=new MemoryStream())using(var stream=resp.GetResponseStream()){
      byte[] buf=new byte[32768];int n;
      while((n=await stream.ReadAsync(buf,0,buf.Length).ConfigureAwait(false))>0){if(data.Length+n>max)throw new IOException();data.Write(buf,0,n);}
      return data.ToArray();
     }
    }
   }catch(WebException e){
    using(var resp=e.Response as HttpWebResponse){if(resp!=null)throw new RequestError((int)resp.StatusCode);}
    throw;
   }
  }
 }
 public sealed class Info {
  public string token{get;set;}public string remote{get;set;}public string grant{get;set;}
  public long expires{get;set;}public bool pendingKey{get;set;}public int viewer{get;set;}
  public bool fastFrames{get;set;}public string id{get;set;}public int seconds{get;set;}public int idleMinutes{get;set;}
 }
 public async Task<Info> Json(bool away,string path,string cmd){
  return new JavaScriptSerializer().Deserialize<Info>(Encoding.UTF8.GetString(await Fetch(away,path,cmd)));
 }
 public async Task Pair(string fingerprint,string code){
  Pin=Digest(await Fetch(false,"identity",""));
  if(!String.Equals(Pin.Substring(0,12),fingerprint,StringComparison.OrdinalIgnoreCase))throw new ApplicationException("Отпечаток не совпадает. Код не отправлен.");
  Key=(await Json(false,"pair",code)).token;
  if(!Ready)throw new InvalidDataException();
  Save();
 }
 public async Task<bool> Route(){
  Info snapshot=null;
  try{snapshot=await Json(false,"status","grant");}
  catch(Exception e){
   if(!OnlineKey){
    if(e is RequestError)throw;
    throw new ApplicationException("ПК недоступен дома. Для продления интернет-ключа подключись по Wi-Fi.");
   }
  }
  if(snapshot==null){
   snapshot=await Json(true,"status","grant");
   if(snapshot.viewer!=1)throw new InvalidDataException();
   Renew(snapshot);return true;
  }
  if(snapshot.viewer!=1)throw new ApplicationException("На основном ПК требуется Desktop Island 5.3.");
  for(int n=0;snapshot.pendingKey&&n<10;n++){await Task.Delay(750);snapshot=await Json(false,"status","grant");}
  Renew(snapshot);return false;
 }
 public void Renew(Info snapshot){
  if(Tunnel(snapshot.remote)&&!String.IsNullOrEmpty(snapshot.grant)&&snapshot.expires>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+30){
   Url=snapshot.remote;Grant=snapshot.grant;Until=snapshot.expires;Save();
  }else if(String.IsNullOrEmpty(snapshot.remote)&&Url!=""){Url=Grant="";Until=0;Save();}
 }
}
internal sealed class Viewport:Control {
 Bitmap image;
 public Viewport(){SetStyle(ControlStyles.StandardDoubleClick,false);DoubleBuffered=true;BackColor=Color.FromArgb(9,11,16);Cursor=Cursors.Cross;TabStop=true;ResizeRedraw=true;}
 public void Replace(Bitmap frame){var old=image;image=frame;if(old!=null)old.Dispose();Invalidate();}
 Rectangle Fit(){
  if(image==null||Width<=0||Height<=0)return Rectangle.Empty;
  double ratio=Math.Min(Width/(double)image.Width,Height/(double)image.Height);
  int w=(int)(image.Width*ratio),h=(int)(image.Height*ratio);
  return new Rectangle((Width-w)/2,(Height-h)/2,w,h);
 }
 internal static string Pointer(Rectangle r,Point p,bool right){
  if(!r.Contains(p))return null;
  return (right?"righttap=":"tap=")+(p.X-r.Left)*10000/Math.Max(1,r.Width-1)+","+(p.Y-r.Top)*10000/Math.Max(1,r.Height-1);
 }
 public Action<string> Send;
 public Action<string> MovePoint;
 protected override void OnMouseMove(MouseEventArgs e){
  base.OnMouseMove(e);
  if(image==null||MovePoint==null||!Focused||e.Button!=MouseButtons.None)return;
  string p=Pointer(Fit(),e.Location,false);
  if(p!=null)MovePoint("point="+p.Substring(4));
 }
 protected override void OnPaint(PaintEventArgs e){
  if(image!=null)e.Graphics.DrawImage(image,Fit());
  else TextRenderer.DrawText(e.Graphics,"Жду изображение…",Font,ClientRectangle,Color.Silver,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
 }
 protected override void OnMouseDown(MouseEventArgs e){Focus();if(e.Button==MouseButtons.Left||e.Button==MouseButtons.Right){var cmd=Pointer(Fit(),e.Location,e.Button==MouseButtons.Right);if(cmd!=null)Send(cmd);}}
 protected override void OnMouseWheel(MouseEventArgs e){if(image!=null)Send(e.Delta>0?"scroll=up":"scroll=down");}
 protected override bool IsInputKey(Keys key){return true;}
 protected override void OnKeyDown(KeyEventArgs e){
  if(image!=null&&e.Modifiers==Keys.None){
   switch(e.KeyCode){
    case Keys.Enter:Send("enter");break;case Keys.Tab:Send("tabkey");break;case Keys.Escape:Send("esc");break;case Keys.Back:Send("backspace");break;
    case Keys.Up:case Keys.Down:case Keys.Left:case Keys.Right:Send(e.KeyCode.ToString().ToLowerInvariant());break;
    case Keys.PageDown:Send("next");break;case Keys.PageUp:Send("prev");break;
    default:base.OnKeyDown(e);return;
   }
   e.SuppressKeyPress=true;
  }
 }
}
internal sealed partial class Viewer:Form {
 static readonly Color Bg=Color.FromArgb(16,19,26),Surface=Color.FromArgb(35,40,52),Mint=Color.FromArgb(189,251,119),Soft=Color.FromArgb(175,186,202);
 Link link=Link.Load();
 readonly Panel entry=new Panel(),card=new Panel(),desk=new Panel();
 readonly Viewport picture=new Viewport();
 readonly Label info,connection,heading,tip,codeCaption;
 readonly TextBox ip,pin,code,input;
 readonly Button start,reset,quality,stop,send;
 readonly SemaphoreSlim inputs=new SemaphoreSlim(1,1);
 bool away,high,closing,connecting,ending,fast,follow;
 string latestPoint;
 readonly System.Windows.Forms.Timer motion=new System.Windows.Forms.Timer();
 readonly Button followButton;
 DateTime activeUntil;
 void Follow(bool value){
  follow=value&&fast;latestPoint=null;
  followButton.Visible=fast;
  followButton.Text=follow?"Курсор вкл.":"Курсор выкл.";
  followButton.ForeColor=follow?Mint:Color.White;
  if(follow){picture.Focus();motion.Interval=away?75:33;motion.Start();}else motion.Stop();
 }
 int revision;
 string session="";
 DateTime until,notice;
 int idleMinutes;
 readonly System.Windows.Forms.Timer renewal=new System.Windows.Forms.Timer{Interval=15000};
 bool renewing;
 async void RefreshGrant(){
  if(renewing||connecting||ending||session!=""||!link.Ready||IsDisposed)return;
  if(link.OnlineKey&&link.Until>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+43200)return;
  var target=link;renewing=true;
  try{
   Link.Info snapshot=null;
   try{snapshot=await target.Json(false,"status","renew");}catch{if(!target.OnlineKey)return;}
   bool tunnel=snapshot==null;
   for(int i=0;i<6;i++){
    if(target!=link||IsDisposed||connecting||session!="")return;
    if(snapshot==null)snapshot=await target.Json(tunnel,"status","renew");
    if(snapshot.viewer!=1||target!=link||IsDisposed||connecting||session!="")return;
    if(!snapshot.pendingKey){
     target.Renew(snapshot);
     if(link.OnlineKey)info.Text="Автопродление · ключ до "+DateTimeOffset.FromUnixTimeSeconds(link.Until).LocalDateTime.ToString("dd.MM HH:mm");
     return;
    }
    snapshot=null;await Task.Delay(1500);
   }
  }catch{}finally{renewing=false;}
 }
 static Label LabelAt(Control c,string text,int x,int y,int w,int h,float size,Color color){
  var l=new Label{Bounds=new Rectangle(x,y,w,h),ForeColor=color,Text=text,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(size>=18?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel)};
  c.Controls.Add(l);return l;
 }
 static Button ButtonAt(Control c,string caption,int x,int y,int w,Action action,bool primary=false){
  var b=new Button{Bounds=new Rectangle(x,y,w,40),BackColor=primary?Mint:Surface,ForeColor=primary?Bg:Color.White,Text=caption,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
  b.FlatAppearance.BorderSize=0;b.Click+=(s,e)=>action();c.Controls.Add(b);return b;
 }
 static TextBox Field(Control owner,int x,int y,int w,int len){
  var b=new TextBox{Bounds=new Rectangle(x,y,w,31),BackColor=Surface,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle,MaxLength=len,Font=new Font("Segoe UI",17,GraphicsUnit.Pixel)};
  owner.Controls.Add(b);return b;
 }
 public Viewer(){
  Text="Desktop Viewer";Font=new Font("Segoe UI",14,GraphicsUnit.Pixel);BackColor=Bg;ForeColor=Color.White;
  Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);ClientSize=new Size(1024,690);MinimumSize=new Size(790,600);StartPosition=FormStartPosition.CenterScreen;
  entry.Dock=desk.Dock=DockStyle.Fill;Controls.Add(entry);Controls.Add(desk);desk.Visible=false;
  entry.Controls.Add(card);card.Size=new Size(594,505);card.BackColor=Color.FromArgb(24,28,37);
  entry.Resize+=(s,e)=>CenterCard();CenterCard();
  LabelAt(card,"DESKTOP    /    VIEWER",32,18,500,30,14,Mint);
  heading=LabelAt(card,"Подключить компьютер",32,48,530,52,30,Color.White);
  tip=LabelAt(card,"На основном ПК открой Dashboard → Ноутбук → Получить код.\nПервая привязка выполняется в одной домашней сети.",34,106,526,56,15,Soft);
  LabelAt(card,"IP компьютера",34,179,240,26,14,Soft);
  LabelAt(card,"Отпечаток ПК · 12 знаков",306,179,256,26,14,Soft);
  ip=Field(card,34,209,252,15);pin=Field(card,306,209,252,14);pin.CharacterCasing=CharacterCasing.Upper;
  codeCaption=LabelAt(card,"Код ноутбука",34,260,240,24,14,Soft);code=Field(card,34,290,252,9);code.UseSystemPasswordChar=true;
  LabelAt(card,"До отзыва привязки\nПауза 30 минут завершит сеанс",306,266,265,59,14,Soft);
  info=LabelAt(card,"",34,331,526,71,14,Mint);
  start=ButtonAt(card,"Подключиться",34,420,294,()=>Connect(),true);
  reset=ButtonAt(card,"Забыть привязку",342,420,216,()=>Forget());
  var top=new Panel{Dock=DockStyle.Top,Height=66};var bottom=new Panel{Dock=DockStyle.Bottom,Height=68};
  picture.Dock=DockStyle.Fill;picture.Send=cmd=>Input(cmd);
  desk.Controls.Add(picture);desk.Controls.Add(top);desk.Controls.Add(bottom);
  connection=LabelAt(top,"",18,8,530,49,15,Mint);
  Button more=null;more=ButtonAt(top,"Режим и файлы",0,13,150,()=>More(more));
  followButton=ButtonAt(top,"Курсор выкл.",0,13,130,()=>Follow(!follow));
  picture.MovePoint=point=>{if(follow&&session!=""&&!ending)latestPoint=point;};
  picture.MouseLeave+=(s,e)=>latestPoint=null;
  picture.LostFocus+=(s,e)=>latestPoint=null;
  motion.Tick+=(s,e)=>{
   if(!follow||latestPoint==null||!picture.Focused||inputs.CurrentCount==0||!ContainsFocus)return;
   var point=latestPoint;latestPoint=null;Input(point);
  };
  FormClosed+=(s,e)=>motion.Dispose();
  quality=ButtonAt(top,"Детализация",0,13,142,()=>{high=!high;quality.Text=high?"Экономный":"Детализация";});
  stop=ButtonAt(top,"Завершить",0,13,126,()=>Disconnect("Сеанс завершён."),true);
  input=Field(bottom,18,19,320,12000);
  send=ButtonAt(bottom,"Вставить на ПК",348,13,143,()=>Paste());
  var enter=ButtonAt(bottom,"Enter",502,13,78,()=>Input("enter"));
  var esc=ButtonAt(bottom,"Esc",592,13,64,()=>Input("esc"));
  var fs=ButtonAt(bottom,"Развернуть",667,13,110,()=>Maximize());
  Action layout=()=>{int w=desk.ClientSize.Width;stop.Left=w-144;quality.Left=w-300;followButton.Left=w-440;more.Left=w-602;connection.Width=w-628;fs.Left=w-130;esc.Left=w-204;enter.Left=w-292;send.Left=w-447;input.Width=w-479;};
  desk.Resize+=(s,e)=>layout();layout();
  input.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Paste();}};
  KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.F11&&desk.Visible){Maximize();e.Handled=true;}};
  FormClosing+=async(s,e)=>{
   if(ending){e.Cancel=true;return;}
   if(session!=""&&!closing){e.Cancel=true;closing=true;await Finish("Сеанс завершён.");Close();}
  };
  renewal.Tick+=(s,e)=>{renewal.Interval=30*60*1000;RefreshGrant();};renewal.Start();
  FormClosed+=(s,e)=>renewal.Dispose();
  ShowEntry("");
 }
 void CenterCard(){card.Location=new Point((entry.Width-card.Width)/2,(entry.Height-card.Height)/2);}
 void Maximize(){WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;}
 void ShowEntry(string note){
  AcceptButton=start;entry.Visible=true;desk.Visible=false;code.Clear();input.Clear();picture.Replace(null);
  bool paired=link.Ready;
  codeCaption.Text=paired?"Привязка активна":"Код ноутбука";
  code.Visible=!paired;
  tip.Text=paired?"Сначала проверю домашнюю сеть, затем приватный туннель.\nТекст можно отправить через поле внизу экрана. F11 — развернуть.":"На основном ПК открой Dashboard → Ноутбук → Получить код.\nПервая привязка выполняется в одной домашней сети.";
  ip.Text=link.Ip;pin.Text=paired?link.Pin.Substring(0,12):"";
  ip.ReadOnly=pin.ReadOnly=paired;code.Enabled=!paired;reset.Enabled=paired;
  heading.Text=paired?"Мой компьютер":"Подключить компьютер";
  info.Text=note!=""?note:paired?(link.OnlineKey?"Интернет-ключ до "+DateTimeOffset.FromUnixTimeSeconds(link.Until).LocalDateTime.ToString("dd.MM HH:mm"):"Привязка сохранена. Сначала проверю домашнюю сеть."):"Сравни отпечаток с тем, что показан на основном ПК.";
  start.Text=paired?"Открыть экран":"Привязать и открыть";start.Enabled=true;
 }
 void Forget(){
  if(MessageBox.Show("Убрать привязку с этого ноутбука? На основном ПК отозвать доступ можно в разделе «Ноутбук».","Desktop Viewer",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
  try{Link.Forget();link=new Link();ShowEntry("");}catch{info.Text="Не удалось удалить локальные настройки.";}
 }
 static string Error(Exception e){
  var http=e as RequestError;
  if(http!=null){
   if(http.Code==409)return "ПК заблокирован, занят другим сеансом или окно привязки ещё открыто.";
   if(http.Code==401)return "Доступ истёк. Проверь интернет-ключ или привяжи ноутбук заново дома.";
   if(http.Code==403)return "Доступ отклонён. Проверь код и разрешение на основном ПК.";
  }
  return e is ApplicationException?e.Message:"Нет связи с ПК. Проверь сеть, пульт и адрес.";
 }
 async void Connect(){
  if(connecting||ending||session!="")return;
  connecting=true;start.Enabled=reset.Enabled=false;
  try{
   if(!link.Ready){
    string address=ip.Text.Trim(),fp=pin.Text.Trim().Replace(" ",""),digits=code.Text.Trim().Replace(" ","");
    if(!Link.Local(address)||!Regex.IsMatch(fp,"^[a-fA-F0-9]{12}$")||!Regex.IsMatch(digits,"^[0-9]{8}$"))throw new ApplicationException("Проверь IP, 12 знаков отпечатка и 8 цифр кода.");
    info.Text="Сверяю отпечаток…";var candidate=new Link{Ip=address};
    await candidate.Pair(fp,digits);link=candidate;code.Clear();
   }
   info.Text="Проверяю сеть и ключ доступа…";
   away=await link.Route();if(IsDisposed)return;
   var response=await link.Json(away,"act","begin");
   if(!Regex.IsMatch(response.id??"","^[A-F0-9]{32}$"))throw new InvalidDataException();
   if(IsDisposed){await link.Fetch(away,"act",response.id+":end");return;}
   session=response.id;idleMinutes=response.idleMinutes;until=DateTime.UtcNow.AddSeconds(response.seconds);fast=response.fastFrames;high=!fast&&!away;activeUntil=DateTime.UtcNow.AddSeconds(5);Follow(false);
   quality.Text=high?"Экономный":"Детализация";connection.Text="Подключено";notice=DateTime.MinValue;
   entry.Visible=false;desk.Visible=true;AcceptButton=null;picture.Focus();Stream(++revision);
  }catch(Exception e){if(!IsDisposed)ShowEntry(Error(e));}finally{connecting=false;}
 }
 void Paste(){
  if(input.TextLength==0)return;
  string text=input.Text;
  Input("paste="+Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),text);
 }
 async void Input(string cmd,string original=null){
  if(session==""||ending||WindowState==FormWindowState.Minimized)return;
  if(!cmd.StartsWith("point="))latestPoint=null;
  activeUntil=DateTime.UtcNow.AddSeconds(3);
  int rev=revision;
  if(!await inputs.WaitAsync(450)){if(rev==revision){notice=DateTime.UtcNow.AddSeconds(1);connection.Text="Связь медленная. Повтори действие.";}return;}
  try{
   if(rev!=revision||ending||session=="")return;
   await link.Fetch(away,"act",session+":"+cmd);
   if(rev==revision&&idleMinutes>0)until=DateTime.UtcNow.AddMinutes(idleMinutes);
   if(original!=null&&rev==revision&&input.Text==original){input.Clear();picture.Focus();}
  }catch{if(rev==revision){notice=DateTime.UtcNow.AddSeconds(3);connection.Text="Команда не выполнена";}}
  finally{inputs.Release();}
 }
 async void Disconnect(string note){await Finish(note);}
 async Task Finish(string note){
  if(ending||session=="")return;
  SwitchMovie(false,false);if(fileBox!=null&&!fileBox.IsDisposed)fileBox.Close();Follow(false);ending=true;revision++;string id=session;session="";
  picture.Replace(null);connection.Text="Закрываю сеанс…";
  try{await link.Fetch(away,"act",id+":end");}catch{note="Нет связи. ПК закроет неактивный сеанс через 25 секунд.";}
  ending=false;if(!IsDisposed)ShowEntry(note);
 }
 async void Stream(int rev){
  int errors=0;DateTime renewAfter=DateTime.UtcNow.AddSeconds(12);
  while(rev==revision&&session!=""&&!IsDisposed){
   bool limited=false;
   try{
    if(DateTime.UtcNow>=until){Disconnect("Сеанс завершён по таймеру. Можно подключиться заново.");return;}
    if(WindowState==FormWindowState.Minimized){Disconnect("При сворачивании сеанс завершён.");return;}
    if(DateTime.UtcNow>=renewAfter&&(!link.OnlineKey||link.Until<DateTimeOffset.UtcNow.ToUnixTimeSeconds()+43200)){
     renewAfter=DateTime.UtcNow.AddSeconds(55);
     try{var refresh=await link.Json(away,"status","renew");if(rev==revision)link.Renew(refresh);}catch{}
     if(rev!=revision||IsDisposed)return;
    }
    var elapsed=System.Diagnostics.Stopwatch.StartNew();
    if(movie){await MovieStep(rev);continue;}
    bool detailed=high;
    byte[] data=await link.Fetch(away,"act",session+(detailed?":wide":fast&&away?":swift":":live"));
    if(rev!=revision||IsDisposed)return;
    var decoded=await Task.Run(()=>{
     using(var ms=new MemoryStream(data,false))using(var bmp=Image.FromStream(ms)){
      if(bmp.Width>2048||bmp.Height>2048)throw new IOException();
      return new Bitmap(bmp);
     }
    });
    if(rev!=revision||IsDisposed){decoded.Dispose();return;}
    picture.Replace(decoded);
    errors=0;
    int msFrame=(int)elapsed.ElapsedMilliseconds;
    if(DateTime.UtcNow>=notice)connection.Text="●  "+(away?"Интернет":"Дома")+"   ·   Кадр "+msFrame+" мс   ·   "+(until-DateTime.UtcNow).ToString(@"mm\:ss")+"\n"+(link.OnlineKey?"Ключ до "+DateTimeOffset.FromUnixTimeSeconds(link.Until).LocalDateTime.ToString("dd.MM HH:mm"):"Только дома");
    bool active=DateTime.UtcNow<activeUntil;
    int pace=!fast?(away?400:180):detailed?(away?240:120):away?(active?125:290):(active?67:135);
    await Task.Delay(Math.Max(4,pace-msFrame));
   }catch(Exception e){
    if(rev!=revision||IsDisposed)return;
    var http=e as RequestError;
    if(http!=null&&http.Code==429){limited=true;}else{
    picture.Replace(null);
    if(++errors>=3||http!=null&&(http.Code==403||http.Code==401)){Disconnect("Сеанс закрыт. "+Error(e));return;}
    connection.Text="Восстанавливаю связь…";}
   }
   if(rev==revision&&(errors>0||limited))await Task.Delay(limited?(fast?55:170):900);
  }
 }
 [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
 [STAThread]static void Main(){
  SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;ServicePointManager.DefaultConnectionLimit=6;
  Application.Run(new Viewer());
 }
}
}
