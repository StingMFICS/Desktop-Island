using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Xml;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PeripheralBattery {
// Optional, locally configured IGD mapping. Only the PC may create or revoke it.
internal sealed partial class WakeLease {
 readonly string config,cache,disabled;
 string source,router,port,tag;
 const string service="urn:schemas-upnp-org:service:WANIPConnection:1";
 const int Lifetime=86400;
 internal volatile string status="";
 internal volatile bool active;
 int working;
 internal volatile string marker="";
 long nextCheck,lastSuccess,expires;
 internal long Expires{get{return active?Interlocked.Read(ref expires):0;}}
 const int Every=6*60*60;
 internal static long NextCheck(long now,bool ok){return now+(ok?Every:300);}
 internal void Pulse(string ip){
  long now=Epoch();Backup.Pulse(ip,now);if(now<Interlocked.Read(ref nextCheck))return;
  Interlocked.Exchange(ref nextCheck,now+60);
  if(Enabled)Run(ip,null);
 }
 internal void BeforePower(string ip){
  // Best effort only: never cancel shutdown or wait on an unresponsive router indefinitely.
  if(!Enabled || Epoch()-Interlocked.Read(ref lastSuccess)<15)return;
  Run(ip,null);
  var clock=System.Diagnostics.Stopwatch.StartNew();
  while(Volatile.Read(ref working)!=0 && clock.ElapsedMilliseconds<1800)Thread.Sleep(15);
 }
 internal WakeLease(string root){
  config=Path.Combine(root,"wake-home.ini");cache=Path.Combine(root,"wake-window.txt");
  disabled=Path.Combine(root,"wake-disabled.flag");
 }
 internal bool Configured{get{return File.Exists(config);}}
 internal bool Enabled{get{return Configured&&!File.Exists(disabled);}}
 static string Hex(byte[] bytes){return BitConverter.ToString(bytes).Replace("-","");}
 [DllImport("iphlpapi.dll")] static extern int SendARP(uint dest,uint src,byte[] mac,ref int length);
 static uint IpNumber(IPAddress a){return BitConverter.ToUInt32(a.GetAddressBytes(),0);}
 static bool Private(byte[] b){
  return b.Length==4&&(b[0]==10||b[0]==172&&b[1]>=16&&b[1]<=31||b[0]==192&&b[1]==168);
 }
 static void Require(bool good){if(!good)throw new InvalidOperationException();}
 // Observe the existing lease BEFORE the first renewal would erase the evidence.
 // No second router request. Only classifications, elapsed times and a UTC timestamp.
 volatile string initialRule="";
 bool inspected;
 [DllImport("kernel32.dll",EntryPoint="GetTickCount64")]static extern ulong UptimeMs();
 void InspectInitialRule(XmlElement entry,string external){
  if(inspected)return;
  try{
   long now=Epoch(),remaining;
   string state=entry==null?"missing":!Mine(entry)?"other":entry["NewEnabled"].InnerText!="1"?"disabled":"owned";
   string ttl=entry!=null&&long.TryParse(entry["NewLeaseDuration"].InnerText,out remaining)?remaining.ToString():"unknown";
   string wan="unknown",cached="unknown",samePort="unknown";
   if(File.Exists(cache)){
    var fields=File.ReadAllText(cache).Trim().Split('|');long last;
    if(fields.Length==3&&long.TryParse(fields[2],out last)){
     wan=fields[0]==external?"same":"changed";cached=(last-now).ToString();
     samePort=fields[1]==port?"same":"changed";
    }
   }
   initialRule=state=="owned"?L.T("проброс был активен","mapping was active"):
    state=="missing"?L.T("проброс отсутствовал","no mapping"):
    state=="disabled"?L.T("проброс был выключен","mapping was disabled"):L.T("другое правило","other mapping");
   if(wan=="changed")initialRule+=L.T(" · WAN изменился"," · WAN changed");
   string row=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",System.Globalization.CultureInfo.InvariantCulture)+
    " uptime_s="+(UptimeMs()/1000)+" mapping="+state+" router_s="+ttl+" cached_s="+cached+" wan="+wan+" port="+samePort;
   string path=Path.Combine(Path.GetDirectoryName(cache),"wake-start.log");
   var file=new FileInfo(path);
   string[] old=file.Exists&&file.Length<8192?File.ReadAllLines(path):new string[0];
   File.WriteAllLines(path,old.Skip(Math.Max(0,old.Length-15)).Concat(new[]{row}),new UTF8Encoding(false));
   inspected=true;
  }catch{} // A logging error must never block sending or renewing a wake request.
 }
 void Home(string bound){
  var fields=File.ReadAllText(config).Trim().Split('|');
  int p;Require(fields.Length==4);
  Require(int.TryParse(fields[3],out p)&&p>=49152&&p<=65535);
  port=p.ToString();tag="DesktopWake"+port;
  var gw=IPAddress.Parse(fields[0]);Require(Private(gw.GetAddressBytes()));
  var nic=NetworkInterface.GetAllNetworkInterfaces().Single(n=>n.NetworkInterfaceType==NetworkInterfaceType.Ethernet&&
     n.OperationalStatus==OperationalStatus.Up&&Hex(n.GetPhysicalAddress().GetAddressBytes())==fields[2]);
  var props=nic.GetIPProperties();
  Require(props.GatewayAddresses.Any(g=>g.Address.Equals(gw)));
  var local=props.UnicastAddresses.First(u=>Private(u.Address.GetAddressBytes())&&u.IPv4Mask!=null);
  var mask=IpNumber(local.IPv4Mask);
  Require((IpNumber(local.Address)&mask)==(IpNumber(gw)&mask));
  router=gw.ToString();source=local.Address.ToString();
  Require(source==bound);
  int size=6;var mac=new byte[6];
  Require(SendARP(IpNumber(gw),IpNumber(local.Address),mac,ref size)==0&&size==6&&Hex(mac)==fields[1]);
 }
 XmlElement Call(string method,string parameters){
  var req=(HttpWebRequest)WebRequest.Create("http://"+router+":5500/ctl/IPConn");
  req.Proxy=null;req.AllowAutoRedirect=false;req.Method="POST";req.Timeout=4500;req.ReadWriteTimeout=4500;
  req.KeepAlive=false;req.ContentType="text/xml; charset=utf-8";
  req.Headers.Add("SOAPAction","\""+service+"#"+method+"\"");
  var data=Encoding.ASCII.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>"+
   "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>"+
   "<u:"+method+" xmlns:u=\""+service+"\">"+parameters+"</u:"+method+"></s:Body></s:Envelope>");
  req.ContentLength=data.Length;
  using(var s=req.GetRequestStream())s.Write(data,0,data.Length);
  WebResponse response;
  try{response=req.GetResponse();}catch(WebException e){if(e.Response==null)throw;response=e.Response;}
  using(response)using(var input=response.GetResponseStream())
  using(var reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32768})){
   var doc=new XmlDocument{XmlResolver=null};doc.Load(reader);
   var error=doc.SelectSingleNode("//*[local-name()='errorCode']");
   if(error!=null&&error.InnerText=="714"&&method=="GetSpecificPortMappingEntry")return null;
   var result=doc.GetElementsByTagName(method+"Response",service);
   Require(error==null&&result.Count==1);
   return (XmlElement)result[0];
  }
 }
 string Key{get{return "<NewRemoteHost></NewRemoteHost><NewExternalPort>"+port+"</NewExternalPort><NewProtocol>UDP</NewProtocol>";}}
 XmlElement Find(){return Call("GetSpecificPortMappingEntry",Key);}
 bool Mine(XmlElement x){
  return x!=null&&x["NewPortMappingDescription"].InnerText==tag&&
    x["NewInternalPort"].InnerText==port&&x["NewInternalClient"].InnerText==source;
 }
 void Remove(){
  var row=Find();if(row==null)return;
  Require(Mine(row));Call("DeletePortMapping",Key);Require(Find()==null);
 }
 static long Epoch(){return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}
 internal static bool ValidLease(long duration){return duration>30&&duration<=Lifetime;}
 void Withdraw(){active=false;Interlocked.Exchange(ref expires,0);if(File.Exists(cache))File.Delete(cache);}
 void Apply(string bound){
  Home(bound);
  if(!Enabled){Remove();status=L.T("Выключено","Off");return;}
  var wan=Call("GetExternalIPAddress","")["NewExternalIPAddress"].InnerText;
  var addr=IPAddress.Parse(wan);var bytes=addr.GetAddressBytes();
  Require(bytes.Length==4&&!Private(bytes)&&bytes[0]>0&&bytes[0]<224&&!IPAddress.IsLoopback(addr)&&
   !(bytes[0]==100&&bytes[1]>=64&&bytes[1]<=127)&&!(bytes[0]==169&&bytes[1]==254));
  var old=Find();
  InspectInitialRule(old,wan);
  if(old!=null&&!Mine(old)){Withdraw();status=L.T("Порт занят на роутере","Router port is busy");return;}
  if(IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e=>e.Port==int.Parse(port))){
   Withdraw();if(old!=null)Remove();status=L.T("Порт занят на ПК","PC port is busy");return;
  }
  long begin=Epoch();
  try{
   Call("AddPortMapping",Key+"<NewInternalPort>"+port+"</NewInternalPort><NewInternalClient>"+source+
    "</NewInternalClient><NewEnabled>1</NewEnabled><NewPortMappingDescription>"+tag+
    "</NewPortMappingDescription><NewLeaseDuration>"+Lifetime+"</NewLeaseDuration>");
   var rule=Find();Require(Mine(rule)&&rule["NewEnabled"].InnerText=="1");
   long seconds=long.Parse(rule["NewLeaseDuration"].InnerText);
   Require(ValidLease(seconds));
   long end=begin+seconds-10;
   string tmp=cache+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{
    File.WriteAllText(tmp,addr+"|"+port+"|"+end,new UTF8Encoding(false));
    if(File.Exists(cache))File.Replace(tmp,cache,null);else File.Move(tmp,cache);
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
   using(var sha=System.Security.Cryptography.SHA256.Create()){
    marker=BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(addr+"|"+port+"|"+File.ReadAllText(config).Trim())),0,12).Replace("-","");
   }
   Interlocked.Exchange(ref expires,end);Interlocked.Exchange(ref lastSuccess,Epoch());
   active=true;
   status=L.T("До ","Until ")+DateTimeOffset.FromUnixTimeSeconds(end).ToLocalTime().ToString("dd.MM HH:mm");
  }catch{
   // A gateway may substitute a permanent lease. Never leave it in place.
   var row=Find();
   if(Mine(row)&&!ValidLease(long.Parse(row["NewLeaseDuration"].InnerText)))Remove();
   throw;
  }
 }
 internal void Run(string ip,bool? change){
  if(!Configured||Interlocked.CompareExchange(ref working,1,0)!=0)return;
  status=L.T("Проверка…","Checking…");
  Task.Run(async delegate{
   bool success=false;
   try{
    if(change==false)File.WriteAllText(disabled,"off");
    if(change==true&&File.Exists(disabled))File.Delete(disabled);
    if(!Enabled)Withdraw();
    for(int attempt=0;attempt<5;attempt++){
     try{Apply(ip);success=active&&Expires>Epoch()+Every;return;}catch{
      if(attempt==4)throw;
     }
     await Task.Delay(3000*(attempt+1));
    }
   }catch{status=Enabled?L.T("Не удалось продлить","Renewal failed"):L.T("Удаление не подтверждено","Removal not confirmed");}
   finally{Interlocked.Exchange(ref nextCheck,NextCheck(Epoch(),success));Interlocked.Exchange(ref working,0);}
  });
 }
 internal void Menu(ContextMenuStrip menu,string ip){
  if(!Configured)return;
  var sub=new ToolStripMenuItem(L.T("Пробуждение через интернет","Wake over Internet"));
  sub.DropDownItems.Add(new ToolStripMenuItem(status){Enabled=false});
  if(Enabled&&initialRule!="")sub.DropDownItems.Add(new ToolStripMenuItem(L.T("При запуске · ","At startup · ")+initialRule){Enabled=false});
  if(Enabled)sub.DropDownItems.Add(new ToolStripMenuItem(L.T("Каждые 6 ч и перед выключением","Every 6 h and before shutdown")){Enabled=false});
  sub.DropDownItems.Add(L.T("Продлить на 24 часа","Renew for 24 hours"),null,(s,e)=>Run(ip,true));
  if(Enabled)sub.DropDownItems.Add(L.T("Отключить и убрать проброс","Disable and remove mapping"),null,(s,e)=>Run(ip,false));
  if(Enabled){
   var dns=Backup;
   sub.DropDownItems.Add(new ToolStripSeparator());
   sub.DropDownItems.Add(L.T("Резерв No-IP…","No-IP backup…"),null,(s,e)=>dns.Show(ip,""));
   if(dns.status!="")sub.DropDownItems.Add(new ToolStripMenuItem("No-IP · "+dns.status){Enabled=false});
  }
  sub.Enabled=working==0;menu.Items.Add(sub);
 }
}
internal sealed partial class Host {
 readonly WakeLease wake=new WakeLease(folder);
 internal void InitWake(){if(!testing&&ip!=""&&wake.Enabled)wake.Run(ip,null);}
 // This hidden top-level window is created even when the tray is collapsed.
 protected override void WndProc(ref Message msg){
  if(!testing&&ready&&wake!=null){
   try{
    if(msg.Msg==0x11 && (msg.LParam.ToInt64()&0x80000000L)==0)wake.BeforePower(ip);
    if(msg.Msg==0x218 && msg.WParam.ToInt64()==18 && wake.Enabled)wake.Run(ip,null);
   }catch{}
  }
  base.WndProc(ref msg);
 }
 internal void WakeMenu(ContextMenuStrip menu){if(!testing)wake.Menu(menu,ip);}
}
internal sealed partial class Island {
 internal void AddWakeMenu(ContextMenuStrip menu){if(phone!=null)phone.WakeMenu(menu);}
}
}
