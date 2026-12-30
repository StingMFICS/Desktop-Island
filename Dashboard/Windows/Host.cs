using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Security.Cryptography;

namespace PeripheralBattery {
internal sealed partial class Host:Form {
#if QA
 const string portSuffix="QA";
 const int port=47322;
#else
 const string portSuffix="";
 const int port=47321;
#endif
 static readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PCDashboard");
 readonly Bridge bridge;
 readonly List<TcpListener> endpoints=new List<TcpListener>();
 readonly SemaphoreSlim capacity=new SemaphoreSlim(12);
#if !UNIFIED
 readonly NotifyIcon tray=new NotifyIcon();
#endif
 readonly System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer();
 readonly string[] sessions={"","",""};
 readonly bool[] used=new bool[3];
 readonly long[] valid=new long[3];
 string[] codes=new string[3];
 DateTime expires,active,commandAt,mediaAt;
 int bad;
 bool ready,local,testing;
#if !UNIFIED
 bool quit;
#endif
 volatile bool linked;
 readonly Label[] pinLabels=new Label[3];
 Label status,hint,linkState;
 Button tunnel;
 Process relay;
 EventWaitHandle show;
 static readonly byte[] index=Resource("index"),icon=Resource("icon");
 static byte[] Resource(string name){
  using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))using(var buf=new MemoryStream()){s.CopyTo(buf);return buf.ToArray();}
 }
 static string RandomValue(int count){
  byte[] a=new byte[count];using(var rand=RandomNumberGenerator.Create())rand.GetBytes(a);
  return BitConverter.ToString(a).Replace("-","");
 }
 static string NewPin(){
  byte[] a=new byte[4];using(var rand=RandomNumberGenerator.Create())rand.GetBytes(a);
  return (BitConverter.ToUInt32(a,0)%100000000).ToString("D8");
 }
 static string Ticket(int i){return Path.Combine(folder,"phone"+i+".bin");}
 void Restore(){
  if(testing)return;
  Directory.CreateDirectory(folder);
  for(int i=0;i<3;i++)try{
   var t=Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Ticket(i)),null,DataProtectionScope.CurrentUser)).Split('|');
   if(t.Length==2&&t[0].Length==64&&long.TryParse(t[1],out valid[i])&&valid[i]>DateTime.UtcNow.Ticks)sessions[i]=t[0];
  }catch{}
 }
 void NewCode(){
  for(int i=0;i<3;i++)codes[i]=NewPin();expires=DateTime.UtcNow.AddMinutes(3);bad=0;Array.Clear(used,0,3);used[0]=true;UpdateStatus();
 }
 void Revoke(){
#if UNIFIED
  DropViewer();
#endif
  for(int i=0;i<3;i++){sessions[i]="";valid[i]=0;try{if(!testing)File.Delete(Ticket(i));}catch{}}
#if UNIFIED
  ForgetTrust();RevokePlus();
#endif
  ClearGrant();active=DateTime.MinValue;NewCode();
 }
 void UpdateStatus(){
#if UNIFIED
  SyncTrust();
#endif
  var left=expires-DateTime.UtcNow;
  bool shown=left.TotalSeconds>0&&bad<6&&!(used.All(x=>x));
  for(int i=0;i<3;i++)pinLabels[i].Text=i==0?"—":shown&&!used[i]?codes[i].Insert(4," "):used[i]?"Вход выполнен":"—";
  hint.Text=shown?"Код действует ещё "+left.ToString(@"mm\:ss")+"   ·   По одному входу для каждого адреса":"Нажми «Новый код» для подключения";
  status.Text=(DateTime.UtcNow-active).TotalSeconds<8?"●   Телефон подключён":sessions.Any(x=>x!="")?"●   Пульт готов":"●   Ожидаю подключения";
  if(!local)status.Text="Локальный IP недоступен";
  linkState.Text=TunnelLabel();
  linkState.ForeColor=SignInRequired||missingClient?C(0xffc383):linked?C(0xbdfb77):C(0xa6b1c6);
  copyRemote.Text=SignInRequired?"Войти в Dev Tunnels…":"Скопировать адрес";
  copyRemote.Enabled=browserLogin==null&&(SignInRequired||linked);
  tunnel.Text=tid==""?"Настроить туннель":!recovery.Wanted?"Запустить туннель":relay==null?"Остановить повторы":"Отключить туннель";
 }
 static Color C(int c){return Color.FromArgb(unchecked((int)0xff000000)|c);}
 Label TextBoxAt(string value,int x,int y,int w,int h,int size,int color,bool strong=false,bool center=false){
  var l=new Label{Text=value,Font=new Font(strong?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel),ForeColor=C(color),Bounds=new Rectangle(x,y,w,h),TextAlign=center?ContentAlignment.MiddleCenter:ContentAlignment.MiddleLeft,UseMnemonic=false};Controls.Add(l);return l;
 }
 Button Btn(string label,int x,int y,int w,Action action,bool green=false){
  var b=new Button{Bounds=new Rectangle(x,y,w,42),Text=label,FlatStyle=FlatStyle.Flat,BackColor=C(green?0xbdfb77:0x262b35),ForeColor=C(green?0x172017:0xf2f5fc),Cursor=Cursors.Hand};
  b.FlatAppearance.BorderSize=0;b.Click+=(s,e)=>action();Controls.Add(b);return b;
 }
 void QR(int x,bool home){
  TextBoxAt(home?"Wi-Fi · Android":"Через интернет",x,105,260,32,18,0xf5f7fb,true,true);
  var box=new PictureBox{Bounds=new Rectangle(x+27,147,205,205),SizeMode=PictureBoxSizeMode.Zoom,BackColor=C(0x1c212b)};
  Controls.Add(box);
  var l=TextBoxAt(home?lan:"",x,360,260,29,14,0xa6b1c6,false,true);
  var b=Btn(home?"Скопировать IP":"Скопировать адрес",x+27,399,205,()=>{
   if(!home&&SignInRequired){RequestSignIn();return;}
   if(!home&&!linked)return;
   try{Clipboard.SetText(home?ip:"https://"+remote+"/");}catch{}
  });
  b.Height=32;b.Enabled=home&&ip!="";
  if(home){homePic=box;homeAddress=l;copyHome=b;if(ip!="")box.Image=Generate("pcdashboard://connect?ip="+ip);}
  else{remotePic=box;linkState=l;copyRemote=b;}
 }
 internal static void ResolveResources(){
  AppDomain.CurrentDomain.AssemblyResolve+=(s,args)=>new AssemblyName(args.Name).Name=="QRCoder"?Assembly.Load(Resource("QRCoder.dll")):null;
 }
 internal string Connection{get{return InternetState;}}
 internal Host(bool test,Bridge shared){
  bridge=shared;
  testing=test;LoadConfig();Text="PC Dashboard";
#if UNIFIED
  Text="Desktop Island · Dashboard";
#endif
  Font=new Font("Segoe UI",14,GraphicsUnit.Pixel);
  FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
  ClientSize=new Size(604,692);BackColor=C(0x10131a);ForeColor=Color.White;Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  TextBoxAt("PC Dashboard",28,16,311,44,28,0xf7fbff,true);
  status=TextBoxAt("",342,22,242,36,14,0xbdfb77,true);
#if UNIFIED
  Btn("Устройства",28,55,150,DevicesPanel);Btn("Папки",185,55,150,FolderPanel);
  Btn("Ноутбук",349,55,118,LaptopPair);
#endif
  Btn("Сеть",477,55,98,Preferences);
  QR(24,true); QR(320,false);
  TextBoxAt("Отпечаток ПК   ·   "+Fingerprint(),15,444,574,31,16,0xc0fa80,true,true);
  var titles=new[]{"HTTP отключён","Браузер HTTPS","Приложение"};
  for(int i=0;i<3;i++){
   int x=20+((i+1)%3)*188;
   TextBoxAt(titles[i],x,483,188,23,14,0xa8b5c5,false,true);
   pinLabels[i]=TextBoxAt("",x,507,188,38,21,i==2?0xc0fb7b:0xffffff,true,true);
  }
  hint=TextBoxAt("",10,546,584,28,14,0xa8b5c5,false,true);
  Btn("Новый код",28,590,154,NewCode,true);tunnel=Btn("",192,590,211,ToggleTunnel);
  Btn("Отозвать все",413,590,162,()=>{if(MessageBox.Show(this,"Удалить привязки телефона, ноутбука и браузеров?","PC Dashboard",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)Revoke();});
#if UNIFIED
  TrustControls();
  FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
#else
  TextBoxAt("Закрытие окна свернёт пульт в трей. Чтобы остановить сервер, выбери «Выход».",14,645,576,32,13,0xa8b5c5,false,true);
  var menu=new ContextMenuStrip();
  menu.Items.Add("Подключить телефон",null,(s,e)=>Display());
  menu.Items.Add("Отозвать доступ",null,(s,e)=>{Revoke();Display();});
  menu.Items.Add("Выход",null,(s,e)=>{quit=true;Close();});
  tray.ContextMenuStrip=menu;tray.Icon=Icon;tray.Text=Text;tray.DoubleClick+=(s,e)=>Display();
  FormClosing+=(s,e)=>{if(!quit&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};

#endif
  Restore();
#if UNIFIED
  RestoreTrust();RestoreViewer();RestoreDevices();
#endif
  NewCode();
  tick.Interval=600;tick.Tick+=(s,e)=>{
#if UNIFIED
   PulsePlus();
#endif
   if(show!=null&&show.WaitOne(0))Display();
   RetryLocal();PulseRelay();
   if(Visible)UpdateStatus();
   if((DateTime.UtcNow-active).TotalSeconds<10)bridge.Tick();
  };
 }
 internal void Display(){if(!Visible||bad>=6||expires<DateTime.UtcNow||used.All(x=>x))NewCode();Show();WindowState=FormWindowState.Normal;Activate();}
 internal void Start(){
  var h=Handle;
  show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PCDashboardShow"+portSuffix);
  Bind(IPAddress.Loopback);
  if(!testing&&ip!="")try{Bind(IPAddress.Parse(ip));local=true;}catch(SocketException){}
  if(!testing){
#if !UNIFIED
   tray.Visible=true;
#endif
   if(configured&&tid!="")ToggleTunnel();
  }
  tick.Start();ready=true;UpdateStatus();
 }
 protected override void Dispose(bool disposing){
  if(disposing){
   ready=false;foreach(var e in endpoints)e.Stop();
#if UNIFIED
   SaveSeen(2);SaveSeen(3);ClosePlus();
#endif
   StopRelay();if(certificate!=null)certificate.Dispose();
#if !UNIFIED
   tray.Visible=false;tray.Dispose();
#endif
   tick.Dispose();bridge.Dispose();if(show!=null)show.Dispose();
  }base.Dispose(disposing);
 }

 void Bind(IPAddress address){
  var server=new TcpListener(address,port);server.ExclusiveAddressUse=true;
  try{TunnelOwner.PrivateSocket(server.Server);server.Start(12);endpoints.Add(server);}
  catch{server.Stop();throw;}
  Task.Run(async delegate{
   while(true){
    TcpClient client;
    try{client=await server.AcceptTcpClientAsync();}catch{return;}
    if(!capacity.Wait(0)){client.Close();continue;}
    ThreadPool.QueueUserWorkItem(Serve,client);
   }
  });
 }
 sealed class Result{
  internal Func<Result> wait;internal int status;internal byte[] data;internal string type;
  public Result(int n,string body="{}"):this(n,Encoding.UTF8.GetBytes(body),"application/json; charset=utf-8"){}
  public Result(int n,byte[] buf,string content){status=n;data=buf;type=content;}
 }
 static void Write(Stream ns,Result result){if(result.wait!=null)result=result.wait();
  string name=result.status==200?"OK":"Denied";
  string headers="HTTP/1.1 "+result.status+" "+name+"\r\nConnection: close\r\nContent-Type: "+result.type+"\r\nContent-Length: "+result.data.Length+"\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; object-src 'none'\r\n\r\n";
  var bytes=Encoding.ASCII.GetBytes(headers);ns.Write(bytes,0,bytes.Length);ns.Write(result.data,0,result.data.Length);
 }
 static bool Equal(string a,string b){
  if(String.IsNullOrEmpty(a)||String.IsNullOrEmpty(b)||a.Length!=b.Length)return false;
  int diff=0;for(int i=0;i<a.Length;i++)diff|=a[i]^b[i];return diff==0;
 }
 // Only the phone bound when the relay was provisioned may obtain its client
 // certificate. Changing the pairing invalidates the Windows provisioning file.
 string MiniProfile(bool deliver){
#if UNIFIED
  if(testing||!mobile||!HasPhone())return null;
  try{
   string file=Path.Combine(folder,"mini-wake.bin");
   if(!File.Exists(file))return null;
   byte[] boxed=File.ReadAllBytes(file);
   if(boxed.Length<128||boxed.Length>12288)return null;
   string data=Encoding.ASCII.GetString(ProtectedData.Unprotect(boxed,null,DataProtectionScope.CurrentUser));
   if(data.Length<66||data[64]!='|'||!Equal(data.Substring(0,64),TicketStamp(Ticket(2))))return null;
   return deliver?data.Substring(65):"enabled";
  }catch{return null;}
#else
  return null;
#endif
 }
 Result Api(int lane,string route,string credential,string input,string external){
  bool roaming=external!="";
  bool mini=external=="/mini"&&lane==2;
  if(roaming&&(!mobile||(!mini&&(external!=remote||!linked))||route=="/pair"))return new Result(403);
  DateTime now=DateTime.UtcNow;
#if UNIFIED
  if(lane==3)return ViewerApi(route,credential,input,external);
#endif
  if(route=="/pair"){
   if(lane==0||(!testing&&(!Visible||WindowState==FormWindowState.Minimized)))return new Result(403);
#if UNIFIED
   if(!testing&&!InteractiveDesktop())return new Result(403);
#endif
   if(bad>=6||used[lane]||now>=expires)return new Result(429);
   if(!Equal(input,codes[lane])){bad++;return new Result(403);}
   if(lane==2){
#if UNIFIED
    ForgetTrust();RevokePlus();
#endif
    ClearGrant();
   }
   string freshKey=RandomValue(32);
   long deadline=now.AddDays(7).Ticks;
#if UNIFIED
   if(lane==2)deadline=DateTime.MaxValue.Ticks;
   if(!testing)try{WritePair(lane,freshKey,deadline);}catch{return new Result(409);}
#else
   if(!testing)try{File.WriteAllBytes(Ticket(lane),ProtectedData.Protect(Encoding.ASCII.GetBytes(freshKey+"|"+deadline),null,DataProtectionScope.CurrentUser));}catch{return new Result(409);}
#endif
   used[lane]=true;valid[lane]=deadline;sessions[lane]=freshKey;
#if UNIFIED
   if(lane==2)DeviceContact(2,false,true);
#endif
   active=now;UpdateStatus();
   return new Result(200,"{\"token\":\""+sessions[lane]+"\"}");
  }
  if(now.Ticks>=valid[lane]||!Equal(credential,roaming&&!mini?MobileProof(sessions[lane],external):sessions[lane]))return new Result(401);
  if(mini&&MiniProfile(false)==null)return new Result(403);
  if(route=="/status"&&input=="mini-bind"){
   if(lane!=2||roaming)return new Result(403);
   string profile=MiniProfile(true);
   return profile==null?new Result(404):new Result(200,profile);
  }
  #if UNIFIED
  if(lane==2&&route=="/status"&&input=="wakecheck")return WakeReady();
  if(lane==2&&route=="/status"&&input=="renew")return RenewalInfo();
  if(lane==2&&route=="/logout"){try{RevokeDevice(2);return new Result(200);}catch{return new Result(409);}}
  if(lane==2)DeviceContact(2,roaming);
  #endif
  active=now;
  if(route=="/logout"){
   if(lane==2){
#if UNIFIED
    ForgetTrust();RevokePlus();
#endif
    ClearGrant();
   }
   valid[lane]=0;sessions[lane]="";if(!testing)try{File.Delete(Ticket(lane));}catch{}return new Result(200);
  }
#if UNIFIED
  if(route=="/act")return lane==2?ActionFromPhone(input,roaming):new Result(403);
#endif
  if(route=="/apk")return lane==2?Download(input):new Result(403);
  if(route=="/status"){
   bool app=lane==2&&linked;
   var snapshot=bridge.State(app?"https://"+remote+"/":"");
   if(lane!=2)return new Result(200,snapshot);
   string plus="";
#if UNIFIED
   if(input=="v2"||input=="v2grant")plus=ExtendedState(roaming);
#endif
   return new Result(200,snapshot.Substring(0,snapshot.Length-1)+plus+ReleaseDetails(input=="check")+(app?MobileDetails(input=="grant"||input=="v2grant"):"")+"}");
  }
  if(route!="/command")return new Result(404);
  if((now-commandAt).TotalMilliseconds<95)return new Result(429);
  commandAt=now;
  if(input.StartsWith("play")||input=="prev"||input=="next"){
   if((now-mediaAt).TotalMilliseconds<350)return new Result(429);
   mediaAt=now;
  }
  return new Result(bridge.Command(input)?200:409);
 }
 void Serve(object arg){
  try{
   using(var c=(TcpClient)arg){
    c.NoDelay=true;c.ReceiveTimeout=4000;c.SendTimeout=4000;
    var client=((IPEndPoint)c.Client.RemoteEndPoint).Address;
    bool loop=IPAddress.IsLoopback(client);
    if(!loop&&!Neighbour(client))return;
    bool tls;using(var ns=Wrap(c,out tls)){
     byte[] data=new byte[16384];int total=0,end=-1;
     var started=Stopwatch.StartNew();
     while(end<0&&total<data.Length){
      int n=ns.Read(data,total,data.Length-total);if(n==0||started.ElapsedMilliseconds>5000)return;
      int first=Math.Max(0,total-3);total+=n;
      for(int i=first;i+3<total;i++)if(data[i]==13&&data[i+1]==10&&data[i+2]==13&&data[i+3]==10){end=i+4;break;}
     }
     if(end<0)return;
     var lines=Encoding.ASCII.GetString(data,0,end-4).Split(new[]{"\r\n"},StringSplitOptions.None);
     var parts=lines[0].Split(' ');if(parts.Length!=3||!parts[1].StartsWith("/"))return;
     string path=parts[1].Split('?')[0];bool get=parts[0]=="GET"||parts[0]=="HEAD";
     var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
     foreach(string line in lines.Skip(1)){
      int p=line.IndexOf(':');if(p<=0)return;string k=line.Substring(0,p);
      if(fields.ContainsKey(k)&&(k.ToLowerInvariant()=="content-length"||k.ToLowerInvariant()=="host"))return;
      fields[k]=line.Substring(p+1).Trim();
     }
     Func<string,string> field=k=>fields.ContainsKey(k)?fields[k]:"";
     string host=field("Host").ToLowerInvariant();
     string outside=remote;
     int lane=loop&&linked&&outside!=""&&host==outside?1:0;
     if(host==""||(host!=lan&&lane!=1&&!(loop&&(host=="127.0.0.1:"+port||host=="localhost:"+port)))){
      Write(ns,new Result(403));return;
     }
     bool viewer=false;
#if UNIFIED
     viewer=tls?field("X-Desktop-Island")=="viewer":lane==1&&field("X-Desktop-Island")=="viewer-remote";
#endif
     bool roaming=lane==1&&!tls&&!get&&(field("X-Desktop-Island")=="android-remote"||viewer);
     if(roaming)lane=2;
     bool mini=tls&&field("X-Desktop-Island")=="android-mini";
     if(tls){
      if(host!=lan||(!viewer&&!mini&&field("X-Desktop-Island")!="android")||get){Write(ns,new Result(403));return;}
      lane=2;
     }
     // HTTP on the LAN serves only the public certificate used for manual fingerprint verification.
     if(get&&host==lan&&path=="/identity"&&certificate!=null){
      Write(ns,new Result(200,certificate.RawData,"application/octet-stream"));return;
     }
     if(lane==0){Write(ns,new Result(403));return;}
     if(get){
      if(path=="/"){Write(ns,new Result(200,index,"text/html; charset=utf-8"));return;}
      if(path=="/app.js"){Write(ns,new Result(200,Resource("app"),"application/javascript; charset=utf-8"));return;}
      if(path=="/icon.png"||path=="/favicon.ico"){Write(ns,new Result(200,icon,"image/png"));return;}
      if(path=="/manifest.webmanifest"){Write(ns,new Result(200,Resource("manifest"),"application/manifest+json"));return;}
      Write(ns,new Result(404));return;
     }
     if(parts[0]!="POST"||!new[]{"/status","/command","/pair","/logout","/apk","/act"}.Contains(path)){Write(ns,new Result(405));return;}
     if((lane!=2&&(field("Origin")!=(lane==1?"https://":"http://")+host||field("X-Desktop-Island")!="1"))||(lane==2&&field("Origin")!="")||field("Transfer-Encoding")!=""){Write(ns,new Result(403));return;}
     int length;if(!int.TryParse(field("Content-Length"),out length)||length>(lane==2&&path=="/act"?65536:96)||length<0){Write(ns,new Result(400));return;}
     var body=new byte[length];int got=Math.Min(total-end,length);Buffer.BlockCopy(data,end,body,0,got);
     while(got<length){int n=ns.Read(body,got,length-got);if(n==0||started.ElapsedMilliseconds>5500)return;got+=n;}
     if(!ready)return;
     string input=path=="/act"?new UTF8Encoding(false,true).GetString(body):Encoding.ASCII.GetString(body);
     if(input=="mini-bind"&&(!tls||loop||mini||viewer||roaming||path!="/status")){Write(ns,new Result(403));return;}
     var result=(Result)Invoke(new Func<Result>(()=>Api(viewer?3:lane,path,field("X-Device-Key"),input,mini?"/mini":roaming?outside:"")));
     Write(ns,result);
    }
   }
  }catch{}finally{capacity.Release();}
 }
#if !UNIFIED
 [STAThread] static void Main(){
  ResolveResources();
  bool created;
  using(var once=new Mutex(true,@"Local\PCDashboardServer"+portSuffix,out created)){
   if(!created){try{using(var e=EventWaitHandle.OpenExisting(@"Local\PCDashboardShow"+portSuffix))e.Set();}catch{}return;}
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   try{
#if QA
    using(var app=new Host(true,new Bridge())){app.Start();File.WriteAllText("qa-code",String.Join(",",app.codes));app.Hide();Application.Run();}
#else
    using(var app=new Host(false,new Bridge())){app.Start();Application.Run(app);}
#endif
   }catch(Exception e){
#if QA
    File.WriteAllText("qa-error",e.ToString());
#else
    MessageBox.Show(e.Message,"PC Dashboard");
#endif
   }
  }
 }
#endif
}
}
