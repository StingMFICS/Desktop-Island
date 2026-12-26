using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PeripheralBattery {
internal sealed partial class Host {
 // Read one fixed, signed build beside the EXE. No client-supplied filenames.
 sealed class AndroidRelease {
  public string Digest, Json;
  public byte[] Contents;
  public static AndroidRelease Read(){
   try{
    string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PC-Dashboard.apk");

    byte[] data;
    using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
     if(stream.Length<4096||stream.Length>8388608)return null;
     data=new byte[(int)stream.Length];
     for(int pos=0;pos<data.Length;){
      int n=stream.Read(data,pos,data.Length-pos);
      if(n==0)return null;pos+=n;
     }
    }
    using(var buffer=new MemoryStream(data,false))
    using(var zip=new ZipArchive(buffer,ZipArchiveMode.Read)){
     var meta=zip.GetEntry("assets/dashboard-version.txt");
     if(meta==null||meta.Length<3||meta.Length>64||zip.GetEntry("AndroidManifest.xml")==null||zip.GetEntry("classes.dex")==null)return null;
     var info=new byte[65];int total=0;
     using(var s=meta.Open()){
      while(total<info.Length){int n=s.Read(info,total,info.Length-total);if(n==0)break;total+=n;}
     }
     if(total!=meta.Length)return null;
     var m=Regex.Match(Encoding.ASCII.GetString(info,0,total),@"\A([1-9][0-9]{0,8})\|([0-9]{1,6}(?:\.[0-9]{1,6}){1,3})\z");
     if(!m.Success)return null;
     string sha;
     using(var digest=SHA256.Create())sha=BitConverter.ToString(digest.ComputeHash(data)).Replace("-","");
     return new AndroidRelease{Digest=sha,Contents=data,
      Json="{\"code\":"+m.Groups[1].Value+",\"name\":\""+m.Groups[2].Value+"\",\"bytes\":"+data.Length+",\"sha\":\""+sha+"\"}"};
    }
   }catch{return null;}
  }
 }
 AndroidRelease latest;
 Task<AndroidRelease> reading;
 DateTime nextUpdateRead;
 DateTime lastManual;
 string ReleaseDetails(bool manual){
  var now=DateTime.UtcNow;
  if(reading!=null&&reading.IsCompleted){
   latest=reading.Result;reading=null;
   nextUpdateRead=now.AddSeconds(latest==null?10:30);
  }
  if(manual&&(now-lastManual).TotalSeconds>3){
   lastManual=now;latest=AndroidRelease.Read();reading=null;nextUpdateRead=now.AddSeconds(30);
  }
  if(reading==null&&now>=nextUpdateRead)reading=Task.Run(()=>AndroidRelease.Read());
  if(latest==null&&reading!=null)return "";
  return ",\"androidRelease\":"+(latest==null?"null":latest.Json);
 }
 Result Download(string sha){
  if(latest==null||!Equal(sha,latest.Digest))return new Result(409);
  return new Result(200,latest.Contents,"application/vnd.android.package-archive");
 }
}
}