using System;
using System.IO;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Clip=Windows.ApplicationModel.DataTransfer.Clipboard;
namespace PeripheralBattery {
internal sealed partial class Island {
 sealed class ClipItem{
  public string title="",time="";public Bitmap pic;public ClipboardHistoryItem item;
 }
 readonly List<ClipItem> clips=new List<ClipItem>();
 int clipScroll,clipId;bool clipOpen;
 string clipMessage="";
 void ClearClips(){
  clipId++;clipOpen=false;clipScroll=0;
  foreach(var c in clips)if(c.pic!=null)c.pic.Dispose();
  clips.Clear();clipMessage="";
 }
 static async Task<Bitmap> GetThumb(DataPackageView data){
  var thumb=await Player.Wait(data.GetBitmapAsync());
  using(var stream=await Player.Wait(thumb.OpenReadAsync())){
   if(stream.Size==0||stream.Size>4194304)return null;
   using(var reader=new DataReader(stream.GetInputStreamAt(0))){
    uint n=await Player.Wait(reader.LoadAsync((uint)stream.Size));byte[] bytes=new byte[n];reader.ReadBytes(bytes);
    using(var input=new MemoryStream(bytes))
    using(var img=Image.FromStream(input,false,false)){
     if((long)img.Width*img.Height>24000000)return null;
     double scale=Math.Min(92d/img.Width,68d/img.Height);
     return new Bitmap(img,Math.Max(1,(int)(img.Width*scale)),Math.Max(1,(int)(img.Height*scale)));
    }
   }
  }
 }
 static string ClipTitle(string text){
  if(String.IsNullOrWhiteSpace(text))return "";
  return new string(text.Take(180).Select(ch=>Char.IsWhiteSpace(ch)?' ':ch).ToArray()).Trim();
 }
 async void LoadClips(){
  ClearClips();clipOpen=true;int version=clipId;
  clipMessage=L.T("Читаю журнал Windows…","Reading Windows history…");draw=true;
  try{
   if(!Clip.IsHistoryEnabled()){clipMessage=L.T("Журнал выключен. Включи его через Win + V","History is off. Enable it with Win + V");return;}
   var result=await Player.Wait(Clip.GetHistoryItemsAsync());
   if(clipId!=version)return;
   if(result.Status!=ClipboardHistoryItemsResultStatus.Success){clipMessage=L.T("Нет доступа к журналу. Открой Win + V","Access denied. Open Win + V");return;}
   foreach(var item in result.Items){
    if(clipId!=version)return;if(clips.Count>=25)break;
    try{
     var data=item.Content;
     var c=new ClipItem{item=item,time=item.Timestamp.ToLocalTime().ToString("dd.MM  ·  HH:mm")};
     if(data.Contains(StandardDataFormats.Text))c.title=ClipTitle(await Player.Wait(data.GetTextAsync()));
     else if(data.Contains(StandardDataFormats.Bitmap)){
      c.title=L.T("Изображение","Image");
      try{c.pic=await GetThumb(data);}catch{}
     }
     if(clipId!=version){if(c.pic!=null)c.pic.Dispose();return;}
     if(c.title.Length!=0){clips.Add(c);draw=true;}
    }catch{}
   }
   if(clipId==version)clipMessage=clips.Count>0?"":L.T("В журнале пока нет текста и изображений","No text or images yet");
  }catch{if(clipId==version)clipMessage=L.T("Журнал недоступен. Попробуй Win + V","History unavailable. Try Win + V");}
  finally{draw=true;}
 }
 void DrawClips(){
  Heading(L.T("Буфер обмена","Clipboard"),L.T("Обновить   ↻","Refresh   ↻"));
  if(clips.Count==0)TextAt(clipMessage,17,200,374,14,Soft,false,1);
  for(int j=0;j<5&&j+clipScroll<clips.Count;j++){
   var c=clips[j+clipScroll];int y=120+49*j;
   Box(17,y-22,374,44,12,Color.FromArgb(Over(17,y-23,374,47)?38:15,Purple));
   if(c.pic!=null)g.DrawImage(c.pic,46-c.pic.Width/4,y-c.pic.Height/4,c.pic.Width/2f,c.pic.Height/2f);
   else Glyph(c.title==L.T("Изображение","Image")?"\uE91B":"\uE8C8",44,y,17,Purple);
   TextAt(c.title,76,y-8,274,13,Ink,true);TextAt(c.time,76,y+9,272,11,Soft);
   Glyph("\uE8C8",369,y,13,Soft);
  }
  if(clips.Count>5)Box(396,99+clipScroll*209f/(clips.Count-5),3,29,1.5f,Soft);
  TextAt(feedback!=""?feedback:L.T("Нажми, чтобы скопировать. Вставка — Ctrl + V","Click to copy. Press Ctrl + V to paste."),14,356,380,12,feedback!=""?Mint:Soft,false,1);
 }
 void ClickClip(){
  if(Over(248,54,143,41)){feedback="";LoadClips();return;}
  if(mouseY<97||mouseY>=342||mouseX<17||mouseX>391)return;
  int i=(mouseY-97)/49+clipScroll;
  if(i>=clips.Count)return;
  try{if(Clip.SetHistoryItemAsContent(clips[i].item)==SetHistoryItemAsContentStatus.Success){Feedback(L.T("Скопировано   ·   Ctrl + V для вставки","Copied   ·   Ctrl + V to paste"));return;}}catch{}
  Feedback(L.T("Не удалось скопировать. Обнови журнал.","Copy failed. Refresh history."));
 }
}
}
