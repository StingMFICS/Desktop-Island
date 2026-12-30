using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace PeripheralBattery {
internal static class Updates {
 const string PublicKey="<RSAKeyValue><Modulus>mqKnP0fIbHsC3ZAnC6Ns/rh3kYvI0nwZ176bo8e+BcA+CBSTTPdwH8pqqpXkqitg0a7Irrmc2N7KixzrZ+FdoKFezRaz+p/EUdihaN6KffaDNQf5HpguZXWuHA7efuPl/IvALm97rML824OoH8OREsn7JNTVPkDRch6yWVKodbBRFSvPUqxEgerMt7j3KydgIZ2nGxI25HqtAK6+4ZeS0AGHtJqDODGfOQ6u/DbbklbQ3etLLv7UpnylLjiern2G8nDWkMbXcq/Biqs1RQL2NpaPu/KrcMgKDZEvkSGoUPT00viN4rhqp5C8Ksjy3lo8qkJxoRbu1vivW3c3WL1SyNF7rDzrcVtHemDUBCtUcfa7IAq00hJw7JRPjl+bS7APPJ/naBva1vc/fwux7g6X2t3fhC+vlWkej82rqg50mj91D84d8crxhK+kagxoHxuN8zlNHmY1XW4QZmKaJU1umdkPb3Rc3mJsAHEEk/SEKTmH10QvpBqTE1flOQLx2G7d</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
 const string Server="https://api.github.com/repos/StingMFICS/Desktop-Island/contents/downloads/";
 static readonly string root=Application.StartupPath;
 static readonly string pending=Path.Combine(root,"DesktopIsland.pending.exe");
 static readonly string manifest=Path.Combine(root,"DesktopIsland.pending.sig");
 static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
 static int busy;
 static volatile int state;
 internal static string Message{
  get{
   switch(state){
    case 1:return L.T("Установлена последняя версия.","You have the latest version.");
    case 2:return L.T("Подпись проверена. Обновление установится при следующем запуске.","Signature verified. Update will install on next launch.");
    case 3:return L.T("Подписанная сборка пока недоступна. Проверь страницу проекта.","Signed release unavailable. Check the project page.");
    case 4:return L.T("Не удалось проверить пакет или сохранить его. Версия не изменена.","Cannot verify or save this package. Your version is unchanged.");
    case 5:return L.T("Проверяю GitHub…","Checking GitHub…");
    default:return L.T("Обновления проверяются раз в сутки во время работы приложения. Установка при следующем запуске.","Checks daily while the app runs. Updates install at the next launch.");
   }
  }
 }
 static byte[] Fetch(string name){
  var request=(HttpWebRequest)WebRequest.Create(Server+name+"?ref=main");
  request.Method="GET";request.AllowAutoRedirect=false;request.Timeout=15000;request.ReadWriteTimeout=15000;
  request.UserAgent="Desktop-Island/5.7";request.Accept="application/vnd.github.raw+json";


  using(var response=(HttpWebResponse)request.GetResponse()){
   if(response.StatusCode!=HttpStatusCode.OK)throw new WebException();
   using(var stream=response.GetResponseStream())using(var bytes=new MemoryStream()){
    byte[] buf=new byte[16384];int n;
    while((n=stream.Read(buf,0,buf.Length))>0){if(bytes.Length+n>8000000)throw new InvalidDataException();bytes.Write(buf,0,n);}
    return bytes.ToArray();
   }
  }
 }
 internal static Version Verify(string text,byte[] content){
  var a=text.Trim().Split('|');if(a.Length!=3)throw new InvalidDataException();
  using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
   rsa.FromXmlString(PublicKey);
   if(!rsa.VerifyData(Encoding.ASCII.GetBytes("DesktopIsland-x64|"+a[0]+"|"+a[1]),"SHA256",Convert.FromBase64String(a[2])))throw new InvalidDataException();
  }
  if(content!=null)using(var h=SHA256.Create()){
   if(Convert.ToBase64String(h.ComputeHash(content))!=a[1])throw new InvalidDataException();
  }
  return new Version(a[0]);
 }
 internal static void Check(){
  if(Interlocked.Exchange(ref busy,1)!=0)return;
  state=5;
  try{
   string proof=Encoding.ASCII.GetString(Fetch("stable.sig"));
   if(Verify(proof,null)<=Current){state=1;return;}
   var data=Fetch("DesktopIsland.exe");Verify(proof,data);
   File.WriteAllBytes(pending,data);File.WriteAllText(manifest,proof,Encoding.ASCII);state=2;
  }catch(WebException){state=3;}catch{state=4;}finally{Interlocked.Exchange(ref busy,0);}
 }
 internal static bool Pending(){
  if(!File.Exists(manifest)||!File.Exists(pending))return false;
  try{
   using(var file=File.OpenRead(pending)){
    var v=Verify(File.ReadAllText(manifest),File.ReadAllBytes(pending));
    if(v>Current){
     Process.Start(new ProcessStartInfo(pending,"--complete-update "+Process.GetCurrentProcess().Id){UseShellExecute=false,WorkingDirectory=root});
     return true;
    }
   }
   File.Delete(manifest);File.Delete(pending);
  }catch{state=4;}
  return false;
 }
 internal static bool Apply(string[] args){
  if(args.Length!=2||args[0]!="--complete-update")return false;
  if(!String.Equals(Application.ExecutablePath,pending,StringComparison.OrdinalIgnoreCase))return true;
  string dest=Path.Combine(root,"DesktopIsland.exe"),temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   var binary=File.ReadAllBytes(pending);
   if(Verify(File.ReadAllText(manifest),binary)!=Current)return true;
   try{using(var prior=Process.GetProcessById(int.Parse(args[1])))if(!prior.WaitForExit(15000))return true;}catch(ArgumentException){}
   if(new Version(FileVersionInfo.GetVersionInfo(dest).FileVersion)>=Current)return true;
   File.WriteAllBytes(temp,binary);
   File.Replace(temp,dest,Path.Combine(root,"DesktopIsland.previous.exe"));
   Process.Start(new ProcessStartInfo(dest){WorkingDirectory=root,UseShellExecute=false});
  }catch{MessageBox.Show(L.T("Обновление не установлено. Проверь доступ к папке.","Update failed. Check folder permissions."),"Desktop Island");}
  return true;
 }
}
}
