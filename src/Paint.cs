using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
namespace PeripheralBattery {
internal sealed partial class Island : Form {
 Graphics g;
 static Color C(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
 static readonly Color Ink=C(0xf6f5ff),Soft=C(0xaaaac5),Mint=C(0x89e2cc),Blue=C(0x96bdff),Dark=C(0x1b1829),Track=C(0x39374d);
 static GraphicsPath Round(float x,float y,float w,float h,float r){
  var p=new GraphicsPath();float k=Math.Min(Math.Min(w,h),r*2);
  if(k<=0)return p;
  p.AddArc(x,y,k,k,180,90);p.AddArc(x+w-k,y,k,k,270,90);p.AddArc(x+w-k,y+h-k,k,k,0,90);p.AddArc(x,y+h-k,k,k,90,90);p.CloseFigure();return p;
 }
 void Box(float x,float y,float w,float h,float r,Color color){if(!(w>=.1f && h>=.1f)||float.IsInfinity(w)||float.IsInfinity(h))return;using(var p=Round(x,y,w,h,r))using(var b=new SolidBrush(color))g.FillPath(b,p);}
 void Dot(float x,float y,float r,Color color){using(var b=new SolidBrush(color))g.FillEllipse(b,x-r,y-r,2*r,2*r);}
 void Line(float x,float y,float x2,float y2,Color c,float width=1.5f){
  using(var pen=new Pen(c,width)){pen.StartCap=pen.EndCap=LineCap.Round;g.DrawLine(pen,x,y,x2,y2);}
 }
 void TextAt(string text,float x,float y,float max,float size,Color color,bool bold=false,int align=0,string name=null){
  if(String.IsNullOrEmpty(text)||max<=0)return;
  using(var f=new Font(name??(bold?"Segoe UI Semibold":"Segoe UI"),size,FontStyle.Regular,GraphicsUnit.Pixel))
  using(var b=new SolidBrush(color))
  using(var fmt=new StringFormat(StringFormat.GenericTypographic)){
   fmt.LineAlignment=StringAlignment.Center;fmt.Alignment=(StringAlignment)align;
   fmt.FormatFlags=StringFormatFlags.NoWrap;fmt.Trimming=StringTrimming.EllipsisCharacter;
   g.DrawString(text.Replace('\n',' ').Replace('\r',' '),f,b,new RectangleF(x,y-size,max,2*size+1),fmt);
  }
 }
 void Glyph(string glyph,float x,float y,float size,Color color){TextAt(glyph,x-size,y,size*2,size,color,false,1,"Segoe Fluent Icons");}
 static string Symbol(DeviceReading d){
  if(d.Key=="mouse")return "\uE962"; if(d.Key=="gamepad")return "\uE7FC";
  if(d.Key=="headset"||d.Label.ToLowerInvariant().Contains("buds"))return "\uE7F6";
  return d.Key.StartsWith("bt:")?"\uE702":"\uE88E";
 }
 static string Percent(DeviceReading d){return d.Battery.Level.HasValue?(d.Battery.Stale?"~":"")+d.Battery.Level+"%":(d.Battery.Charging?L.T("Зарядка","Charging"):"—");}
 Color ColorOf(DeviceReading d){return d.Battery.Level<=15?C(0xff9aa9):d.Battery.Stale?Soft:d.Key=="mouse"?Mint:d.Key=="gamepad"?Blue:Purple;}
 void Bars(float x,float y,float height,Color c,bool playing){
  for(int i=0;i<5;i++){
   double a=playing?0.25+0.75*Math.Abs(Math.Sin(clock.Elapsed.TotalSeconds*5.2+i*1.16)*Math.Cos(i+clock.Elapsed.TotalSeconds*2.7)):new double[]{.3,.73,1,.56,.32}[i];
   float z=(float)a*height;Box(x+i*4-1.25f,y-z/2,2.5f,z,1.25f,i==0||i==4?Color.FromArgb(180,c):c);
  }
 }
 void Art(float x,float y,float side){
  using(var p=Round(x,y,side,side,side*.26f)){
   var sv=g.Save();g.SetClip(p,CombineMode.Intersect);
   if(player.Art!=null)g.DrawImage(player.Art,x,y,side,side);
   else{
    using(var brush=new LinearGradientBrush(new RectangleF(x,y,side,side),C(0xb1a3ff),C(0x594a8f),48f))g.FillPath(brush,p);
    float r=side*.45f,u=x+side*.56f,v=y+side*.55f;
    Dot(u,v,r,C(0x242038));
    for(int j=0;j<3;j++){float rr=r*(.48f+j*.14f);using(var pen=new Pen(C(0x484260),.9f))g.DrawEllipse(pen,u-rr,v-rr,2*rr,2*rr);}
    Dot(u,v,r*.36f,Purple);Dot(u,v,r*.11f,Dark);Line(x+side*.12f,y+side*.12f,x+side*.33f,y+side*.39f,Ink,side*.045f);
   }
   g.Restore(sv);
  }
 }
 static string Stamp(double s){return s>=3600?TimeSpan.FromSeconds(Math.Min(86399,s)).ToString(@"h\:mm\:ss"):TimeSpan.FromSeconds(Math.Max(0,s)).ToString(@"m\:ss");}
 bool Media {get{return player.Title.Length>0;}}
 bool NowPlaying {get{return Media && player.Playing;}}
 int RowCount {get{return Math.Max(0,Math.Min(4,devices.Count));}}
 int BaseY {get{return BlockY('D')+9;}}
 int VolumeY {get{return BlockY('V')+22;}}
 void Speaker(int x,int y,int size,Color col){Glyph(sound.Muted||sound.Volume==0?"\uE74F":sound.Volume<40?"\uE993":"\uE995",x,y,size,col);}
 void Slider(int x,int y,int w,int h, double portion,Color c,bool thumb){
  float value=(float)Math.Min(1,Math.Max(portion,0))*w;
  Box(x,y-h/2f,w,h,h/2f,Track);
  if(value>.2f)Box(x,y-h/2f,value,h,h/2f,c);
  if(thumb)Dot(x+value,y,5,Ink);
 }
 void HomeTop(){
  if(Media)Art(18,16,56);
  else{
   using(var tile=Round(18,16,56,56,18))
   using(var b=new LinearGradientBrush(new RectangleF(18,16,56,56),C(0x514575),C(0x302b4d),45f))g.FillPath(b,tile);
   using(var pen=new Pen(Purple,2.7f)){pen.StartCap=pen.EndCap=LineCap.Round;g.DrawArc(pen,33,30,26,27,178,184);}
   Box(31.5f,42,7,13,3,Purple);Box(53.5f,42,7,13,3,Purple);
   Line(35,51,35,52,Dark,2);Line(57,51,57,52,Dark,2);
  }
  TextAt(Media?player.Title:(sound.Volume<0?L.T("Звук недоступен","Audio unavailable"):sound.Name),88,31,255,16,Ink,true);
  TextAt(Media?(String.IsNullOrWhiteSpace(player.Artist)?player.Source:player.Artist):DateTime.Now.ToString("dddd, d MMMM",new System.Globalization.CultureInfo(Config.English?"en-US":"ru-RU")),88,54,258,13,Soft);
  if(NowPlaying)Bars(358,42,24,Purple,true);
  else TextAt(DateTime.Now.ToString("HH:mm"),342,42,46,13,Purple,true,2);
  if(Media){
   if(player.Length>0){
    Slider(22,89,364,4,player.Position/player.Length,Purple,player.Seek&&Over(17,BlockY('P')+78,374,21));
    TextAt(Stamp(player.Position),22,108,66,11,Soft);
    TextAt(Stamp(player.Length),322,108,64,11,Soft,false,2);
   }
   else Line(22,89,386,89,Track,1);
   Transport(144,123,-1,player.CanBack);Transport(204,123,0,player.CanPlay);Transport(264,123,1,player.CanNext);
  }
 }
 void VolumeBlock(){
  int y=VolumeY;
  Speaker(32,y,18,Over(14,y-14,35,28)?Ink:Purple);
  Slider(57,y,277,6,sound.Muted?0:sound.Volume/100.0,sound.Muted?Soft:Purple,Over(51,y-15,289,30));
  TextAt(sound.Volume<0?"—":sound.Volume+"%",342,y,44,13,Ink,true,2);
 }
 void Transport(int x,int y,int op,bool enabled){
  var col=enabled?Ink:C(0x706d85);bool hover=enabled&&Over(x-23,y+BlockY('P')-20,46,40);
  if(op==0){Dot(x,y,hover?21:20,enabled?(hover?Ink:Purple):Track);col=enabled?Dark:Soft;}
  else if(hover)Dot(x,y,17,Track);
  if(op==0&&player.Playing){Box(x-6,y-7,4.4f,14,1.5f,col);Box(x+2,y-7,4.4f,14,1.5f,col);}
  else {
   int sign=op==0?1:op;
   using(var b=new SolidBrush(col))g.FillPolygon(b,new[]{new Point(x-sign*5,y-7),new Point(x+sign*(op==0?8:5),y),new Point(x-sign*5,y+7)});
   if(op!=0)Line(x+7*sign,y-6,x+7*sign,y+6,col,2);
  }
 }
 void Compact(){
  if(kind=="volume"){
   Speaker(25,23,19,Purple);Slider(48,23,182,6,sound.Muted?0:sound.Volume/100.0,Purple,false);
   TextAt(sound.Volume+"%",238,23,44,14,Ink,true,2);
  } else if(kind=="media"||kind=="note"){
   if(kind=="media")Art(10,9,38);else if(arrival!=null){double t=Math.Min(1,(Now-connectedAt)/620d);float s=1-(float)(Math.Exp(-5*t)*Math.Cos(t*10))*.68f;DeviceArt(arrival,29,28,44,s);}else{Dot(29,28,18,C(0x39324f));Glyph(noteIcon,29,28,19,Purple);}
   TextAt(kind=="media"?player.Title:noteTitle,60,18,246,14,Ink,true);
   TextAt(kind=="media"?(String.IsNullOrWhiteSpace(player.Artist)?player.Source:player.Artist):noteBody,60,37,248,12,Soft);
   if(kind=="media")Bars(322,28,21,Purple,true);else Glyph(noteFile!=""?"\uE8A7":"\uE73E",330,28,16,Mint);
  } else if(kind=="thin"){Box(9,3,42,3,1.5f,Color.FromArgb(150,Purple));}
  else if(kind=="music"&&miniPlayer&&NowPlaying){
   Art(6,6,26);TextAt(player.Title,42,19,141,13,Ink,true);Bars(194,19,19,Purple,true);
  } else {
   Bars(15,19,17,Purple,false);TextAt(DateTime.Now.ToString("HH:mm"),42,19,51,14,Ink,true);
   Line(94,12,94,26,Track,1);
   var low=devices.Where(d=>d.Battery.Level.HasValue&&!d.Battery.Stale).OrderBy(d=>d.Battery.Level).FirstOrDefault();
   if(low!=null){Glyph(Symbol(low),114,19,15,ColorOf(low));TextAt(Percent(low),128,19,42,13,ColorOf(low),true);}
   else{Speaker(114,19,15,Blue);TextAt(sound.Volume<0?"—":sound.Volume+"%",128,19,42,13,Blue,true);}
  }
 }
 float zoom=1;
 Bitmap Render(float width,float height,float alpha){
  int w=(int)Math.Ceiling((width+20)*zoom),h=(int)Math.Ceiling((height+20)*zoom);
  var image=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
  using(g=Graphics.FromImage(image)){
   g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
   g.ScaleTransform(zoom,zoom); g.TranslateTransform(10,8);
   float r=Math.Min(height/2,26);
   if(height>15&&skin!=2)for(int i=7;i>0;i--)Box(-i,3-i,width+i*2,height+i*2,r+i,Color.FromArgb((8-i)*2,0,0,0));
   using(var shape=Round(.5f,.5f,width-1,height-1,r))
   using(var bg=new LinearGradientBrush(new RectangleF(0,0,width,height),Back(false),Back(true),40f))
   using(var border=new Pen(Color.FromArgb(65,185,173,237),1)){
    g.FillPath(bg,shape);g.DrawPath(border,shape);g.SetClip(shape);Glass(shape,width,height);
    if(alpha>.01){
     var state=g.Save();
     g.TranslateTransform((width-targetW)/2,(height-targetH)/2);
     if(kind=="panel")Panel();else Compact();
     g.Restore(state);
     if(alpha<1)Box(0,0,width,height,r,Color.FromArgb((int)(255*(1-alpha)),C(0x181725)));
    }
   }
  }return image;
 }
}
}
