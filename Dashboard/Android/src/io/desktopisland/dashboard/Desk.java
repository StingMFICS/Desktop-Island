package io.desktopisland.dashboard;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.net.Uri;
import android.os.SystemClock;
import android.view.*;
import android.widget.*;
import android.util.Base64;
import org.json.JSONObject;
import java.io.*;
import java.nio.charset.StandardCharsets;
import static io.desktopisland.dashboard.Main.*;

final class Desk {
    final Hub h;
    final Main a;
    AlertDialog dialog;
    final LiveScreen live;
    TextView status;
    EditText text;
    volatile int generation;
    int picker=-1;
    boolean busy;
    final java.util.concurrent.ExecutorService commands=java.util.concurrent.Executors.newSingleThreadExecutor();
    final java.util.ArrayDeque<String> pending=new java.util.ArrayDeque<>();
    long queuedAt;
    void dropQueued(){pending.clear();}
    void dispatchNext(){
        if(!a.visible||(!"end".equals(pending.peekFirst())&&SystemClock.elapsedRealtime()-queuedAt>650)){dropQueued();return;}
        if(!pending.isEmpty())send(pending.removeFirst());
    }
    volatile long expires;
    float x,y;
    final Runnable timeout=this::close;
    Desk(Hub hub){h=hub;a=h.a;live=new LiveScreen(this);}
    Movie movie;AlertDialog browser;
    String selected="",selectedName="";int selectedSize;
    void stopMovie(){if(movie!=null)movie.close();}
    void openMovie(){if(movie!=null||dialog==null||!a.visible)return;live.pause();try{movie=new Movie(this);}catch(Exception e){a.toast("Не удалось открыть видео");live.start();}}
    void browse(String path){run("browse:"+path,l->l.request("files=list:"+path));}
    void showFiles(String path,byte[] buf){
     try{
      JSONObject data=new JSONObject(new String(buf,StandardCharsets.UTF_8));
      org.json.JSONArray rows=data.getJSONArray("items");
      java.util.ArrayList<String> labels=new java.util.ArrayList<>();
      java.util.ArrayList<Runnable> actions=new java.util.ArrayList<>();
      if(!path.equals("root:0")){labels.add("↑  Все папки");actions.add(()->browse("root:0"));}
      for(int k=0;k<rows.length();k++){
       JSONObject row=rows.getJSONObject(k);String id=row.getString("id"),name=row.getString("name");long size=row.getLong("size");boolean dir=row.getBoolean("dir");
       labels.add(dir?"▸  "+name:name+"   ·   "+((size+1023)/1024)+" КиБ");
       actions.add(()->{if(dir){browse(id+":0");return;}
        if(size<=0||size>8388608){a.toast("Скачивание от 1 байта до 8 МиБ");return;}
        selected=id;selectedName=name;selectedSize=(int)size;pick(true);
       });
      }
      if(data.getInt("next")>=0){labels.add("Следующая страница  →");actions.add(()->browse(path.split(":")[0]+":"+data.optInt("next")));}
      if(browser!=null)browser.dismiss();
      browser=new AlertDialog.Builder(a).setTitle("Папки ПК   /   до 8 МиБ").setItems(labels.toArray(new String[0]),(d,n)->actions.get(n).run()).setPositiveButton("В обмен", (d,n)->pick(false)).setNegativeButton("Закрыть",null).create();
      browser.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);browser.show();
     }catch(Exception e){a.toast("Не удалось открыть папку");}
    }
    void close(){
        if(browser!=null)browser.dismiss();browser=null;selectedName=selected="";selectedSize=0;
        a.ui.removeCallbacks(timeout);generation++;busy=false;picker=-1;dropQueued();
        AlertDialog d=dialog;dialog=null;
        stopMovie();live.detach();
        if(text!=null)text.setText("");
        text=null;status=null;
        if(d!=null&&d.isShowing())d.dismiss();
    }
    void tick(){
        if(dialog==null)return;
        int n=h.p.optInt("access");
        if(n<=0){close();return;}
        expires=SystemClock.elapsedRealtime()+n*1000L;
        a.ui.removeCallbacks(timeout);a.ui.postDelayed(timeout,n*1000L);
        status.setText((h.p.has("idleMinutes")?"До отключения при бездействии  ":"Осталось ")+n/60+" мин "+n%60+" с    "+h.p.optString("shareMessage","")+"\n"+h.p.optString("offer",""));
    }
    void open(){
        if(!h.connected())return;
        int n=h.p.optInt("access");
        if(n<0){a.toast("Запрос уже на экране ПК");return;}
        if(n==0&&h.p.optBoolean("trustedDesk")){h.secure("Управлять компьютером","desk");return;}
        if(n==0){h.confirm("Открыть доступ к ПК","Нужно подтвердить на ПК в течение 45 секунд. Оставь пульт открытым или снова нажми «Экран и ввод». После подтверждения откроется экран ПК. Доступны мышь, текст и файлы.","desk");return;}
        close();
        ScrollView scroll=new ScrollView(a);LinearLayout c=new LinearLayout(a);c.setOrientation(1);a.pad(c,14,10);scroll.addView(c);
        status=a.label(c,"",14,GREEN,0);
        live.attach(c);
        h.pair(c,"Видео H.264",this::openMovie,"Файлы ПК",()->browse("root:0"));
        h.pair(c,"Открыть Happ",()->h.secure("Открыть Happ","launch=Happ"),"Завершить",()->send("end"));
        h.pair(c,"Enter",()->send("enter"),"Backspace",()->send("backspace"));
        TextView pad=a.add(c,new TextView(a),125,10);pad.setText("ТАЧПАД");pad.setGravity(Gravity.CENTER);pad.setTextColor(MUTED);pad.setBackground(a.bg(SOFT,18));
        pad.setOnTouchListener((v,e)->{
            int action=e.getActionMasked();
            if(action==MotionEvent.ACTION_DOWN){x=e.getX();y=e.getY();v.getParent().requestDisallowInterceptTouchEvent(true);}
            if(action==MotionEvent.ACTION_MOVE||action==MotionEvent.ACTION_UP){
                int dx=(int)((e.getX()-x)*1.6f),dy=(int)((e.getY()-y)*1.6f);
                if(dx!=0||dy!=0){send("move="+dx+","+dy);x=e.getX();y=e.getY();}
            }
            return true;
        });
        h.pair(c,"Левая кнопка",()->send("click=left"),"Правая",()->send("click=right"));
        h.pair(c,"Прокрутка ↑",()->send("scroll=up"),"Прокрутка ↓",()->send("scroll=down"));
        a.title(c,"КЛАВИАТУРА И БУФЕР");
        text=a.add(c,new EditText(a),-2,8);text.setMaxLines(5);text.setHint("Текст для ПК");text.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        h.pair(c,"Вставить на ПК",()->encode("paste"),"В буфер ПК",()->encode("text"));
        a.button(c,"Скопировать текст из буфера ПК",false,8,()->send("clip"));
        a.title(c,"БРАУЗЕР И ПРЕЗЕНТАЦИИ");
        h.pair(c,"Вкладка ←",()->send("lefttab"),"Вкладка →",()->send("tab"));
        h.pair(c,"Слайд ←",()->send("prev"),"Слайд →",()->send("next"));
        h.pair(c,"Начать  ·  F5",()->send("start"),"Выйти  ·  Esc",()->send("esc"));

        dialog=new AlertDialog.Builder(a).setView(scroll).setNegativeButton("Свернуть",null).create();
        dialog.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        dialog.setOnDismissListener(d->{if(d==dialog)close();});dialog.show();tick();live.start();
    }
    void encode(String op){
        String s=text.getText().toString();
        if(s.isEmpty()||s.length()>12000){a.toast("Введи от 1 до 12 000 знаков");return;}
        send(op+"="+Base64.encodeToString(s.getBytes(StandardCharsets.UTF_8),Base64.NO_WRAP));
    }
    interface Link {byte[] request(String op)throws Exception;}
    interface Work {byte[] run(Link link)throws Exception;}
    void run(String op,Work work){
        if(busy||dialog==null||!h.connected())return;
        int g=generation,rev=a.revision;Pc pc=a.pc;String key=a.key;Pc.Pass pass=a.away?a.pass:null;
        busy=true;
        commands.execute(()->{
            try{
                byte[] result=work.run(cmd->{
                    if(generation!=g||rev!=a.revision||Thread.currentThread().isInterrupted()||SystemClock.elapsedRealtime()>=expires)throw new IOException();
                    return pc.action(pass,key,"desk:"+cmd);
                });
                a.post(()->{
                    if(g!=generation)return;
                    busy=false;
                    if(SystemClock.elapsedRealtime()>=expires||rev!=a.revision||op.equals("end")){close();a.poll(null);return;}
                    live.interact();dispatchNext();
                    if(op.startsWith("browse:")){showFiles(op.substring(7),result);}
                    else if(op.equals("clip")){
                        try{
                            String value=new JSONObject(new String(result,StandardCharsets.UTF_8)).getString("text");
                            if(!value.isEmpty())a.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("ПК",value));
                            a.toast(value.isEmpty()?"Нет текста": "Скопировано в буфер телефона");
                        }catch(Exception e){a.toast("Буфер недоступен");}
                    }else if(op.equals("upload"))a.toast("Сохранено в обмене на ПК");
                    else if(op.equals("download"))a.toast("Файл сохранён");
                    else if(op.startsWith("text=")||op.startsWith("paste="))a.toast("Текст передан");
                });
            }catch(Exception e){a.post(()->{if(generation==g){busy=false;if("end".equals(pending.peekFirst())){dispatchNext();return;}dropQueued();a.toast("Действие недоступно. Проверь разрешение на ПК и размер файла");a.poll(null);}});}
        });
    }
    void send(String op){
        if(dialog==null)return;
        if(!op.equals("end")&&!a.visible)return;
        if(busy){
            if(op.equals("end")){dropQueued();queuedAt=SystemClock.elapsedRealtime();pending.add(op);return;}
            if("end".equals(pending.peekLast()))return;
            boolean move=op.startsWith("move=");
            if(!move&&!op.startsWith("tap=")&&!op.startsWith("righttap=")&&!op.startsWith("click=")&&!op.startsWith("scroll=")){
                a.toast("Подожди завершения команды");return;
            }
            if(pending.isEmpty())queuedAt=SystemClock.elapsedRealtime();
            if(move&&pending.peekLast()!=null&&pending.peekLast().startsWith("move=")){
                String[] last=pending.removeLast().substring(5).split(",");
                String[] now=op.substring(5).split(",");
                int x=Math.max(-600,Math.min(600,Integer.parseInt(last[0])+Integer.parseInt(now[0])));
                int y=Math.max(-600,Math.min(600,Integer.parseInt(last[1])+Integer.parseInt(now[1])));
                op="move="+x+","+y;
            }
            if(pending.size()<3)pending.add(op);
            return;
        }
        final String cmd=op;
        live.activate();run(cmd,link->link.request(cmd));
    }
    void pick(boolean download){
        if(busy)return;
        String name=selectedName;
        if(download&&name.isEmpty()){a.toast("Сначала выбери файл на ПК");return;}
        Intent i=new Intent(download?Intent.ACTION_CREATE_DOCUMENT:Intent.ACTION_OPEN_DOCUMENT).setType("*/*").addCategory(Intent.CATEGORY_OPENABLE);
        if(download)i.putExtra(Intent.EXTRA_TITLE,name);
        picker=generation;
        try{a.startActivityForResult(i,download?82:81);}catch(ActivityNotFoundException e){a.toast("Нет файлового менеджера");}
    }
    void result(int req,int res,Intent data){
        if((req!=81&&req!=82)||res!=Activity.RESULT_OK||data==null||data.getData()==null||generation!=picker)return;
        picker=-1;Uri uri=data.getData();if(!"content".equals(uri.getScheme()))return;
        int size=selectedSize;String fileId=selected;final int limit=8*1024*1024;
        if(req==81)run("upload",link->{
            try(InputStream in=a.getContentResolver().openInputStream(uri);ByteArrayOutputStream mem=new ByteArrayOutputStream()){
                byte[] temp=new byte[32768];int n;
                while((n=in.read(temp))!=-1){if(mem.size()+n>limit)throw new IOException();mem.write(temp,0,n);}
                if(mem.size()==0)throw new IOException();
                byte[] all=mem.toByteArray();link.request("begin="+all.length);
                for(int pos=0;pos<all.length;pos+=45000)link.request("part="+pos+":"+Base64.encodeToString(all,pos,Math.min(45000,all.length-pos),Base64.NO_WRAP));
                String filename="Mobile.bin";
                try(android.database.Cursor row=a.getContentResolver().query(uri,new String[]{android.provider.OpenableColumns.DISPLAY_NAME},null,null,null)){
                    if(row!=null&&row.moveToFirst()&&!row.isNull(0))filename=row.getString(0);
                }catch(Exception ignored){}
                return link.request("files=put:"+Base64.encodeToString(filename.getBytes(StandardCharsets.UTF_8),Base64.NO_WRAP));
            }
        });
        else run("download",link->{
            if(size<1||size>limit)throw new IOException();
            try(ByteArrayOutputStream mem=new ByteArrayOutputStream(size)){
                while(mem.size()<size){
                    byte[] b=link.request("files=get:"+fileId+":"+mem.size());
                    if(b.length==0||b.length+mem.size()>size)throw new IOException();mem.write(b);
                }
                try(OutputStream out=a.getContentResolver().openOutputStream(uri,"wt")){mem.writeTo(out);}
                return new byte[0];
            }
        });
    }
}
