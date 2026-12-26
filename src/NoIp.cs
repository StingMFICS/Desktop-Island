using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Text.RegularExpressions;

namespace PeripheralBattery {
internal sealed partial class WakeLease {
 // Keep UPnP and DDNS operations isolated. A read-only probe never modifies a mapping.
 internal string VerifiedWan(string ip){
  var probe=new WakeLease(Path.GetDirectoryName(config));
  probe.Home(ip);
  var rule=probe.Find();
  Require(probe.Enabled && probe.Mine(rule) && rule["NewEnabled"].InnerText=="1" &&
          ValidLease(long.Parse(rule["NewLeaseDuration"].InnerText)));
  string wan=probe.Call("GetExternalIPAddress","")["NewExternalIPAddress"].InnerText;
  Require(NoIp.PublicV4(wan));
  return wan;
 }
 NoIp backup;
 internal NoIp Backup {get{return backup??(backup=new NoIp(this,Path.GetDirectoryName(config)));}}
}
internal sealed partial class Host {
 internal void ConfigureDns(string suggestion){if(!testing&&wake.Enabled)wake.Backup.Show(ip,suggestion);}
}
internal sealed partial class Island {
 internal void ConfigureDns(string suggestion){if(phone!=null)phone.ConfigureDns(suggestion);}
}

internal sealed class NoIp {
 readonly WakeLease owner;
 readonly string path;
 long due;
 int busy;
 string pending="";
 internal volatile string status="";
 internal sealed class Entry {
  public string Domain="",User="",Secret="",Confirmed="",Error="";
  public long Retry;
 }
 internal NoIp(WakeLease w,string folder){owner=w;path=Path.Combine(folder,"noip-v1.bin");}
 static string T(string ru,string en){return L.T(ru,en);}
 internal static bool PublicV4(string address){
  IPAddress parsed;
  if(!IPAddress.TryParse(address,out parsed)||parsed.ToString()!=address||parsed.AddressFamily!=AddressFamily.InterNetwork)return false;
  byte[] b=parsed.GetAddressBytes();int x=b[0],y=b[1],z=b[2];
  return x>0&&x<224&&x!=10&&x!=127&&!(x==100&&y>=64&&y<=127)&&!(x==169&&y==254)&&
   !(x==172&&y>=16&&y<=31)&&!(x==192&&(y==168||y==0&&(z==0||z==2)))&&
   !(x==198&&(y==18||y==19||y==51&&z==100))&&!(x==203&&y==0&&z==113);
 }
 internal static bool DomainOk(string s){
  return s.Length<=253&&s!="all.ddnskey.com"&&Regex.IsMatch(s,@"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z");
 }
 internal static string SingleA(IPAddress[] addresses){
  var v4=addresses.Where(x=>x.AddressFamily==AddressFamily.InterNetwork).Select(x=>x.ToString()).Distinct().ToArray();
  if(v4.Length!=1||!PublicV4(v4[0]))throw new InvalidDataException();
  return v4[0];
 }
 static string Resolve(string domain){return SingleA(Dns.GetHostAddresses(domain));}
 // Only Windows CurrentUser can decrypt. No plaintext fallback, exports or request logs.
 internal void Store(Entry e){
  byte[] raw=Encoding.UTF8.GetBytes(string.Join("\n",e.Domain,e.User,e.Secret,e.Confirmed,e.Retry.ToString(),e.Error));
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   byte[] blob=ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser);
   File.WriteAllBytes(temp,blob);
   if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
  }finally{Array.Clear(raw,0,raw.Length);if(File.Exists(temp))File.Delete(temp);}
 }
 internal Entry Load(){
  if(!File.Exists(path))return null;
  if(new FileInfo(path).Length>8192)throw new InvalidDataException();
  byte[] raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
  try{
   var v=Encoding.UTF8.GetString(raw).Split('\n');
   if(v.Length!=6||!DomainOk(v[0])||!PublicV4(v[3]))throw new InvalidDataException();
   return new Entry{Domain=v[0],User=v[1],Secret=v[2],Confirmed=v[3],Retry=long.Parse(v[4]),Error=v[5]};
  }finally{Array.Clear(raw,0,raw.Length);}
 }
 internal static string Classify(string reply,int http,string wan){
  string[] parts=reply.Trim().Split(new[]{' ','\t','\n','\r'},StringSplitOptions.RemoveEmptyEntries);
  string code=parts.Length==0?"":parts[0];
  if(http==200&&(code=="good"||code=="nochg")&&parts.Length==2&&parts[1]==wan)return "ok";
  if(http==429||http>=500||code=="911"||code=="dnserr")return "retry";
  if(code=="badauth"||code=="nohost"||code=="badagent"||code=="abuse"||code=="!donator")return code;
  return "HTTP "+http;
 }
 static string Submit(Entry data,string wan){
  if(!PublicV4(wan))throw new InvalidDataException();
  var req=(HttpWebRequest)WebRequest.Create("https://dynupdate.no-ip.com/nic/update?hostname=all.ddnskey.com&myip="+wan);
  req.Method="GET";req.AllowAutoRedirect=false;req.Proxy=null;req.KeepAlive=false;
  req.Timeout=12000;req.ReadWriteTimeout=12000;req.UserAgent="DesktopIsland NoIPBackup/1.0";
  byte[] auth=Encoding.UTF8.GetBytes(data.User+":"+data.Secret);
  try{req.Headers[HttpRequestHeader.Authorization]="Basic "+Convert.ToBase64String(auth);}
  finally{Array.Clear(auth,0,auth.Length);}
  HttpWebResponse resp;
  try{resp=(HttpWebResponse)req.GetResponse();}catch(WebException ex){resp=ex.Response as HttpWebResponse;if(resp==null)throw;}
  using(resp)using(var sr=new StreamReader(resp.GetResponseStream())){
   char[] buf=new char[512];int length=sr.ReadBlock(buf,0,buf.Length);
   return Classify(new string(buf,0,length),(int)resp.StatusCode,wan);
  }
 }
 internal static string Decide(Entry e,string wan,string dns,string previous,long now){
  if(e.Error!="")return "paused";
  if(!PublicV4(wan)||!PublicV4(dns))return "wait";
  if(dns==wan)return "same";
  if(wan==e.Confirmed&&now<e.Retry)return "stale";
  if(now<e.Retry&&wan!=e.Confirmed)return "wait";
  return previous==wan?"send":"confirm";
 }
 internal void Pulse(string ip,long now){
  if(now<Interlocked.Read(ref due)||Interlocked.CompareExchange(ref busy,1,0)!=0)return;
  Interlocked.Exchange(ref due,now+300);
  if(!owner.Enabled||!File.Exists(path)){Interlocked.Exchange(ref busy,0);return;}
  Task.Run(delegate{
   try{
    Entry e=Load();if(e==null)return;
    if(e.Error!=""){status=T("Пауза · ","Paused · ")+e.Error;return;}
    string wan=owner.VerifiedWan(ip),dns=Resolve(e.Domain);
    string action=Decide(e,wan,dns,pending,now);
    pending="";
    string time=DateTime.Now.ToString("HH:mm");
    if(action=="same"){
     if(wan!=e.Confirmed){e.Confirmed=wan;e.Retry=0;Store(e);}
     status=T("IP совпадает · ","IP matches · ")+time;
    }else if(action=="stale"){
     status=T("Жду синхронизации DNS","Waiting for DNS sync");
    }else if(action=="confirm"){
     pending=wan;Interlocked.Exchange(ref due,now+120);
     status=T("Повторная сверка через 2 мин","Recheck in 2 minutes");
     owner.Run(ip,null);
    }else if(action=="send"){
     if(!owner.Enabled||owner.VerifiedWan(ip)!=wan)return;
     // Persist the backoff before the request, including across restarts.
     e.Retry=now+3600;Store(e);
     string result=Submit(e,wan);
     if(result=="ok"){
      e.Confirmed=wan;e.Retry=now+3600;status=T("Обновлено · ","Updated · ")+time;
     }else if(result=="retry")status=T("Повтор через час","Retry in one hour");
     else{e.Error=result;status=T("Пауза · ","Paused · ")+result;}
     Store(e);
    }else status=T("Ожидание повтора","Waiting to retry");
   }catch{pending="";status=T("Проверю сеть позже","Will recheck network");}
   finally{Interlocked.Exchange(ref busy,0);}
  });
 }
 Form window;
 internal void Show(string ip,string suggestion){
  if(window!=null&&!window.IsDisposed){window.Activate();return;}
  Entry old=null;
  try{old=Load();}catch{status=T("Сохранённый ключ недоступен","Saved key unavailable");}
  var f=window=new Form{Text="Desktop Island  /  No-IP",ClientSize=new Size(500,468),StartPosition=FormStartPosition.CenterScreen,
   FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.None,
   Font=new Font("Segoe UI",10f),BackColor=Color.FromArgb(21,23,31),ForeColor=Color.White};
  var soft=Color.FromArgb(191,199,217);var green=Color.FromArgb(188,241,140);
  Func<int,int,string,Label> label=(top,height,text)=>{
   var l=new Label{Left=24,Top=top,Width=452,Height=height,Text=text,ForeColor=soft};f.Controls.Add(l);return l;};
  var title=label(19,38,T("Резервное обновление No-IP","No-IP backup updater"));
  title.ForeColor=Color.White;title.Font=new Font("Segoe UI",15,FontStyle.Bold);
  label(62,55,T("При смене IP приложение сверит DNS дважды и передаст No-IP адрес роутера. Используй отдельный DDNS Key только для этого домена.",
    "After a WAN change, the app checks DNS twice and sends the router address to No-IP. Use a DDNS Key for this host only."));
  Func<int,string,TextBox> field=(top,caption)=>{
   label(top,23,caption);
   var box=new TextBox{Left=24,Top=top+24,Width=452,MaxLength=253,Font=new Font("Segoe UI",11f),BorderStyle=BorderStyle.FixedSingle,
    ForeColor=Color.White,BackColor=Color.FromArgb(41,45,59)};
   f.Controls.Add(box);return box;};
  var host=field(126,T("Домен для телефона","Hostname used by your phone"));
  host.Text=old!=null?old.Domain:(DomainOk(suggestion)?suggestion:"");
  var user=field(190,T("Логин DDNS Key","DDNS Key username"));
  var pass=field(254,T("Пароль DDNS Key","DDNS Key password"));pass.UseSystemPasswordChar=true;
  label(320,46,T("Ключ шифруется для текущего пользователя Windows. Если IP отличается, потребуются твои действия.",
   "Windows protects this key for the current user. You will be asked to confirm an IP correction."));
  var state=label(368,39,status);state.ForeColor=green;
  Func<int,int,string,Button> button=(x,width,text)=>{
   var b=new Button{Left=x,Top=413,Height=36,Width=width,Text=text,FlatStyle=FlatStyle.Flat,ForeColor=soft,BackColor=f.BackColor};
   b.FlatAppearance.BorderSize=1;f.Controls.Add(b);return b;};
  var off=button(24,178,T("Отключить и забыть","Disable and forget"));off.Visible=File.Exists(path);
  var cancel=button(214,100,T("Закрыть","Close"));cancel.DialogResult=DialogResult.Cancel;f.CancelButton=cancel;
  var save=button(325,151,T("Сохранить","Save"));save.ForeColor=f.BackColor;save.BackColor=green;save.FlatAppearance.BorderSize=0;f.AcceptButton=save;
  bool checking=false;
  f.FormClosing+=(s,a)=>{if(checking&&a.CloseReason==CloseReason.UserClosing)a.Cancel=true;};
  f.FormClosed+=(s,a)=>{pass.Clear();user.Clear();window=null;};
  off.Click+=(s,a)=>{
   if(Interlocked.CompareExchange(ref busy,1,0)!=0){state.Text=T("Идёт проверка, повтори позже","Busy, try again shortly");return;}
   try{File.Delete(path);pending="";status="";f.Close();}
   catch{state.Text=T("Не удалось удалить ключ","Could not delete the key");}
   finally{Interlocked.Exchange(ref busy,0);}
  };
  save.Click+=async(s,a)=>{
   var e=new Entry{Domain=host.Text.Trim().ToLowerInvariant(),User=user.Text.Trim(),Secret=pass.Text};
   if(!DomainOk(e.Domain)||!Regex.IsMatch(e.User,@"\A[a-zA-Z0-9._+@-]{1,128}\z")||e.Secret.Length==0||e.Secret.IndexOfAny(new[]{'\r','\n'})>=0){
    state.Text=T("Проверь домен, логин и пароль ключа","Check hostname, username and password");return;}
   if(Interlocked.CompareExchange(ref busy,1,0)!=0){state.Text=T("Проверка занята, повтори позже","Busy, try again shortly");return;}
   checking=true;host.Enabled=user.Enabled=pass.Enabled=save.Enabled=cancel.Enabled=off.Enabled=false;
   state.Text=T("Сверяю DNS с адресом роутера…","Verifying hostname…");
   try{
    await Task.Run(delegate{
     string wan=owner.VerifiedWan(ip);
     e.Confirmed=wan;
    });
    string current=await Task.Run(()=>Resolve(e.Domain));
    if(current!=e.Confirmed){
     string prompt=T("Домен сейчас указывает на ","Hostname points to ")+current+"\r\n"+T("Домашний IP роутера — ","Router WAN IP is ")+e.Confirmed+"\r\n\r\n"+T("Обновить адрес через No-IP сейчас? Ключ должен быть привязан только к ","Update via No-IP now? Use a key assigned only to ")+e.Domain+".";
     if(MessageBox.Show(f,prompt,"No-IP",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){checking=false;host.Enabled=user.Enabled=pass.Enabled=save.Enabled=cancel.Enabled=off.Enabled=true;state.Text=T("Изменения отменены","Cancelled");return;}
     state.Text=T("Обновляю адрес…","Updating address…");
     string result=await Task.Run(()=>{
      if(owner.VerifiedWan(ip)!=e.Confirmed)throw new InvalidDataException();
      if(Resolve(e.Domain)==e.Confirmed)return "ok";
      return Submit(e,e.Confirmed);
     });
     if(result!="ok"){state.Text="No-IP · "+result;checking=false;host.Enabled=user.Enabled=pass.Enabled=save.Enabled=cancel.Enabled=off.Enabled=true;return;}
     e.Retry=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600;
    }
    Store(e);
    pending="";status=(current==e.Confirmed?T("IP совпадает · ","IP matches · "):T("Обновлено · ","Updated · "))+DateTime.Now.ToString("HH:mm");
    Interlocked.Exchange(ref due,0);checking=false;f.Close();
   }catch{
    state.Text=T("Не удалось сверить DNS и WAN или сохранить ключ","Cannot verify DNS and WAN or save the key");
    checking=false;host.Enabled=user.Enabled=pass.Enabled=save.Enabled=cancel.Enabled=off.Enabled=true;
   }finally{Interlocked.Exchange(ref busy,0);}
  };
  f.Shown+=(s,a)=>{if(host.Text!="")user.Focus();f.Activate();};
  f.Show();f.Activate();
 }
}
}
