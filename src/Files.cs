using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
namespace PeripheralBattery {
internal sealed partial class Host {
 static string Exchange {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Обмен Desktop Island");}}
 static string RootsFile {get{return Path.Combine(folder,"shared-folders.txt");}}
 static string[] SavedRoots(){return File.Exists(RootsFile)?File.ReadAllLines(RootsFile,Encoding.UTF8):new string[0];}
 bool editingFolders;
 void FolderPanel(){
  if(showing!=null||editingFolders||testing){MessageBox.Show("Сначала заверши удалённый сеанс.");return;}
  editingFolders=true;
  try{
   Directory.CreateDirectory(Exchange);
   using(var f=new Form{Text="Доступ к файлам  /  Desktop Island",ClientSize=new Size(604,362),BackColor=BackColor,ForeColor=Color.White,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false}){
    var list=new ListBox{Bounds=new Rectangle(16,87,572,196),BackColor=C(0x282e37),ForeColor=Color.White,HorizontalScrollbar=true};
    list.Items.AddRange(SavedRoots());
    f.Controls.Add(new Label{Bounds=new Rectangle(16,12,572,70),Text="Загрузка в обмен и скачивание до 8 МиБ. Остальные папки доступны только для чтения в файловом менеджере.\n"+Exchange});
    f.Controls.Add(list);
    Action<string,int,Action> add=(title,x,act)=>{var b=new Button{Bounds=new Rectangle(x,298,135,42),Text=title,FlatStyle=FlatStyle.Flat};b.Click+=(s,e)=>act();f.Controls.Add(b);};
    add("Добавить",16,()=>{using(var p=new FolderBrowserDialog{ShowNewFolderButton=false,Description="Разрешить просмотр папки и вложенных папок"}){
      if(p.ShowDialog(f)!=DialogResult.OK)return;string path=p.SelectedPath;
      if(!SafePath(path)||path.Length<=3||list.Items.Count>=24){MessageBox.Show(f,"Выбери обычную локальную папку. Максимум 24 папки.");return;}
      if(!list.Items.Contains(path))list.Items.Add(path);
    }});
    add("Убрать",161,()=>{if(list.SelectedIndex>=0)list.Items.RemoveAt(list.SelectedIndex);});
    add("Открыть обмен",306,()=>{if(SafePath(Exchange))System.Diagnostics.Process.Start(Exchange);});
    add("Сохранить",451,()=>{f.DialogResult=DialogResult.OK;});
    if(f.ShowDialog(this)==DialogResult.OK)File.WriteAllLines(RootsFile,list.Items.Cast<string>(),Encoding.UTF8);
   }
  }catch{MessageBox.Show("Не удалось открыть или сохранить список папок.");}finally{editingFolders=false;}
 }
 readonly Dictionary<string,string> handles=new Dictionary<string,string>();
 static bool SafePath(string path){
  try{
   if(path.Length<3||path[1]!=':'||path[2]!='\\'||path.IndexOf(':',2)>=0||new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed||!String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))return false;
   for(string p=path;p!=null&&p.Length>3;p=Path.GetDirectoryName(p))
    if((File.GetAttributes(p)&(FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0)return false;
   return true;
  }catch{return false;}
 }
 [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern uint GetFinalPathNameByHandle(SafeFileHandle h,StringBuilder name,uint size,uint flags);
 static bool SameFile(FileStream stream,string expected){
  var s=new StringBuilder(32768);uint n=GetFinalPathNameByHandle(stream.SafeFileHandle,s,32768,0);
  return n>0&&n<32768&&String.Equals(s.ToString(),@"\\?\"+expected,StringComparison.OrdinalIgnoreCase);
 }
 Result SharedFiles(string arg){
  var a=arg.Split(':');string path="";int pos;
  if(a.Length==3&&a[0]=="list"&&int.TryParse(a[2],out pos)&&pos>=0&&pos<=100000){
   IEnumerable<string> names;
   if(a[1]=="root"){
    handles.Clear();Directory.CreateDirectory(Exchange);names=new[]{Exchange}.Concat(SavedRoots()).Distinct(StringComparer.OrdinalIgnoreCase);
   }else{
    if(!handles.TryGetValue(a[1],out path)||!SafePath(path)||!Directory.Exists(path))return new Result(403);
    names=Directory.EnumerateFileSystemEntries(path);
   }
   var rows=new List<object>();bool more=false;int count=0;
   foreach(var p in names.Skip(pos).Take(61)){
    if(count==60){more=true;break;}count++;
    if(!SafePath(p))continue;
    bool dir=Directory.Exists(p);long size=dir?0:new FileInfo(p).Length;
    if(handles.Count>=8192)return new Result(409);
    var key=RandomValue(16);handles[key]=p;
    rows.Add(new {id=key,name=Path.GetFileName(p),dir=dir,size=size});
   }
   TouchControl();return Json(new {items=rows,next=more?pos+count:-1});
  }
  if(a.Length==3&&a[0]=="get"&&handles.TryGetValue(a[1],out path)&&int.TryParse(a[2],out pos)&&pos>=0&&SafePath(path)){
   using(var fs=File.OpenRead(path)){
    if(!SameFile(fs,path)||fs.Length>Limit||pos>=fs.Length)return new Result(403);
    fs.Position=pos;byte[] b=new byte[Math.Min(262144L,fs.Length-pos)];int n=fs.Read(b,0,b.Length);
    if(n<=0)return new Result(409);if(n<b.Length)Array.Resize(ref b,n);
    TouchControl();return new Result(200,b,"application/octet-stream");
   }
  }
  if(a.Length==2&&a[0]=="put"&&incoming!=null&&incoming.Length==incomingSize){
   string name=Decode(a[1]);if(name.Length==0||name.Length>160||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.Any(c=>char.IsControl(c)||c=='\u202e')||name.Trim(' ','.')!=name)return new Result(400);
   string ext=Path.GetExtension(name).ToLowerInvariant();
   if(!new[]{".txt",".png",".jpg",".jpeg",".webp",".gif",".pdf",".mp3",".wav",".mp4",".mkv",".docx",".xlsx",".pptx",".csv",".zip",".json",".tif",".tiff"}.Contains(ext))name+=".download";
   Directory.CreateDirectory(Exchange);if(!SafePath(Exchange))return new Result(403);
   path=Path.Combine(Exchange,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+RandomValue(4)+"-"+name);
   using(var fs=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    if(!SameFile(fs,path))return new Result(403);incoming.WriteTo(fs);
   }
   incoming.Dispose();incoming=null;TouchControl();return Json(new {saved=Path.GetFileName(path)});
  }
  return new Result(403);
 }
}
}
