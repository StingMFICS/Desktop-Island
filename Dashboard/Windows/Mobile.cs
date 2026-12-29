using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

namespace PeripheralBattery {
internal sealed partial class Host {
 bool mobile;
 sealed class Port {public int portNumber{get;set;}public string protocol{get;set;}}
 sealed class Ports {public Port[] ports{get;set;}}
 sealed class TicketInfo {
  public string token{get;set;}
  public string expiration{get;set;}
  public string scope{get;set;}
 }
 sealed class Grant {public string value;public DateTime until;}
 Task<Grant> issuing;
 DateTime retry;
 Grant grant;
 void ClearGrant(){grant=null;issuing=null;retry=DateTime.MinValue;}
 static string MobileProof(string session,string host){
  if(session.Length!=64)return "";
  using(var mac=new HMACSHA256(Encoding.ASCII.GetBytes(session))){
   return BitConverter.ToString(mac.ComputeHash(Encoding.ASCII.GetBytes("PC Dashboard/https://"+host+"/"))).Replace("-","");
  }
 }
 static T ReadJson<T>(string file,string args){
  var si=new ProcessStartInfo(file,args+" --json"){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
  using(var proc=Process.Start(si)){
   var output=proc.StandardOutput.ReadToEndAsync();proc.BeginErrorReadLine();
   if(!proc.WaitForExit(30000)){try{proc.Kill();}catch{}throw new TimeoutException();}
   if(proc.ExitCode!=0||!output.Wait(2000))throw new IOException();
   return new JavaScriptSerializer().Deserialize<T>(output.Result);
  }
 }
 static Grant Issue(string id){
  try{
   var file=FindClient();if(file==null||!tunnelName.IsMatch(id))return null;
   // A connect grant covers every port. Only allow a dedicated dashboard tunnel.
   var list=ReadJson<Ports>(file,"port list "+id).ports;
   if(list==null||list.Length!=1||list[0].portNumber!=47321||list[0].protocol!="http")return null;
   var result=ReadJson<TicketInfo>(file,"token "+id+" --scopes connect");
   DateTime expires;
   if(result.scope!="connect"||!Regex.IsMatch(result.token,@"\A[A-Za-z0-9._-]{64,4096}\z")||
      !DateTime.TryParseExact(result.expiration,"yyyy-MM-dd HH:mm:ss 'UTC'",CultureInfo.InvariantCulture,
       DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out expires)||
      expires<DateTime.UtcNow.AddMinutes(2)||expires>DateTime.UtcNow.AddHours(24).AddMinutes(1))return null;
   return new Grant{value=result.token,until=expires};
  }catch{return null;}
 }
 string MobileDetails(bool requested){
  if(!mobile)return ",\"mobile\":false";
  if(!requested)return ",\"mobile\":true";
  var now=DateTime.UtcNow;
  if(issuing!=null&&issuing.IsCompleted){
   var fresh=issuing.Result;issuing=null;
   if(fresh!=null)grant=fresh;
   else{retry=now.AddSeconds(35);if(!SignInRequired)nextProbe=now;}
  }
  if(grant!=null&&grant.until>now.AddHours(12)){
   return ",\"mobile\":true,\"grant\":\""+grant.value+"\",\"expires\":"+
    new DateTimeOffset(grant.until).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
  }
  if(issuing==null&&!SignInRequired&&now>=retry)issuing=Task.Run(()=>Issue(tid));
  return ",\"mobile\":true,\"pendingKey\":"+(issuing!=null?"true":"false");
 }
}
}
