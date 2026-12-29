using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Linq;
using System.Runtime.InteropServices;
namespace PeripheralBattery {
internal sealed partial class Island {
 void NotifyLanguage(){if(SettingsChanged!=null)SettingsChanged();}
 Settings options;
 public void OpenSettings(int index=-1){
  panel=pinned=false;notice="";hoverSince=0;if(clipOpen)ClearClips();draw=true;
  if(options==null||options.IsDisposed)options=new Settings(this);
  options.Page(index<0?options.section:index);
  if(!options.Visible)options.Show();
  options.WindowState=FormWindowState.Normal;options.BringToFront();options.Activate();
 }
 sealed class Settings:Form{
  static readonly Color bg=C(0x171724),rail=C(0x10101b),field=C(0x252536),chosen=C(0x38304e),lilac=C(0xd0afff);
  readonly string[] names={L.T("Общие","General"),L.T("Главная","Home"),L.T("Ночной режим","Night mode"),L.T("Температуры","Temperatures"),L.T("Оформление","Appearance"),L.T("Буфер обмена","Clipboard"),L.T("Программа","About"),L.T("Телефон","Phone")};
  static readonly string[] symbols={"\uE713","\uE80F","\uE708","\uE9D9","\uE790","\uE8C8","\uE946","\uE8EA"};
  Island a;public int section;
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int id,ref int v,int len);
  protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);try{int v=1;DwmSetWindowAttribute(Handle,20,ref v,4);}catch{}}
  sealed class Key:Button{
   public int mode;public string icon;public bool active;bool over;
   public Key(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);}
   protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
   protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
   protected override void OnPaint(PaintEventArgs e){
    var g=e.Graphics;g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
    Color fill=mode==2?lilac:mode==1?(active?chosen:rail):mode==3?field:active?chosen:field;
    if(over&&Enabled)fill=Mix(fill,Ink,.07f);
    Color color=!Enabled?C(0x66617b):mode==2?Dark:mode==1?(active?lilac:Soft):active&&mode!=3?lilac:Ink;
    using(var path=Round(0,0,Width-1,Height-1,11))using(var b=new SolidBrush(fill)){
     g.FillPath(b,path);if(Focused&&ShowFocusCues)using(var pen=new Pen(Mint))g.DrawPath(pen,path);
    }
    var box=ClientRectangle;
    if(mode==1){
     using(var f=new Font("Segoe MDL2 Assets",16,GraphicsUnit.Pixel))TextRenderer.DrawText(g,icon,f,new Rectangle(10,0,28,Height),color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
     box.X=43;box.Width-=47;
    }
    if(mode==3){
     int x=Width-60,y=(Height-22)/2;
     using(var p=Round(x,y,42,22,11))using(var b=new SolidBrush(active?lilac:C(0x504f66)))g.FillPath(b,p);
     using(var b=new SolidBrush(active?Dark:Ink))g.FillEllipse(b,x+(active?23:3),y+3,16,16);
     box.X=16;box.Width-=83;
    }
    TextRenderer.DrawText(g,Text,Font,box,color,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|(mode==1||mode==3?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
   }
  }
  sealed class LevelBar:Control{
   public int Minimum,Value;
   public Action<int> Change;
   public LevelBar(){
    DoubleBuffered=true;Cursor=Cursors.Hand;TabStop=true;AccessibleRole=AccessibleRole.Slider;
    SetStyle(ControlStyles.Selectable|ControlStyles.ResizeRedraw,true);
   }
   protected override void OnPaint(PaintEventArgs e){
    var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Parent.BackColor);
    float x=12+(Width-24)*(Value-Minimum)/(100f-Minimum),y=Height/2;
    Color col=Enabled?lilac:C(0x64617b);
    using(var p=new Pen(Track,6)){p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,12,y,Width-12,y);}
    using(var p=new Pen(col,6)){p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,12,y,x,y);}
    using(var b=new SolidBrush(col))g.FillEllipse(b,x-8,y-8,16,16);
    if(Focused&&ShowFocusCues)using(var p=new Pen(Mint))g.DrawEllipse(p,x-11,y-11,22,22);
   }
   void Adjust(int n){
    n=Math.Min(100,Math.Max(Minimum,n));if(n==Value)return;
    Value=n;Invalidate();if(Change!=null)Change(n);
   }
   void MoveTo(int x){Adjust(Minimum+(int)Math.Round((x-12)*(100-Minimum)/(double)(Width-24)));}
   protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Focus();Capture=true;MoveTo(e.X);}}
   protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)MoveTo(e.X);}
   protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
   protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture&&Change!=null)Change(Value);}
   protected override bool IsInputKey(Keys key){return key==Keys.Right||key==Keys.Left||key==Keys.Up||key==Keys.Down||base.IsInputKey(key);}
   protected override void OnKeyDown(KeyEventArgs e){
    if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Down)Adjust(Value-1);
    else if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Up)Adjust(Value+1);
    else if(e.KeyCode==Keys.Home)Adjust(Minimum);else if(e.KeyCode==Keys.End)Adjust(100);
    base.OnKeyDown(e);
   }
   protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
   protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
  }
  Panel nav,body;Key[] tabs=new Key[symbols.Length];
  Key nightKey;Label status;LevelBar light,volume;
  Font bodyFont=new Font("Segoe UI",14,GraphicsUnit.Pixel),strong=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel),title=new Font("Segoe UI Semibold",26,GraphicsUnit.Pixel),small=new Font("Segoe UI",13,GraphicsUnit.Pixel);
  public Settings(Island parent){
   a=parent;Text=L.T("Настройки Desktop Island","Desktop Island settings");FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
   StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.None;
   ClientSize=new Size(780,518);BackColor=bg;ForeColor=Ink;DoubleBuffered=true;Font=bodyFont;
   try{Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
   nav=new Panel{Bounds=new Rectangle(0,0,202,518),BackColor=rail};
   body=new Panel{Bounds=new Rectangle(230,0,522,518),BackColor=bg};
   Controls.Add(nav);Controls.Add(body);
   LabelAt(nav,"Desktop Island",12,16,171,44,title,Ink);
   LabelAt(nav,L.T("НАСТРОЙКИ","SETTINGS"),22,59,160,20,small,lilac);
   for(int i=0;i<names.Length;i++){
    int j=i;tabs[i]=ButtonAt(nav,names[i],12,101+50*j,178,44,()=>Page(j),1);tabs[i].icon=symbols[i];
   }
   LabelAt(nav,L.T("Версия 6.0.5","Version 6.0.5"),23,462,155,32,small,Soft);
   Reflow();Page(0);
  }
  protected override void Dispose(bool disposing){
   if(disposing){bodyFont.Dispose();strong.Dispose();title.Dispose();small.Dispose();}
   base.Dispose(disposing);
  }
  Label LabelAt(Control c,string text,int x,int y,int w,int h,Font font,Color col){
   var l=new Label{Text=text,Bounds=new Rectangle(x,y,w,h),ForeColor=col,Font=font,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
   c.Controls.Add(l);return l;
  }
  Label Hint(string text,int y,int h=31){return LabelAt(body,text,0,y,520,h,small,Soft);}
  Key ButtonAt(Control c,string t,int x,int y,int w,int h,Action go,int mode=0){
   var b=new Key{Text=t,Bounds=new Rectangle(x,y,w,h),Font=mode==2?strong:bodyFont,mode=mode,AccessibleName=t};b.Click+=(s,e)=>go();c.Controls.Add(b);return b;
  }
  Key Btn(string t,int x,int y,int w,Action go,int mode=0){return ButtonAt(body,t,x,y,w,42,go,mode);}
  void ToggleAt(string text,int y,bool initial,Action<bool> change,int w=522){
   Key b=null;
   b=ButtonAt(body,text,0,y,w,48,()=>{b.active=!b.active;change(b.active);a.Save();b.Invalidate();},3);
   b.active=initial;
  }
  LevelBar Range(string name,int y,int min,int current,Action<int> change){
   LabelAt(body,name,0,y,400,29,strong,Ink);
   var l=LabelAt(body,current+"%",448,y,69,29,strong,lilac);l.TextAlign=ContentAlignment.MiddleRight;
   var slide=new LevelBar{Minimum=min,Value=current,Bounds=new Rectangle(0,y+35,522,34),BackColor=bg,AccessibleName=name};
   slide.Change=n=>{l.Text=n+"%";change(n);if(!slide.Capture)a.Save();else a.draw=true;};slide.MouseUp+=(s,e)=>a.Save();
   body.Controls.Add(slide);return slide;
  }
  public void Reflow(){
   int n=0;
   for(int i=0;i<tabs.Length;i++){
    bool show=i==2?a.CanNight:i==3?a.HasTemps:i==5?Hardware.Clip:true;
    tabs[i].Visible=show;
    if(show)tabs[i].Top=88+46*n++;
   }
  }
  Label phoneConnection,phoneHint;
  public void UpdatePhoneLabels(){
   if(section!=7||phoneConnection==null||phoneConnection.IsDisposed||phoneHint==null||phoneHint.IsDisposed)return;
   bool login=a.NeedsTunnelLogin;
   phoneConnection.ForeColor=login?C(0xffc383):a.phone==null?Soft:Mint;
   phoneConnection.Text=a.phone!=null?a.phone.Connection:Config.Phone?L.T("Пульт недоступен","Remote unavailable"):L.T("Пульт выключен","Remote off");
   phoneHint.Text=a.phoneError!=""?a.phoneError:login?
    L.T("Открой «Подключить телефон» → «Войти в Dev Tunnels» и выбери прежний аккаунт. Если ключ телефона истёк, открой Dashboard в домашней сети.","Open Pair phone, sign in to Dev Tunnels with the original account, then open Dashboard on home Wi-Fi if the phone key expired."):
    L.T("В окне подключения есть QR-коды, адрес компьютера и настройки сети. Для входа из приложения выбери код «Приложение».","The pairing window shows QR codes, the PC address and network settings. Use the app code for Android.");
  }
  public void Page(int id){
   section=id;body.SuspendLayout();
   while(body.Controls.Count>0)body.Controls[0].Dispose();
   for(int i=0;i<tabs.Length;i++){tabs[i].active=id==i;tabs[i].Invalidate();}
   LabelAt(body,names[id],0,18,520,44,title,Ink);
   if(id==0){
    Hint(L.T("Без мини-плеера наведи курсор на верхний край экрана.","With the mini player hidden, hover over the top edge of the screen."),53,31);
    ToggleAt(L.T("Показывать островок","Show island"),86,a.on,v=>{if(a.on!=v)a.Toggle();});
    ToggleAt(L.T("Раскрывать при наведении","Expand on hover"),136,a.hover,v=>a.hover=v);
    ToggleAt(L.T("Сворачивать над развёрнутыми окнами","Collapse over maximized windows"),186,a.thin,v=>a.thin=v);
    ToggleAt(L.T("Уведомлять о завершении загрузок","Show download notifications"),236,a.downloads,v=>{a.downloads=v;a.SetupDownloads();});
    ToggleAt(L.T("Пружинящие анимации","Spring animations"),286,a.bounce,v=>a.bounce=v);
    ToggleAt(L.T("Всплывающий плеер при смене трека или вкладки","Show player when the song or tab changes"),336,a.mediaPopup,v=>{a.mediaPopup=v;if(!v&&a.notice=="media"){a.notice="";a.until=0;}});
    ToggleAt(L.T("Мини-плеер при воспроизведении","Mini player during playback"),386,a.miniPlayer,v=>{a.miniPlayer=v;a.draw=true;});
    Hint(L.T("Положение на экране","Screen position"),436,24);
    for(int i=0;i<3;i++){int j=i;Btn(new[]{L.T("Левее","Left"),L.T("По центру","Center"),L.T("Правее","Right")}[j],j*177,463,168,()=>{a.side=j-1;a.Save();Page(0);}).active=a.side==j-1;}
   }else if(id==1){
    Hint(L.T("Включай нужные блоки и меняй их порядок стрелками.","Choose blocks and use the arrows to arrange them."),61);
    for(int i=0;i<blocks.Length;i++){
     char c=a.order[i];int y=93+i*50;
     Key row=null;
     row=ButtonAt(body,TitleOf(c),0,y,412,46,()=>{
      if(a.EnableBlock(c,!row.active)){row.active=!row.active;row.Invalidate();}
      else row.AccessibleDescription=L.T("Оставь хотя бы один блок","Keep at least one block");
     },3);
     row.active=!a.hidden.Contains(c);
     var up=Btn("↑",420,y+2,47,()=>{a.MoveBlock(c,-1);Page(1);});up.Enabled=i>0;up.AccessibleName=TitleOf(c)+L.T(" выше"," up");up.Font=strong;
     var down=Btn("↓",474,y+2,47,()=>{a.MoveBlock(c,1);Page(1);});down.Enabled=i<blocks.Length-1;down.AccessibleName=TitleOf(c)+L.T(" ниже"," down");down.Font=strong;
    }
    Hint(L.T("Недоступные блоки скрываются автоматически.","Unavailable blocks will stay hidden."),398);
    Btn(L.T("Вернуть исходный порядок","Restore default layout"),0,440,247,()=>{a.order=blocks;a.hidden="T";a.Save();Page(1);});
    Btn(L.T("Показать островок","Show island"),261,440,260,()=>a.Reveal(),2);
   }else if(id==2){
    Hint(L.T("Задай яркость основного монитора и громкость активного выхода.","Set the primary display brightness and the current output volume."),61);
    light=Range(L.T("Яркость монитора","Display brightness"),112,1,a.nightLight,v=>a.nightLight=v);
    volume=Range(L.T("Громкость звука","Volume"),207,0,a.nightSound,v=>a.nightSound=v);
    Hint(L.T("Если экран уже темнее, яркость останется прежней.\nПри выключении вернутся прежние уровни яркости и громкости.\nБеззвучный режим не меняется.","An already dimmer display keeps its brightness.\nSwitch off to restore previous brightness and volume.\nMute is unchanged."),286,83);
    status=LabelAt(body,"",0,370,516,55,small,Mint);
    nightKey=Btn("",0,439,521,()=>a.NightSwitch(),2);RefreshNight();
   }else if(id==3){
    Hint(L.T("График доступен на вкладке «Система» и в блоке температур.","Open the graph from System or the home temperature block."),61);
    ToggleAt(L.T("Хранить замеры за последний час","Keep the last hour of readings"),115,a.recording,v=>{a.Record(v);Page(3);});
    LabelAt(body,L.T("Как читать график","Reading the graph"),0,199,505,32,strong,Ink);
    Hint(L.T("Раз в 5 секунд островок запоминает температуры CPU и GPU.\nНаведи мышь на график, чтобы увидеть замер и процесс с самой\nвысокой загрузкой CPU за этот интервал.","Every 5 seconds the island records CPU and GPU temperatures.\nHover over the graph to see a sample and the busiest CPU process\nfor that interval."),235,83);
    Hint(L.T("Данные остаются в оперативной памяти и очищаются при выходе\nиз программы или отключении истории.","History stays in memory and is cleared on exit or when you\nturn recording off."),328,68);
    Key clear=null;
    clear=Btn(L.T("Очистить график","Clear history"),0,439,247,()=>{a.EmptyGraph();clear.Text=L.T("График очищен","History cleared");clear.Enabled=false;});clear.Enabled=a.recording;
    Btn(L.T("Открыть график","Open graph"),261,439,260,()=>{a.Reveal();a.EnterTab(6);},2).Enabled=a.recording;
   }else if(id==4){
    Hint(L.T("Оформление островка","Island theme"),61);
    for(int i=0;i<4;i++){int j=i;Btn(styles[i],(j%2)*266,111+51*(j/2),256,()=>{a.skin=j;a.Save();Page(4);}).active=a.skin==j;}
    ToggleAt(L.T("Брать цвет из обложки трека","Use album cover colors"),232,a.tint,v=>a.tint=v);
    Range(L.T("Непрозрачность Glass","Glass opacity"),310,40,a.opacity,v=>a.opacity=v).Enabled=a.skin==2;
    Hint(L.T("Для настройки прозрачности выбери тему Glass.","Select Glass to adjust opacity."),384);
    Btn(L.T("Показать островок","Show island"),0,439,522,()=>a.Reveal(),2);
   }else if(id==5){
    Hint(L.T("Текст и изображения из журнала Windows.","Text and images from Windows clipboard history."),61);
    LabelAt(body,L.T("Как вставить сохранённое","Paste a saved item"),0,119,520,36,strong,Ink);
    Hint(L.T("1. Открой «Буфер» на островке.\n2. Нажми на нужную строку, чтобы скопировать её.\n3. Вернись в приложение и нажми Ctrl + V.","1. Open Clips on the island.\n2. Click an item to copy it.\n3. Switch back to your app and press Ctrl + V."),160,84);
    LabelAt(body,L.T("Конфиденциальность","Privacy"),0,268,520,35,strong,Ink);
    Hint(L.T("Островок читает журнал только при открытии или обновлении\nвкладки. При закрытии вкладки он удаляет свои миниатюры.\nЖурналом Windows можно управлять через Win + V.","The island reads history only when you open or refresh Clips.\nClosing the tab discards its thumbnails.\nUse Win + V to manage Windows clipboard history."),307,91);
    Btn(L.T("Настройки буфера Windows","Windows clipboard settings"),0,439,522,()=>{try{System.Diagnostics.Process.Start("ms-settings:clipboard");}catch{}});
   }else if(id==7){
    Hint(L.T("Управление компьютером с Android и из браузера.","Control this PC from Android and your browser."),60,32);
    ToggleAt(L.T("Запускать пульт вместе с островком","Run the remote with Desktop Island"),105,Config.Phone,v=>{
     a.SetPhone(v);BeginInvoke(new Action(()=>{if(!IsDisposed&&section==7)Page(7);}));
    });
    phoneConnection=LabelAt(body,"",0,164,519,36,strong,Soft);
    phoneHint=Hint("",205,71);UpdatePhoneLabels();
    Btn(L.T("Подключить телефон","Pair phone"),0,291,253,()=>a.OpenPhone(),2).Enabled=Config.Phone;
    Btn(L.T("Перезапустить пульт","Restart remote"),267,291,254,()=>{a.RestartPhone();Page(7);}).Enabled=Config.Phone;
    Hint(L.T("После изменения сети перезапусти только пульт. При отключении пульта островок и виджет заряда продолжают работать.","After network changes, restart the remote. Turning it off leaves the island and battery widget running."),356,86);
   }else{
    Hint("Desktop Island   /   6.0.5   ·   Rust Preview   ·   Windows x64",60);
    LabelAt(body,Hardware.Cpu,0,94,515,30,strong,Ink);
    LabelAt(body,Hardware.Gpu,0,125,515,30,strong,Ink);
    Btn("Русский",0,163,252,()=>SwitchLanguage(false)).active=!Config.English;
    Btn("English",267,163,253,()=>SwitchLanguage(true)).active=Config.English;
    Key audio=null;
    Action refreshAudio=()=>{
     audio.active=AudioKernel.Enabled;
     audio.Text=AudioKernel.Enabled?L.T("Multi Audio   ·   Rust     →     Перейти на C#","Multi Audio   ·   Rust     →     Use C#"):
        L.T("Multi Audio   ·   C#     →     Попробовать Rust","Multi Audio   ·   C#     →     Try Rust");
     audio.Invalidate();
    };
    audio=Btn("",0,218,522,()=>{
     if(AudioKernel.Enabled)AudioKernel.Enabled=false;
     else if(AudioKernel.Available)AudioKernel.Enabled=true;
     else MessageBox.Show(L.T("Модуль Rust недоступен. Работает C#.","Rust module unavailable. Using C#."),"Desktop Island");
     refreshAudio();
    });
    refreshAudio();
    Hint(L.T("Переключается сразу. При обычном запуске работает C#.","Switches immediately. Normal startup uses C#."),258,28);
    ToggleAt(L.T("Автоматические обновления с GitHub","Automatic updates from GitHub"),290,Config.Auto,v=>{Config.Auto=v;Config.Save();if(v)a.updateAt=a.Now+1500;});
    Label msg=Hint(Updates.Message,346,75);
    Key check=null;
    check=Btn(L.T("Проверить обновления","Check for updates"),0,438,252,async ()=>{
     check.Enabled=false;msg.Text=L.T("Проверяю…","Checking…");
     await System.Threading.Tasks.Task.Run(()=>Updates.Check());
     if(!check.IsDisposed){msg.Text=Updates.Message;check.Enabled=true;}
    });
    Btn("GitHub  ↗",267,438,253,()=>{try{System.Diagnostics.Process.Start("https://github.com/StingMFICS/Desktop-Island");}catch{}});
   }
   body.ResumeLayout();body.Invalidate();
  }
  void SwitchLanguage(bool en){
   if(en==Config.English)return;
   Config.English=en;Config.Save();a.draw=true;
   a.NotifyLanguage();
   var owner=a;Close();owner.OpenSettings(6);
  }
  public void RefreshNight(){
   if(section!=2||nightKey==null||nightKey.IsDisposed)return;
   nightKey.Text=nightKey.AccessibleName=a.NightLabel;nightKey.Enabled=!a.nightBusy;
   status.Text=a.nightStatus.Length==0?L.T("Быстрое переключение — значок луны на островке.","Click the moon on the island for quick access."):a.nightStatus;
   volume.Enabled=light.Enabled=!a.night&&!a.nightBusy;
  }
 }
}
}
