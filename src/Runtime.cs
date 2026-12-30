using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
namespace PeripheralBattery {
internal sealed partial class Island {
 long refreshAt,updateAt=15000;
 int caps=-1;
 public bool CanNight{get{return night||nightBusy||Hardware.Light&&Hardware.Audio;}}
 bool HasTemps{get{return metrics.Cpu>0||metrics.Gpu>0||points.Count>0;}}
 bool NavVisible(int i){return i==1?Hardware.Audio:i==4?Hardware.Clip:i==5?CanNight:true;}
 void V4Tick(){
  if(Now>=refreshAt){
   if(refreshAt!=0)Task.Run(()=>{Hardware.RefreshHapp();if(!nightBusy)try{Hardware.Light=Brightness.Get()>=0;}catch{}});
   refreshAt=Now+120000;
  }
  if(Config.Auto&&Now>=updateAt){updateAt=Now+86400000;Task.Run(()=>Updates.Check());}
  int nowCaps=(HasTemps?1:0)+(CanNight?2:0)+(Hardware.Clip?4:0)+(Hardware.Happ?8:0)+(Hardware.Audio?16:0);
  if(nowCaps==caps)return;
  caps=nowCaps;draw=true;
  if(options!=null&&!options.IsDisposed)options.Reflow();
  if(SettingsChanged!=null)SettingsChanged();
 }
}
}
