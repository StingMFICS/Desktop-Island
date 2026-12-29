package io.desktopisland.dashboard;

import android.app.Dialog;
import android.graphics.Color;
import android.media.*;
import android.os.SystemClock;
import android.view.*;
import android.widget.*;
import java.io.*;
import java.nio.ByteBuffer;
import java.util.UUID;

final class Movie implements SurfaceHolder.Callback {
 final Desk desk;final Main a;final Dialog dialog;final SurfaceView screen;final FrameLayout stage;
 final TextView audio;
 boolean sound,ready;volatile int serial;
 int width=1280,height=720;
 Movie(Desk d){
  desk=d;a=d.a;dialog=new Dialog(a,android.R.style.Theme_Material_NoActionBar_Fullscreen);
  dialog.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE|WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
  LinearLayout box=new LinearLayout(a);box.setOrientation(1);box.setBackgroundColor(Color.BLACK);
  stage=new FrameLayout(a);box.addView(stage,new LinearLayout.LayoutParams(-1,0,1));
  screen=new SurfaceView(a);screen.setSecure(true);stage.addView(screen,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
  screen.getHolder().addCallback(this);
  stage.addOnLayoutChangeListener((v,x,y,z,t,l,r,u,b)->fit());
  screen.setOnTouchListener((v,e)->{
   if(e.getActionMasked()==MotionEvent.ACTION_UP&&ready&&screen.getWidth()>0&&screen.getHeight()>0)
    d.send("tap="+Math.round(10000*e.getX()/screen.getWidth())+","+Math.round(10000*e.getY()/screen.getHeight()));
   return true;
  });
  LinearLayout bar=new LinearLayout(a);bar.setOrientation(0);box.addView(bar);
  audio=control(bar,"Звук выкл.",()->{sound=!sound;audioLabel();play();});
  control(bar,"H.264  ·  Назад",this::close);
  dialog.setContentView(box);dialog.setOnDismissListener(v->{
   serial++;if(d.movie==this){d.movie=null;if(a.visible&&d.dialog!=null)d.live.start();}
  });
  dialog.show();
 }
 void audioLabel(){audio.setText(sound?"Звук вкл.":"Звук выкл.");}
 TextView control(LinearLayout bar,String text,Runnable action){
  TextView b=new TextView(a);b.setText(text);b.setTextColor(Main.GREEN);b.setGravity(Gravity.CENTER);b.setOnClickListener(v->action.run());
  bar.addView(b,new LinearLayout.LayoutParams(0,a.dp(60),1));return b;
 }
 void fit(){
  double scale=Math.min(stage.getWidth()/(double)width,stage.getHeight()/(double)height);
  if(scale<=0)return;int w=(int)(width*scale),h=(int)(height*scale);
  if(screen.getLayoutParams().width!=w||screen.getLayoutParams().height!=h)screen.setLayoutParams(new FrameLayout.LayoutParams(w,h,Gravity.CENTER));
 }
 void close(){serial++;dialog.dismiss();}
 public void surfaceCreated(SurfaceHolder h){ready=true;play();}
 public void surfaceChanged(SurfaceHolder h,int f,int w,int y){}
 public void surfaceDestroyed(SurfaceHolder h){ready=false;serial++;}
 void play(){
  if(!ready||!a.visible)return;
  final int id=++serial,rev=a.revision;
  final Pc pc=a.pc;final String key=a.key;final Pc.Pass pass=a.away?a.pass:null;
  final boolean withSound=sound;
  final String cmd="desk:av="+(sound?"1:":"0:")+UUID.randomUUID();
  desk.live.frames.execute(()->{
   MediaCodec codec=null;AudioTrack out=null;
   try{
    MediaCodec.BufferInfo info=new MediaCodec.BufferInfo();
    long stamp=0,last=SystemClock.elapsedRealtime();
    while(id==serial&&a.revision==rev&&SystemClock.elapsedRealtime()<desk.expires){
     byte[] packet=pc.action(pass,key,cmd);
     if(id!=serial||a.revision!=rev)break;
     ByteBuffer b=ByteBuffer.wrap(packet);
     final int w=b.getShort()&65535,h=b.getShort()&65535;
     if(w<2||h<2||w>1280||h>720)throw new IOException();
     if(codec==null){
      a.post(()->{if(id==serial){width=w;height=h;fit();}});
      codec=MediaCodec.createDecoderByType("video/avc");
      MediaFormat format=MediaFormat.createVideoFormat("video/avc",w,h);
      format.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE,1500000);
      if(android.os.Build.VERSION.SDK_INT>=30)format.setInteger("low-latency",1);
      ByteBuffer init=b.duplicate();
      while(init.remaining()>=4){
       int header=init.getInt(),n=header&0xffffff,offset=init.position();
       if(n>init.remaining())throw new IOException();
       if((header>>>24)==86){
        int sps=-1,pps=-1,end=-1;
        for(int p=offset;p+4<offset+n;p++){
         if(packet[p]!=0||packet[p+1]!=0||packet[p+2]!=0||packet[p+3]!=1)continue;
         int nal=packet[p+4]&31;
         if(pps>=0){end=p;break;}
         if(nal==7)sps=p;else if(nal==8)pps=p;
        }
        if(sps>=0&&pps>sps&&end>pps){
         format.setByteBuffer("csd-0",ByteBuffer.wrap(java.util.Arrays.copyOfRange(packet,sps,pps)));
         format.setByteBuffer("csd-1",ByteBuffer.wrap(java.util.Arrays.copyOfRange(packet,pps,end)));
        }
        break;
       }
       init.position(offset+n);
      }
      codec.configure(format,screen.getHolder().getSurface(),null,0);codec.start();
      if(withSound){
       int size=Math.max(9600,AudioTrack.getMinBufferSize(24000,AudioFormat.CHANNEL_OUT_MONO,AudioFormat.ENCODING_PCM_16BIT));
       out=new AudioTrack(AudioManager.STREAM_MUSIC,24000,AudioFormat.CHANNEL_OUT_MONO,AudioFormat.ENCODING_PCM_16BIT,size,AudioTrack.MODE_STREAM);out.play();
      }
     }
     while(b.hasRemaining()&&id==serial){
      int header=b.getInt(),kind=header>>>24,n=header&0xffffff,offset=b.position();
      if(n<1||n>b.remaining())throw new IOException();
      b.position(offset+n);
      if(kind==65){if(out!=null)out.write(packet,offset,n,AudioTrack.WRITE_NON_BLOCKING);continue;}
      if(kind!=86)throw new IOException();
      int slot=codec.dequeueInputBuffer(50000);if(slot<0)throw new IOException();
      ByteBuffer input=codec.getInputBuffer(slot);input.clear();input.put(packet,offset,n);
      codec.queueInputBuffer(slot,0,n,stamp,0);stamp+=41667;
      for(;;){
       int idx=codec.dequeueOutputBuffer(info,2500);
       if(idx==MediaCodec.INFO_TRY_AGAIN_LATER)break;
       if(idx>=0){codec.releaseOutputBuffer(idx,true);last=SystemClock.elapsedRealtime();}
      }
      if(SystemClock.elapsedRealtime()-last>3500)throw new IOException();
     }
    }
   }catch(Exception e){a.post(()->{if(id==serial){a.toast("H.264 недоступен. Возвращаю обычный экран");close();}});}
   finally{
    if(out!=null)try{out.release();}catch(Exception ignored){}
    if(codec!=null)try{codec.release();}catch(Exception ignored){}
    if(a.revision==rev)try{pc.action(pass,key,"desk:av=stop");}catch(Exception ignored){}
   }
  });
 }
}
