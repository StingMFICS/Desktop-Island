using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Automation;
namespace PeripheralBattery {
internal sealed partial class Island {
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
 bool transKey,winKey;
 void SetupTools(IntPtr h){
  transKey=RegisterHotKey(h,4151,0x4003,84);winKey=RegisterHotKey(h,4152,0x4003,87);
  HandleDestroyed+=(s,e)=>{UnregisterHotKey(h,4151);UnregisterHotKey(h,4152);};
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==0x312){
   if(m.WParam.ToInt32()==4151){OpenTranslation();return;}
   if(m.WParam.ToInt32()==4152){WindowCards.Open();return;}
  }
  base.WndProc(ref m);
 }
 static string Selection(){
  try{
   var el=AutomationElement.FocusedElement;object obj;
   if(el!=null&&!el.Current.IsPassword&&el.TryGetCurrentPattern(TextPattern.Pattern,out obj)){
    var ranges=((TextPattern)obj).GetSelection();
    if(ranges.Length>0)return ranges[0].GetText(12000);
   }
  }catch{}
  return "";
 }
 static string LocalTranslate(string text,string direction){
  string engine=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python313\python.exe");
  string script=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"translate\translate.py"));
  using(var p=Process.Start(new ProcessStartInfo(engine,"-I -B \""+script+"\" "+direction){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8})){
   var read=p.StandardOutput.ReadToEndAsync();p.BeginErrorReadLine();
   var data=Encoding.UTF8.GetBytes(text);p.StandardInput.BaseStream.Write(data,0,data.Length);p.StandardInput.Close();
   if(!p.WaitForExit(60000)){p.Kill();throw new TimeoutException();}
   if(p.ExitCode!=0)throw new IOException();return read.Result;
  }
 }
 Form translator;
 internal async void OpenTranslation(){
  var read=Task.Run(()=>Selection());
  if(await Task.WhenAny(read,Task.Delay(550))!=read)read=Task.FromResult("");
  if(IsDisposed)return;
  if(translator!=null&&!translator.IsDisposed)translator.Close();
  var f=translator=new Form{Text="Desktop Island   /   Перевод на ПК",StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,ClientSize=new Size(654,458),BackColor=Color.FromArgb(21,23,31),ForeColor=Color.White,Font=new Font("Segoe UI",10)};
  Func<int,bool,TextBox> box=(y,ro)=>{var t=new TextBox{Multiline=true,ReadOnly=ro,ScrollBars=ScrollBars.Vertical,MaxLength=12000,Bounds=new Rectangle(18,y,618,144),BorderStyle=BorderStyle.None,ForeColor=Color.White,BackColor=Color.FromArgb(36,39,50),Font=new Font("Segoe UI",12)};f.Controls.Add(t);return t;};
  var a=box(56,false);var b=box(216,true);a.Text=read.Result;
  var lang=new ComboBox{Bounds=new Rectangle(18,16,182,32),DropDownStyle=ComboBoxStyle.DropDownList};
  lang.Items.AddRange(new[]{"Авто  ·  RU ↔ EN","RU → EN","EN → RU"});lang.SelectedIndex=0;
  var info=new Label{Bounds=new Rectangle(18,419,620,28),Text="Выдели текст и нажми Ctrl+Alt+T или вставь его в верхнее поле."};
  f.Controls.AddRange(new Control[]{lang,info});
  Func<string,int,int,int,Button> button=(s,x,y,w)=>{var t=new Button{Bounds=new Rectangle(x,y,w,35),Text=s,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(45,50,65)};f.Controls.Add(t);return t;};
  var go=button("Перевести",486,10,150);go.ForeColor=Color.FromArgb(188,251,119);
  go.Click+=async(s,e)=>{
   var text=a.Text.Trim();if(text.Length==0)return;
   int ru=text.Count(c=>c>='А'&&c<='я'||c=='ё'||c=='Ё'),en=text.Count(c=>c>='a'&&c<='z'||c>='A'&&c<='Z');
   string pair=lang.SelectedIndex==1||lang.SelectedIndex==0&&ru>=en?"ru_en":"en_ru";
   go.Enabled=false;info.Text="Перевожу локально…";b.Clear();
   try{var result=await Task.Run(()=>LocalTranslate(text,pair));if(f.IsDisposed)return;b.Text=result;info.Text=(pair=="ru_en"?"RU → EN":"EN → RU")+"   ·   Локально   ·   Argos";}catch{if(!f.IsDisposed)info.Text="Не удалось перевести. Попробуй более короткий текст.";}
   finally{if(!f.IsDisposed)go.Enabled=true;}
  };
  button("Копировать перевод",18,373,209).Click+=(s,e)=>{try{if(b.TextLength>0)Clipboard.SetText(b.Text);}catch{info.Text="Буфер обмена занят.";}};
  button("Копировать запрос и открыть ChatGPT",240,373,396).Click+=(s,e)=>{
   if(a.TextLength==0)return;
   try{Clipboard.SetText((lang.SelectedIndex==1?"Переведи на английский":lang.SelectedIndex==2?"Переведи на русский":"Переведи с русского на английский или с английского на русский")+", сохранив терминологию и форматирование.\r\n\r\n"+a.Text);
    Process.Start("https://chatgpt.com/");info.Text="Вставь запрос в чат с помощью Ctrl+V. Автоотправки нет.";
   }catch{info.Text="Не удалось открыть ChatGPT.";}
  };
  f.Show();f.Activate();if(a.TextLength>0)go.PerformClick();else a.Focus();
 }
}
sealed class WindowCards:Form {
 [StructLayout(LayoutKind.Sequential)]struct Rect{public int l,t,r,b;}
 [StructLayout(LayoutKind.Sequential)]struct Props{public int flags;public Rect dest,src;public byte opacity;public int visible,client;}
 delegate bool Each(IntPtr h,IntPtr data);
 [DllImport("user32")]static extern bool EnumWindows(Each cb,IntPtr d);
 [DllImport("user32")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32")]static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32")]static extern bool ShowWindow(IntPtr h,int action);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder name,int n);
 [DllImport("dwmapi")]static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int n);
 [DllImport("dwmapi")]static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr src,out IntPtr thumb);
 [DllImport("dwmapi")]static extern int DwmUnregisterThumbnail(IntPtr thumb);
 [DllImport("dwmapi")]static extern int DwmUpdateThumbnailProperties(IntPtr thumb,ref Props props);
 [DllImport("dwmapi")]static extern int DwmQueryThumbnailSourceSize(IntPtr h,out Size size);
 readonly List<IntPtr> windows=new List<IntPtr>(),thumbs=new List<IntPtr>();
 readonly List<string> titles=new List<string>();
 int page;static WindowCards shown;
 public static void Open(){
  if(shown!=null&&!shown.IsDisposed){shown.Activate();return;}
  shown=new WindowCards();shown.Show();shown.Activate();
 }
 void ClearCards(){foreach(var t in thumbs)DwmUnregisterThumbnail(t);thumbs.Clear();}
 WindowCards(){
  Text="Открытые окна";ClientSize=new Size(870,452);StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;BackColor=Color.FromArgb(23,25,34);ForeColor=Color.White;DoubleBuffered=true;Font=new Font("Segoe UI",10);
  EnumWindows((h,d)=>{int cloaked;var s=new StringBuilder(240);
   if(IsWindowVisible(h)&&GetWindowText(h,s,240)>0&&s.ToString()!="Program Manager"&&DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked==0){windows.Add(h);titles.Add(s.ToString());}return true;},IntPtr.Zero);
  Shown+=(s,e)=>Page(0);FormClosing+=(s,e)=>ClearCards();
  KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Close();else if(e.KeyCode==Keys.Right)Page(1);else if(e.KeyCode==Keys.Left)Page(-1);};
  MouseClick+=(s,e)=>{if(e.Y>396){Page(e.X<435?-1:1);return;}int n=page*6+e.Y/198*3+e.X/290;if(n>=windows.Count)return;var h=windows[n];Close();if(IsIconic(h))ShowWindow(h,9);SetForegroundWindow(h);};
 }
 void Page(int delta){
  ClearCards();page=Math.Min(Math.Max(0,page+delta),Math.Max(0,(windows.Count-1)/6));
  for(int n=0;n<6&&page*6+n<windows.Count;n++){
   IntPtr t;Size size;if(DwmRegisterThumbnail(Handle,windows[page*6+n],out t)!=0)continue;
   thumbs.Add(t);if(DwmQueryThumbnailSourceSize(t,out size)!=0||size.Width<=0||size.Height<=0)continue;
   double scale=Math.Min(266.0/size.Width,148.0/size.Height);
   int w=(int)(size.Width*scale),h=(int)(size.Height*scale),x=n%3*290+(290-w)/2,y=n/3*198+(168-h)/2;
   var p=new Props{flags=13,dest=new Rect{l=x,t=y,r=x+w,b=y+h},visible=1,opacity=255};DwmUpdateThumbnailProperties(t,ref p);
  }Invalidate();
 }
 protected override void OnPaint(PaintEventArgs e){
  for(int n=0;n<6&&page*6+n<windows.Count;n++)TextRenderer.DrawText(e.Graphics,titles[page*6+n],Font,new Rectangle(n%3*290+12,n/3*198+166,266,28),ForeColor,TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
  TextRenderer.DrawText(e.Graphics,"←   Назад                     "+(page+1)+" / "+Math.Max(1,(windows.Count+5)/6)+"                     Далее   →",Font,new Rectangle(0,397,870,54),Color.LightGreen,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
 }
}
}
