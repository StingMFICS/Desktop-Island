using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using QRCoder;
#if !UNIFIED
[assembly:System.Reflection.AssemblyVersion("2.2.0.0")]
[assembly:System.Reflection.AssemblyProduct("PC Dashboard")]
#endif

namespace PeripheralBattery {
internal sealed partial class Host {
 string ip="",lan="",tid=""; volatile string remote="";
 byte[] net,mask;
 X509Certificate2 certificate;
 PictureBox remotePic,homePic;
 Button copyRemote,copyHome;
 Label homeAddress;
 DateTime nextLanCheck;
 string prefs{get{return Path.Combine(folder,"dashboard-network.ini");}}
 string preferred="";
 bool configured;
 static readonly Regex tunnelName=new Regex(@"^[a-zA-Z0-9][a-zA-Z0-9-]{1,61}(\.[a-zA-Z0-9-]{2,16})?$");
 static readonly Regex service=new Regex(@"https://([a-z0-9-]+-47321\.[a-z0-9-]+\.devtunnels\.ms)(?:/|\s|$)",RegexOptions.IgnoreCase);
 static bool Private(byte[] a){
  return a.Length==4&&(a[0]==10||(a[0]==172&&a[1]>=16&&a[1]<=31)||(a[0]==192&&a[1]==168));
 }
 static UnicastIPAddressInformation[] Addresses(){
  return NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&
   (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet||n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)
   &&!n.Name.StartsWith("vEthernet")&&n.GetIPProperties().GatewayAddresses.Count>0)
   .OrderByDescending(n=>n.Speed).SelectMany(n=>n.GetIPProperties().UnicastAddresses)
   .Where(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&Private(a.Address.GetAddressBytes())&&a.IPv4Mask!=null).ToArray();
 }
 bool Neighbour(IPAddress host){
  var b=host.GetAddressBytes();if(net==null||!Private(b))return false;
  for(int i=0;i<4;i++)if((net[i]&mask[i])!=(b[i]&mask[i]))return false;return true;
 }
 void LoadConfig(){
  if(!testing){
   Directory.CreateDirectory(folder);
   if(File.Exists(prefs)){
    var a=File.ReadAllLines(prefs);
    if(a.Length>0)preferred=a[0];
    if(a.Length>1&&tunnelName.IsMatch(a[1]))tid=a[1];
    if(a.Length>2&&a[2]=="on")configured=true;
    mobile=a.Length>3&&a[3]=="mobile";
    renewGitHub=a.Length>4&&a[4]=="renew-github";
   }
  }
  ResolveLocal();
  if(testing){ip="127.0.0.1";lan=ip+":"+port;}
  if(ip!="")certificate=Identity(ip);
 }
 void ResolveLocal(){
  var list=Addresses();
  var addr=preferred.Length==0?list.FirstOrDefault():list.FirstOrDefault(n=>n.Address.ToString()==preferred);
  if(addr!=null){
   net=addr.Address.GetAddressBytes();mask=addr.IPv4Mask.GetAddressBytes();
   ip=addr.Address.ToString();lan=ip+":"+port;
  }
 }
 // During a cold boot Windows can start the app before the configured
 // network is up. Only recover the configured address, never a new network.
 void RetryLocal(){
  if(testing||local||preferred==""||DateTime.UtcNow<nextLanCheck)return;
  nextLanCheck=DateTime.UtcNow.AddSeconds(15);
  try{
   if(ip=="")ResolveLocal();
   if(ip!=preferred||ip=="")return;
   if(certificate==null)certificate=Identity(ip);
   Bind(IPAddress.Parse(ip));local=true;
   homeAddress.Text=lan;copyHome.Enabled=true;
   if(homePic.Image==null)homePic.Image=Generate("pcdashboard://connect?ip="+ip);
#if UNIFIED
   InitWake();
#endif
   AnnounceState();
  }catch(SocketException){}catch(CryptographicException){}catch(IOException){}catch(NetworkInformationException){}
 }
 X509Certificate2 Identity(string address){
  string file=Path.Combine(folder,"tls-"+address+".dat");
  if(!testing&&File.Exists(file))try{
   var raw=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
   var existing=new X509Certificate2(raw,"");
   if(existing.HasPrivateKey&&existing.NotAfter>DateTime.Now.AddDays(1))return existing;
   existing.Dispose();
  }catch{}
  using(var key=new RSACng(2048)){
   var request=new CertificateRequest("CN=PC Dashboard",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
   var san=new SubjectAlternativeNameBuilder();san.AddIpAddress(IPAddress.Parse(address));
   request.CertificateExtensions.Add(san.Build());
   request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
   request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
   request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new Oid("1.3.6.1.5.5.7.3.1")},false));
   using(var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddYears(2))){
    var raw=cert.Export(X509ContentType.Pfx,"");
    if(!testing)File.WriteAllBytes(file,ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser));
    return new X509Certificate2(raw,"");
   }
  }
 }
 string Fingerprint(){
  if(certificate==null)return "—";
  using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(certificate.RawData),0,6).Replace("-","");
 }
 Stream Wrap(TcpClient c, out bool tls){
  var first=new byte[1];
  tls=c.Client.Receive(first,SocketFlags.Peek)==1&&first[0]==22;
  if(!tls)return c.GetStream();
  if(certificate==null)throw new IOException();
  var ssl=new SslStream(c.GetStream(),false);
  ssl.AuthenticateAsServer(certificate,false,SslProtocols.Tls12,false);
  return ssl;
 }
 void Preferences(){
  using(var f=new Form{Text="PC Dashboard  ·  Сеть",ClientSize=new Size(504,500),StartPosition=FormStartPosition.CenterParent,
   FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,Font=Font,BackColor=BackColor,ForeColor=Color.White}){
   var ips=new ComboBox{Bounds=new Rectangle(24,52,450,30),DropDownStyle=ComboBoxStyle.DropDownList};
   ips.Items.Add("Автоматически — домашняя сеть");foreach(var a in Addresses())ips.Items.Add(a.Address.ToString());
   ips.SelectedIndex=Math.Max(0,ips.Items.IndexOf(preferred));
   var id=new TextBox{Text=tid,Bounds=new Rectangle(24,152,450,34)};
   var enable=new CheckBox{Text="Запускать туннель вместе с пультом",Checked=configured,Bounds=new Rectangle(24,196,460,35)};
   var phone=new CheckBox{Text="Доступ из APK вне дома · ключ connect до 24 ч",Checked=mobile,Bounds=new Rectangle(24,235,465,35)};
   var renew=new CheckBox{Text="Автовход через GitHub при истечении сессии",Checked=renewGitHub,Bounds=new Rectangle(24,274,465,35)};
   f.Controls.AddRange(new Control[]{ips,id,enable,phone,renew,
    new Label{Text="Локальный адрес ПК",Bounds=new Rectangle(24,20,450,26)},
    new Label{Text="ID личного Microsoft Dev Tunnel (необязательно)",Bounds=new Rectangle(24,113,450,28)},
    new Label{Text="Автовход может открыть вкладку браузера один раз.\nДля остальных изменений перезапусти пульт.\nИспользуй приватный туннель с одним портом 47321.",ForeColor=C(0xb9c2ce),Bounds=new Rectangle(24,321,460,96)}});
   var save=new Button{Text="Сохранить",Bounds=new Rectangle(24,430,450,42),BackColor=C(0xc0fa80),ForeColor=Color.Black,FlatStyle=FlatStyle.Flat};
   save.Click+=(s,e)=>{var name=id.Text.Trim();
    if((name!=""&&!tunnelName.IsMatch(name))||((enable.Checked||phone.Checked)&&name=="")){MessageBox.Show("Укажи ID туннеля без URL или отключи автозапуск туннеля.");return;}
    File.WriteAllLines(prefs,new[]{ips.SelectedIndex==0?"":ips.Text,name,enable.Checked?"on":"off",phone.Checked?"mobile":"local",renew.Checked?"renew-github":"manual"});
    renewGitHub=renew.Checked;if(recovery.Wanted)nextProbe=DateTime.UtcNow;f.Close();};
   f.Controls.Add(save);f.ShowDialog(this);
  }
 }
 static Bitmap Generate(string url){
  using(var gen=new QRCodeGenerator())using(var code=gen.CreateQrCode(url,QRCodeGenerator.ECCLevel.M))
  using(var qr=new QRCode(code))return qr.GetGraphic(8,Color.FromArgb(15,21,30),Color.White,true);
 }
 void NewRemote(string line,RunInfo run){
  var m=service.Match(line);if(!m.Success)return;
  string name=m.Groups[1].Value.ToLowerInvariant();
  BeginInvoke(new Action(()=>{
   if(attempt!=run||relay==null||relay.HasExited||!recovery.Wanted||IsDisposed||Disposing||linked)return;
   var bitmap=Generate("https://"+name+"/");
   remote=name;linked=true;
   recovery.Connected(DateTime.UtcNow);probe=null;nextProbe=renewGitHub?DateTime.UtcNow.AddSeconds(5):DateTime.UtcNow.AddMinutes(30);
   if(remotePic.Image!=null)remotePic.Image.Dispose();
   remotePic.Image=bitmap;copyRemote.Enabled=true;UpdateStatus();AnnounceState();
  }));
 }
 static string FindClient(){
  var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\WinGet\Packages");
  if(Directory.Exists(path))foreach(string dir in Directory.GetDirectories(path,"Microsoft.devtunnel_*")){
   string file=Path.Combine(dir,"devtunnel.exe");if(File.Exists(file))return file;
  }
  return null;
 }
 void ToggleTunnel(){
  if(recovery.Wanted){StopRelay();UpdateStatus();AnnounceState();return;}
  if(testing)return;
  if(tid==""){Preferences();return;}
  SetUpRelay();AnnounceState();
 }
}
}
