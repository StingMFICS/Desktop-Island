using System;
using System.IO;
using System.Globalization;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

[assembly:AssemblyVersion("6.0.5.0")]
[assembly:AssemblyProduct("Desktop Island Setup")]
internal sealed class Setup:Form {
 const string key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DesktopIsland";
 static string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Desktop Island");
 static string App{get{return Path.Combine(home,"DesktopIsland.exe");}}
 static string SetupFile{get{return Path.Combine(home,"Setup.exe");}}
 static string Link{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Desktop Island.lnk");}}
 static bool ru=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";
 static string T(string a,string b){return ru?a:b;}
 static bool Running(){
  Mutex mutex;
  if(!Mutex.TryOpenExisting(@"Local\PeripheralBatteryMonitor",out mutex))return false;
  mutex.Dispose();return true;
 }
 static string Quote(string s){return "\""+s+"\"";}
 internal static void CopyPayload(string path){
  Directory.CreateDirectory(path);
  string target=Path.Combine(path,"DesktopIsland.exe");
  string tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
  using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
  using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)){data.CopyTo(output);}
  if(File.Exists(target)){
   var v=FileVersionInfo.GetVersionInfo(target);
   if(v.ProductName!="Desktop Island"||new Version(v.FileVersion)>new Version(FileVersionInfo.GetVersionInfo(tmp).FileVersion)){
    File.Delete(tmp);throw new IOException(T("В этой папке есть другая или более новая программа.","A different or newer app already exists here."));
   }
   File.Replace(tmp,target,null);
  }else File.Move(tmp,target);
 }
 static void Install(){
  if(Running())throw new IOException(T("Закрой Desktop Island через значок в трее.","Quit Desktop Island from the tray first."));
  CopyPayload(home);
  if(!Application.ExecutablePath.Equals(SetupFile,StringComparison.OrdinalIgnoreCase))File.Copy(Application.ExecutablePath,SetupFile,true);
  dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
  dynamic shortcut=shell.CreateShortcut(Link);
  shortcut.TargetPath=App;shortcut.WorkingDirectory=home;shortcut.IconLocation=App+",0";shortcut.Save();
  using(var k=Registry.CurrentUser.CreateSubKey(key)){
   k.SetValue("DisplayName","Desktop Island");k.SetValue("DisplayVersion","6.0.5");
   k.SetValue("InstallLocation",home);k.SetValue("DisplayIcon",App);
   k.SetValue("UninstallString",Quote(SetupFile)+" --remove");
   k.SetValue("NoModify",1);k.SetValue("NoRepair",1);
  }
  Process.Start(new ProcessStartInfo(App){UseShellExecute=false,WorkingDirectory=home});
 }
 static void Remove(){
  if(Running())throw new IOException(T("Закрой Desktop Island через значок в трее.","Quit Desktop Island from the tray first."));
  using(var k=Registry.CurrentUser.OpenSubKey(key)){
   if(k==null||!home.Equals(k.GetValue("InstallLocation")))return;
  }
  if(File.Exists(App)&&FileVersionInfo.GetVersionInfo(App).ProductName!="Desktop Island")throw new IOException(App);
  if(MessageBox.Show(T("Удалить Desktop Island? Настройки сохранятся.","Uninstall Desktop Island? Preferences will be kept."),"Desktop Island",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  if(File.Exists(Link)){
   dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
   dynamic shortcut=shell.CreateShortcut(Link);
   if(String.Equals((string)shortcut.TargetPath,App,StringComparison.OrdinalIgnoreCase))File.Delete(Link);
  }
  foreach(string name in new[]{"DesktopIsland.exe","DesktopIsland.previous.exe","DesktopIsland.pending.exe","DesktopIsland.pending.sig","Setup.exe"}){
   string file=Path.Combine(home,name);
   if(!File.Exists(file))continue;
   if(name.EndsWith(".exe")&&FileVersionInfo.GetVersionInfo(file).ProductName!=(name=="Setup.exe"?"Desktop Island Setup":"Desktop Island"))continue;
   File.Delete(file);
  }
  Registry.CurrentUser.DeleteSubKey(key,false);
  if(Directory.Exists(home)&&Directory.GetFileSystemEntries(home).Length==0)Directory.Delete(home);
 }
 Setup(){
  Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);Text="Desktop Island 6.0.5";
  FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
  ClientSize=new Size(530,328);BackColor=Color.FromArgb(23,23,36);ForeColor=Color.White;
  Font=new Font("Segoe UI",15,GraphicsUnit.Pixel);
  var accent=Color.FromArgb(206,175,255);
  Controls.Add(new Label{Bounds=new Rectangle(28,26,470,50),Text="Desktop Island    6.0.5",Font=new Font("Segoe UI Semibold",28,GraphicsUnit.Pixel),ForeColor=accent});
  Controls.Add(new Label{Bounds=new Rectangle(30,93,461,68),Text=T("Установка для текущего пользователя. Ярлык появится в меню «Пуск».","Install for this user. A shortcut will appear in the Start menu.")});
  Controls.Add(new Label{Bounds=new Rectangle(30,165,466,75),Text=home,ForeColor=Color.LightSteelBlue,UseMnemonic=false});
  var btn=new Button{Bounds=new Rectangle(30,245,470,49),Text=T("Установить и открыть","Install and open"),ForeColor=BackColor,BackColor=accent,FlatStyle=FlatStyle.Flat};
  btn.FlatAppearance.BorderSize=0;Controls.Add(btn);AcceptButton=btn;
  btn.Click+=(s,e)=>{try{Install();Close();}catch(Exception ex){MessageBox.Show(ex.Message,Text);}};
 }
 [STAThread] static void Main(string[] args){
  Application.EnableVisualStyles();
  try{
   if(args.Length==1&&args[0]=="--remove"&&String.Equals(Application.ExecutablePath,SetupFile,StringComparison.OrdinalIgnoreCase)){
    string tmp=Path.Combine(Path.GetTempPath(),"DesktopIsland-"+Guid.NewGuid().ToString("N")+".exe");
    File.Copy(SetupFile,tmp);Process.Start(new ProcessStartInfo(tmp,"--remove-copy "+Process.GetCurrentProcess().Id){WorkingDirectory=Path.GetTempPath(),UseShellExecute=false});return;
   }
   if(args.Length==2&&args[0]=="--remove-copy"){
    try{using(var p=Process.GetProcessById(int.Parse(args[1])))if(!p.WaitForExit(6000))return;}catch(ArgumentException){}
    Remove();return;
   }
   if(Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","0"))<18362){MessageBox.Show("Windows 10 1903+ x64 / Windows 11 required.");return;}
   Application.Run(new Setup());
  }catch(Exception e){MessageBox.Show(e.Message,"Desktop Island");}
 }
}
