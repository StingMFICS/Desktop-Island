package io.desktopisland.dashboard;

import android.app.Dialog;
import android.graphics.*;
import android.os.SystemClock;
import android.view.*;
import android.widget.*;
import java.util.concurrent.*;
import static io.desktopisland.dashboard.Main.*;

// Only one frame in flight, with input and the status poll on their own queue.
final class LiveScreen {
    final Desk desk;
    final Main a;
    final ExecutorService frames=Executors.newSingleThreadExecutor();
    Surface small,large;
    Dialog wide;
    TextView badge,play;
    Bitmap image;
    boolean playing,fetching;
    int faults;
    boolean detailed;
    long activeUntil,interaction,lastBadge;
    TextView quality,fullQuality;
    void activate(){activeUntil=SystemClock.elapsedRealtime()+3000;}
    void interact(){activate();interaction++;if(!fetching)schedule(8);}
    String qualityLabel(){return detailed?"Детально":"Быстро";}
    void changeQuality(){
        detailed=!detailed;
        if(quality!=null)quality.setText(qualityLabel());
        if(fullQuality!=null)fullQuality.setText(qualityLabel());
        interact();
    }
    volatile int epoch;
    final Runnable next=this::fetch;
    LiveScreen(Desk d){desk=d;a=d.a;}
    void attach(LinearLayout parent){
        detailed=false;lastBadge=0;
        badge=a.label(parent,"",13,GREEN,10);
        small=new Surface();
        a.add(parent,small,194,5);
        LinearLayout row=a.group(parent,true,6);
        if(desk.h.p.optBoolean("fastFrames"))quality=a.button(row,qualityLabel(),false,0,this::changeQuality);
        play=a.button(row,"Пауза",false,5,()->{if(playing)pause();else start();});
        a.button(row,"Во весь экран",true,6,this::expand);
        a.label(parent,"Касание — клик, удержание — правая кнопка. Разведи пальцы для увеличения. Видеоряд расходует трафик.",13,MUTED,7);
    }
    void expand(){
        if(wide!=null||small==null)return;
        if(!playing)start();
        Dialog win=new Dialog(a,android.R.style.Theme_Material_NoActionBar_Fullscreen);
        wide=win;
        LinearLayout root=new LinearLayout(a);root.setOrientation(1);root.setBackgroundColor(BG);
        root.setFitsSystemWindows(true);
        large=new Surface();root.addView(large,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout bar=a.group(root,true,0);a.pad(bar,6,3);
        if(desk.h.p.optBoolean("fastFrames"))fullQuality=a.button(bar,qualityLabel(),false,0,this::changeQuality);
        a.button(bar,"1×",false,0,()->large.reset());
        a.button(bar,"Enter",false,4,()->desk.send("enter"));
        a.button(bar,"Назад",false,4,win::dismiss);
        a.button(bar,"Стоп",false,4,()->desk.send("end"));
        win.setContentView(root);
        win.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        win.setOnDismissListener(d->{if(wide==d){large=null;wide=null;fullQuality=null;if(small!=null)small.invalidate();}});
        win.show();win.getWindow().setLayout(-1,-1);
    }
    void pause(){
        playing=false;epoch++;a.ui.removeCallbacks(next);
        if(play!=null)play.setText("Продолжить");
        if(badge!=null)badge.setText("Пауза · касания отключены");
        image=null;redraw();
    }
    void detach(){
        pause();if(wide!=null)wide.dismiss();wide=null;large=small=null;play=badge=quality=fullQuality=null;
    }
    void start(){
        if(playing||desk.dialog==null||!a.visible||small==null)return;
        epoch++;playing=true;faults=0;activate();play.setText("Пауза");
        badge.setText("Получаю экран…");schedule(0);
    }
    void redraw(){if(large!=null)large.invalidate();else if(small!=null)small.invalidate();}
    void schedule(long ms){a.ui.removeCallbacks(next);if(playing)a.ui.postDelayed(next,ms);}
    void fetch(){
        if(!playing||fetching||small==null||desk.dialog==null||!a.visible)return;
        if(SystemClock.elapsedRealtime()>=desk.expires){pause();return;}
        if(!a.online){schedule(250);return;}
        final int e=epoch,rev=a.revision;
        final Pc pc=a.pc;final Pc.Pass pass=a.away?a.pass:null;final String token=a.key;
        final boolean fast=desk.h.p.optBoolean("fastFrames"),away=pass!=null;
        final long seen=interaction;
        final String cmd=fast?(detailed?"wide":away?"swift":"live"):
            desk.h.p.optBoolean("live")?(large==null||away?"live":"wide"):"picture";
        final boolean active=SystemClock.elapsedRealtime()<activeUntil;
        final long delay=fast?(detailed?(away?240:120):away?(active?125:290):(active?67:135)):
            cmd.equals("picture")?950:away?640:235;
        final long begin=SystemClock.elapsedRealtime();fetching=true;
        frames.execute(()->{
            Bitmap result=null;int code=0;
            try{
                if(e!=epoch)throw new InterruptedException();
                byte[] raw=pc.action(pass,token,"desk:"+cmd);
                BitmapFactory.Options size=new BitmapFactory.Options();size.inJustDecodeBounds=true;
                BitmapFactory.decodeByteArray(raw,0,raw.length,size);
                if(size.outWidth>0&&size.outWidth<=2048&&size.outHeight>0&&size.outHeight<=2048)
                    result=BitmapFactory.decodeByteArray(raw,0,raw.length);
            }catch(Pc.Refused ex){code=ex.status;}catch(Exception ignored){}
            final Bitmap frame=result;final int response=code;
            a.post(()->{
                fetching=false;
                if(epoch!=e||!playing||!a.visible||a.revision!=rev||small==null){schedule(200);return;}
                if(SystemClock.elapsedRealtime()>=desk.expires||response==401||response==403){desk.close();a.poll(null);return;}
                if(frame==null){
                    if(response!=429&&++faults>=4){pause();a.toast("Нет изображения. Нажми «Продолжить» для повторной попытки.");return;}
                    if(response!=429){image=null;redraw();badge.setText("Жду ответа ПК…");}
                    schedule(response==429?(fast?55:300):1100);return;
                }
                image=frame;faults=0;redraw();
                long now=SystemClock.elapsedRealtime(),took=now-begin;
                if(now-lastBadge>=500){
                    lastBadge=now;
                    badge.setText((away?"Интернет":"Wi-Fi")+"  ·  "+frame.getWidth()+" × "+frame.getHeight()+"  ·  Кадр "+took+" мс");
                }
                schedule(Math.max(fast?4:30,(fast&&seen!=interaction?55:delay)-took));
            });
        });
    }
    final class Surface extends View {
        final Paint paint=new Paint(Paint.FILTER_BITMAP_FLAG);
        float zoom=1,ox,oy,startX,startY;
        boolean moved;
        final ScaleGestureDetector pinch;
        Surface(){
            super(LiveScreen.this.a);
            setBackgroundColor(Color.BLACK);
            pinch=new ScaleGestureDetector(a,new ScaleGestureDetector.SimpleOnScaleGestureListener(){
                public boolean onScale(ScaleGestureDetector d){
                    float nextZoom=Math.min(5,Math.max(1,zoom*d.getScaleFactor()));
                    float x=d.getFocusX()-getWidth()/2f,y=d.getFocusY()-getHeight()/2f;
                    ox=x-(x-ox)*nextZoom/zoom;oy=y-(y-oy)*nextZoom/zoom;
                    zoom=nextZoom;moved=true;invalidate();return true;
                }
            });
        }
        void reset(){zoom=1;ox=oy=0;invalidate();}
        RectF dest(){
            float w=getWidth(),h=getHeight(),scale=zoom*Math.min(w/image.getWidth(),h/image.getHeight());
            float fw=image.getWidth()*scale,fh=image.getHeight()*scale;
            float dx=Math.max(0,(fw-w)/2),dy=Math.max(0,(fh-h)/2);
            ox=Math.max(-dx,Math.min(dx,ox));oy=Math.max(-dy,Math.min(dy,oy));
            return new RectF((w-fw)/2+ox,(h-fh)/2+oy,(w+fw)/2+ox,(h+fh)/2+oy);
        }
        protected void onDraw(Canvas c){if(image!=null)c.drawBitmap(image,null,dest(),paint);}
        public boolean onTouchEvent(MotionEvent e){
            if(!playing||image==null)return false;
            pinch.onTouchEvent(e);
            int kind=e.getActionMasked();float x=e.getX(),y=e.getY();
            if(kind==MotionEvent.ACTION_DOWN){
                moved=false;startX=x;startY=y;
                if(zoom>1||this==large)getParent().requestDisallowInterceptTouchEvent(true);
            }
            if(e.getPointerCount()>1){moved=true;getParent().requestDisallowInterceptTouchEvent(true);}
            if(kind==MotionEvent.ACTION_MOVE&&e.getPointerCount()==1){
                if(Math.hypot(x-startX,y-startY)>a.dp(6))moved=true;
                if(moved&&zoom>1){ox+=x-startX;oy+=y-startY;startX=x;startY=y;invalidate();}
            }
            if(kind==MotionEvent.ACTION_UP&&!moved){
                RectF r=dest();
                if(r.contains(x,y)){
                    boolean right=e.getEventTime()-e.getDownTime()>500&&desk.h.p.optBoolean("live");
                    desk.send((right?"righttap=":"tap=")+Math.round((x-r.left)*10000/r.width())+","+Math.round((y-r.top)*10000/r.height()));
                }
            }
            return true;
        }
    }
}
