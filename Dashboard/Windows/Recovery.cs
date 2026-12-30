using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace PeripheralBattery {
// All transitions run on the Dashboard UI thread. A stopped service never
// restarts on a delayed callback. Browser renewal is an explicit per-PC option.
internal sealed class TunnelRecovery {
 static readonly int[] delays={5,15,30,60,120,300};
 int failures;
 internal bool Wanted,NeedsLogin;
 internal DateTime Due=DateTime.MaxValue,ConnectedAt=DateTime.MinValue;
 internal void Enable(DateTime now){
  Wanted=true;NeedsLogin=false;failures=0;ConnectedAt=DateTime.MinValue;Due=now;
 }
 internal void Cancel(){
  Wanted=NeedsLogin=false;failures=0;ConnectedAt=DateTime.MinValue;Due=DateTime.MaxValue;
 }
 internal bool Ready(DateTime now){return Wanted&&!NeedsLogin&&now>=Due;}
 internal void Starting(){Due=DateTime.MaxValue;}
 internal void Connected(DateTime now){
  if(!Wanted)return;
  ConnectedAt=now;Due=DateTime.MaxValue;NeedsLogin=false;
 }
 internal void Failed(DateTime now,bool auth){
  if(!Wanted)return;
  if(ConnectedAt!=DateTime.MinValue&&now-ConnectedAt>=TimeSpan.FromMinutes(1))failures=0;
  ConnectedAt=DateTime.MinValue;
  if(auth||NeedsLogin){NeedsLogin=true;Due=DateTime.MaxValue;return;}
  Due=now.AddSeconds(delays[failures]);failures=Math.Min(failures+1,delays.Length-1);
 }
 internal void Checked(DateTime now,bool signedIn,bool linked){
  if(!Wanted)return;
  if(!signedIn){NeedsLogin=true;Due=DateTime.MaxValue;return;}
  if(NeedsLogin&&!linked)Enable(now);
  NeedsLogin=false;
 }
 internal static bool AuthError(string s){
  if(String.IsNullOrEmpty(s))return false;
  s=s.ToLowerInvariant();
  return s.Contains("login token expired")||s.Contains("login token has expired")||
    s.Contains("not logged in")||s.Contains("not signed in")||s.Contains("login required")||
    s.Contains("please log in")||s.Contains("please login")||s.Contains("run 'devtunnel user login")||
    s.Contains("run \"devtunnel user login");
 }
}

// Limit this job to the exact child that hosts the configured tunnel. If the
// application is terminated, Windows releases it without touching other tunnels.
internal static class TunnelOwner {
 [StructLayout(LayoutKind.Sequential)] struct Basic {
  public long ProcessTime,JobTime;
  public uint Flags;
  public UIntPtr MinWorking,MaxWorking;
  public uint MaxProcesses;
  public UIntPtr Affinity;
  public uint Priority,Scheduling;
 }
 [StructLayout(LayoutKind.Sequential)] struct Limits {
  public Basic Basic;
  public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;
  public UIntPtr ProcessMemory,JobMemory,PeakProcess,PeakJob;
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
 [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(SafeFileHandle h,int kind,ref Limits info,int bytes);
 [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(SafeFileHandle h,IntPtr process);
 [DllImport("kernel32.dll")] static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
 internal static void PrivateSocket(System.Net.Sockets.Socket socket){
  // Redirected child output uses inheritable pipes. Never pass the listener along.
  if(!SetHandleInformation(socket.Handle,1,0))throw new System.ComponentModel.Win32Exception();
 }
 internal static SafeFileHandle Attach(Process child){
  SafeFileHandle h=null;
  try{
   h=CreateJobObject(IntPtr.Zero,null);
   var info=new Limits();info.Basic.Flags=0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
   if(!h.IsInvalid&&SetInformationJobObject(h,9,ref info,Marshal.SizeOf(typeof(Limits)))&&
     AssignProcessToJobObject(h,child.Handle))return h;
  }catch{}
  if(h!=null)h.Dispose();
  return null; // A restrictive outer job may prevent nesting. Normal cleanup still applies.
 }
}

// Only the local CLI's account status may request renewal. Network responses,
// phone requests and host stderr can request a probe but cannot open a URL.
internal sealed class GitHubRenewal {
 internal const int Unknown=0,Valid=1,SignedOut=2,Expired=3,ValidGitHub=4;
 readonly string marker;
 internal GitHubRenewal(string dir){marker=Path.Combine(dir,"github-reauth.pending");}
 internal static int Classify(string status,string provider){
  if(String.IsNullOrWhiteSpace(status))return Unknown;
  bool github=String.Equals(provider,"github",StringComparison.OrdinalIgnoreCase);
  string s=status.Trim().ToLowerInvariant();
  if(s.Contains("not logged in")||s.Contains("not signed in")||s.Contains("logged out")||s.Contains("signed out"))return SignedOut;
  if(s.Contains("login token expired")||s.Contains("login token has expired")||
     s=="token expired"||s=="token expired."||s=="expired")
    return github||String.IsNullOrWhiteSpace(provider)?Expired:SignedOut;
  if(TunnelRecovery.AuthError(s))return SignedOut;
  if(String.IsNullOrEmpty(provider)||s.Contains("expired")||s.Contains("failed"))return Unknown;
  return github?ValidGitHub:Valid;
 }
 internal static bool SignedIn(int state){return state==Valid||state==ValidGitHub;}
 internal bool Observe(int state,bool enabled,bool wanted,bool testing,bool inFlight){
  if(testing||!enabled||!wanted||inFlight||state==Unknown)return false;
  try{
   // Only a confirmed GitHub session rearms automatic login. A manual logout,
   // account change, cancelled prompt or restart must not reopen the browser.
   if(state==ValidGitHub){
    if(File.Exists(marker)&&(File.GetAttributes(marker)&FileAttributes.ReparsePoint)==0&&new FileInfo(marker).Length==0)
     File.Delete(marker);
    return false;
   }
   if((File.GetAttributes(Path.GetDirectoryName(marker))&FileAttributes.ReparsePoint)!=0)return false;
   if(!File.Exists(marker)){
    using(File.Open(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
    return state==Expired;
   }
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return false;
 }
}

internal sealed partial class Host {
 sealed class RunInfo {
  internal volatile bool auth;
  internal int streams;
  internal DateTime started,exitSeen=DateTime.MinValue;
  internal SafeFileHandle owner;
 }
 readonly TunnelRecovery recovery=new TunnelRecovery();
 RunInfo attempt;
 bool missingClient;
 DateTime nextProbe=DateTime.MaxValue;
 Task<int> probe;
 const int Unknown=GitHubRenewal.Unknown;
 readonly GitHubRenewal renewal=new GitHubRenewal(folder);
 bool renewGitHub;
 sealed class Account {public string status{get;set;}public string provider{get;set;}}
 Process browserLogin;
 string shownState="";
 bool warned;
 internal bool SignInRequired {get{return recovery.NeedsLogin;}}
 string TunnelLabel(){
  if(browserLogin!=null)return "Ожидаю входа в браузере";
  if(recovery.NeedsLogin)return "Нужен вход в Dev Tunnels";
  if(linked)return "Туннель активен";
  if(relay!=null)return "Подключаю туннель…";
  if(missingClient)return "Проверь клиент Dev Tunnels";
  if(!recovery.Wanted)return "Туннель выключен";
  int left=(int)Math.Max(0,Math.Ceiling((recovery.Due-DateTime.UtcNow).TotalSeconds));
  return "Повтор через "+left+" с";
 }
 internal string InternetState {
  get{
   if(browserLogin!=null)return L.T("Заверши вход в браузере","Finish signing in in your browser");
   if(SignInRequired)return L.T("Dashboard · нужен вход в Dev Tunnels","Dashboard · sign in to Dev Tunnels");
   if(missingClient)return L.T("Клиент Dev Tunnels не найден","Dev Tunnels client missing");
   if(linked)return local?L.T("Домашняя сеть и интернет","Home network and internet"):L.T("Интернет · домашняя сеть недоступна","Internet · home network unavailable");
   if(recovery.Wanted)return L.T("Восстанавливаю туннель…","Reconnecting to tunnel…");
   return local?L.T("Домашняя сеть","Home network"):L.T("Нет домашней сети","LAN unavailable");
  }
 }
 void AnnounceState(){
  var state=InternetState;if(shownState==state)return;
  shownState=state;
#if UNIFIED
  if(island!=null&&!testing)island.PhoneStateChanged(this,SignInRequired&&!warned);
#endif
  warned=SignInRequired;
  if(Visible)UpdateStatus();
 }
 void SetUpRelay(){
  recovery.Enable(DateTime.UtcNow);missingClient=false;StartRelay();
 }
 void StartRelay(){
  if(testing||relay!=null||!recovery.Ready(DateTime.UtcNow)||tid==""||IsDisposed||Disposing)return;
  recovery.Starting();var run=new RunInfo{started=DateTime.UtcNow};attempt=run;
  try{
   var file=FindClient();if(file==null){missingClient=true;throw new FileNotFoundException();}
   missingClient=false;
   var p=new Process{StartInfo=new ProcessStartInfo(file,"host "+tid+" --host-header unchanged --origin-header unchanged"){
    WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
   relay=p;
   DataReceivedEventHandler listen=(sender,e)=>{
    if(e.Data==null){Interlocked.Increment(ref run.streams);return;}
    if(TunnelRecovery.AuthError(e.Data))run.auth=true;
    if(!IsDisposed&&service.IsMatch(e.Data))try{NewRemote(e.Data,run);}catch(InvalidOperationException){}
   };
   p.OutputDataReceived+=listen;p.ErrorDataReceived+=listen;
   p.Start();run.owner=TunnelOwner.Attach(p);p.BeginOutputReadLine();p.BeginErrorReadLine();
  }catch{RelayFailed(false);}
  UpdateStatus();
 }
 void RelayFailed(bool expired){
  ReleaseRelay();var now=DateTime.UtcNow;
  recovery.Failed(now,expired);
  if(recovery.NeedsLogin)nextProbe=renewGitHub?now.AddSeconds(3):now.AddMinutes(1);
  else if(!missingClient)nextProbe=now;
 }
 void StopRelay(){
  recovery.Cancel();missingClient=false;nextProbe=DateTime.MaxValue;
  if(browserLogin!=null){browserLogin.Dispose();browserLogin=null;}
  ReleaseRelay();
 }
 void ReleaseRelay(){
  probe=null;var old=attempt;attempt=null;
  var p=relay;relay=null;linked=false;remote="";ClearGrant();
  copyRemote.Enabled=false;
  if(remotePic.Image!=null){remotePic.Image.Dispose();remotePic.Image=null;}
  if(old!=null&&old.owner!=null)old.owner.Dispose();
  if(p==null)return;
  try{if(!p.HasExited)p.Kill();p.WaitForExit(1500);}catch{}finally{p.Dispose();}
 }
 static int AccountState(){
  try{
   var file=FindClient();if(file==null)return Unknown;
   var data=ReadJson<Account>(file,"user show");
   if(data!=null)return GitHubRenewal.Classify(data.status,data.provider);
  }catch{}
  return Unknown;
 }
 void PulseRelay(){
  if(testing||!recovery.Wanted)return;
  var now=DateTime.UtcNow;
  if(browserLogin!=null&&browserLogin.HasExited){
   bool success=browserLogin.ExitCode==0;browserLogin.Dispose();browserLogin=null;
   if(success){
    recovery.Checked(now,true,linked);
    retry=DateTime.MinValue;nextProbe=now.AddSeconds(5);
   }else nextProbe=now;
  }
  if(relay!=null){
   if(relay.HasExited){
    if(attempt.exitSeen==DateTime.MinValue)attempt.exitSeen=now;
    // Leave at most one second for both async readers to deliver the last error.
    if(Volatile.Read(ref attempt.streams)>=2||(now-attempt.exitSeen).TotalSeconds>=1)RelayFailed(attempt.auth);
   }else if(!linked&&(now-attempt.started).TotalSeconds>90)RelayFailed(attempt.auth);
  }
  if(probe!=null&&probe.IsCompleted){
   int result=probe.Status==TaskStatus.RanToCompletion?probe.Result:Unknown;probe=null;
   if(result!=Unknown){
    bool was=recovery.NeedsLogin,valid=GitHubRenewal.SignedIn(result);recovery.Checked(now,valid,linked);
    if(was&&valid)retry=DateTime.MinValue;
    if(renewal.Observe(result,renewGitHub,recovery.Wanted,testing,browserLogin!=null))BeginSignIn(true);
   }
   nextProbe=now.AddMinutes(result==Unknown||recovery.NeedsLogin?1:30);
  }
  if(browserLogin==null&&probe==null&&now>=nextProbe){
   nextProbe=now.AddMinutes(1);
   probe=Task.Run<int>(()=>AccountState());
  }
  if(relay==null&&browserLogin==null&&recovery.Ready(now))StartRelay();
  AnnounceState();
 }
 void RequestSignIn(){
  if(testing||!recovery.Wanted||!SignInRequired||browserLogin!=null)return;
  var menu=new ContextMenuStrip();
  menu.Items.Add("GitHub",null,(s,e)=>BeginSignIn(true));
  menu.Items.Add("Microsoft",null,(s,e)=>BeginSignIn(false));
  menu.Items.Add("Уже вошёл · проверить",null,(s,e)=>nextProbe=DateTime.UtcNow);
  menu.Closed+=(s,e)=>{if(!IsDisposed&&IsHandleCreated)BeginInvoke(new Action(menu.Dispose));else menu.Dispose();};
  menu.Show(copyRemote,new Point(0,copyRemote.Height));
 }
 void BeginSignIn(bool github){
  if(testing||!recovery.Wanted||!SignInRequired||browserLogin!=null)return;
  try{
   var file=FindClient();if(file==null)throw new FileNotFoundException();
   probe=null;
   browserLogin=Process.Start(new ProcessStartInfo(file,"user login "+(github?"--github":"--entra")+" --use-browser-auth"){
    WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true});
   AnnounceState();
  }catch{MessageBox.Show(this,"Проверь установку Microsoft Dev Tunnels.","Desktop Island");}
 }
}
}
