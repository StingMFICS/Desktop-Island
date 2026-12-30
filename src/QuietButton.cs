using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace PeripheralBattery {
internal sealed partial class Island {
 internal void AddQuietMenu(ContextMenuStrip target){
  var q=QuietScene.Shared;
  if(!CoolingProfiles.Present&&!q.Active)return;
  var item=new ToolStripMenuItem(q.Busy?L.T("Тихая ночь · подожди…","Quiet night · switching…"):
   q.Active?L.T("Тихая ночь · вернуть настройки","Quiet night · restore settings"):L.T("Тихая ночь","Quiet night"));
  item.Checked=q.Active;item.Enabled=!q.Busy&&!nightBusy;
  item.ToolTipText=q.Error!=""?q.Error:q.Active?L.T("Вернуть яркость, свет и охлаждение","Restore brightness, lights and cooling"):
   L.T("Яркость 0% · Подсветка выкл. · Тихий","Brightness 0% · Lights off · Quiet");
  item.Click+=(s,e)=>SwitchQuiet(!item.Checked);
  target.Items.Add(item);
 }
 internal bool SwitchQuiet(bool enable){
  var q=QuietScene.Shared;
  if(nightBusy||night&&enable){
   quietMessage=L.T("Выключи режим луны","Turn off moon mode");quietUntil=Now+5000;draw=true;
   Note("\uE708",L.T("Тихая ночь","Quiet night"),quietMessage,"");return false;
  }
  if(!q.Begin(enable,ok=>{
   if(IsDisposed||!IsHandleCreated)return;
   BeginInvoke((Action)(()=>{
    if(IsDisposed)return;
    draw=true;
    if(SettingsChanged!=null)SettingsChanged();
    string result=!ok?q.Error:enable?L.T("Яркость 0% · Свет выкл. · Тихий","Brightness 0% · Lights off · Quiet"):
            L.T("Настройки восстановлены","Settings restored");
    Note("\uE708",L.T("Тихая ночь","Quiet night"),result,"");
   }));
  }))return false;
  quietMessage="";draw=true;return true;
 }
 long quietUntil;
 string quietMessage="";
 void DrawQuiet(int y){
  var q=QuietScene.Shared;
  bool active=q.Active,busy=q.Busy,hover=Over(26,y+128,356,38);
  string issue=Now<quietUntil&&quietMessage!=""?quietMessage:q.Error;
  Color c=issue!=""&&!busy?C(0xffad98):Purple;
  Box(26,y+129,356,36,12,Color.FromArgb((hover?24:0)+(active?52:24),c));
  int cy=y+147;
  using(var moon=new GraphicsPath())
  using(var brush=new SolidBrush(c)){
   moon.AddArc(38,cy-8,16,16,13.7f,242.6f);
   moon.AddArc(43,cy-11,14,14,212.6f,-155.2f);
   moon.CloseFigure();g.FillPath(brush,moon);
  }
  Line(53,cy-7,53,cy-3,c,1.3f);Line(51,cy-5,55,cy-5,c,1.3f);
  TextAt(L.T("Тихая ночь","Quiet night"),63,cy-1,102,13.4f,active?Purple:Ink,true);
  string hint=busy?L.T("Переключаю…","Switching…"):issue!=""?issue:
    active?(q.Interrupted?L.T("Завершить возврат","Finish restore"):L.T("Вернуть как было","Restore previous")):
    L.T("Экран 0% · RGB выкл. · Тихий","Screen 0% · RGB off · Quiet");
  TextAt(hint,159,cy-1,169,12,issue!=""?c:active?Ink:Soft,true,2);
  if(busy)TextAt("···",337,cy-3,35,20,c,true,1);
  else{
   Box(338,cy-9,34,19,10,active?Purple:Track);
   Dot(active?362:348,cy+.5f,6.7f,active?Dark:Soft);
  }
 }
}
}
