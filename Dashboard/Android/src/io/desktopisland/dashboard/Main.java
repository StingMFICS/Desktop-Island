package io.desktopisland.dashboard;

import android.app.*;
import android.content.*;
import android.content.res.ColorStateList;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.*;
import android.text.*;
import android.view.*;
import android.view.inputmethod.InputMethodManager;
import android.widget.*;
import org.json.*;
import java.util.Locale;
import java.util.concurrent.*;
import javax.net.ssl.SSLException;

public final class Main extends Activity {
    static final int BG=0xff0e1015, CARD=0xff1a1e26, SOFT=0xff282e39, INK=0xfff4f6fb,
            MUTED=0xffabb4c6, GREEN=0xffc0fa80, VIOLET=0xffbda5ff, WARN=0xffffb6a4;
    final Handler ui=new Handler(Looper.getMainLooper());
    final ExecutorService worker=Executors.newSingleThreadExecutor();
    final Runnable again=()->poll(null);
    Vault vault;
    Hub hub;
    Updates updates;
    Pc pc;
    String key="",remote="",cover="";
    boolean visible,busy,online,away,forceAway;
    Pc.Pass pass;
    boolean viaMini;
    Pc.Pass current(){return away?(viaMini?pc.mini:pass):null;}
    boolean canMini(){return pc!=null&&pc.mini!=null&&pc.mini.valid();}
    TextView ticketText,modeButton;
    long retryHome;
    int tab,revision;
    LinearLayout root,body,nav;
    ScrollView scroll;
    EditText address,pin;
    TextView badge,error,submit,uptime,mem,down,up,cpu,gpu,cn,gn,ct,gt;
    TextView track,artist,play,prev,next,mute,output,multi,elapsed,brightness,volume;
    SeekBar sound,light,position;
    LinearLayout extraLevels;
    TextView mainName;
    Plot plot;
    ProgressBar memory;
    ImageView art;
    JSONObject state;
    int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    GradientDrawable bg(int color,int r){
        GradientDrawable g=new GradientDrawable();g.setColor(color);g.setCornerRadius(dp(r));return g;
    }
    void pad(View v,int x,int y){v.setPadding(dp(x),dp(y),dp(x),dp(y));}
    <T extends View>T add(LinearLayout parent,T v,int height,int gap){
        boolean row=parent.getOrientation()==LinearLayout.HORIZONTAL;
        LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(row?0:-1,height<0?height:dp(height),row?1:0);
        if(row)lp.leftMargin=dp(gap);else lp.topMargin=dp(gap);
        parent.addView(v,lp);return v;
    }
    LinearLayout group(LinearLayout parent,boolean row,int gap){
        LinearLayout l=new LinearLayout(this);l.setOrientation(row?0:1);
        if(row)l.setGravity(Gravity.CENTER_VERTICAL);return add(parent,l,-2,gap);
    }
    LinearLayout panel(LinearLayout parent,int gap){
        LinearLayout c=group(parent,false,gap);c.setBackground(bg(CARD,23));pad(c,17,17);return c;
    }
    TextView label(LinearLayout parent,String text,int size,int color,int gap){
        TextView t=new TextView(this);t.setText(text);t.setTextSize(size);t.setTextColor(color);
        t.setIncludeFontPadding(false);t.setLineSpacing(dp(2),1);
        if(size>=18)t.setTypeface(Typeface.create("sans-serif-medium",0));
        return add(parent,t,-2,gap);
    }
    TextView title(LinearLayout parent,String text){
        TextView t=label(parent,text,12,MUTED,0);t.setLetterSpacing(.08f);return t;
    }
    void trim(TextView t,int lines){t.setMaxLines(lines);t.setEllipsize(TextUtils.TruncateAt.END);}
    TextView button(LinearLayout l,String text,boolean primary,int gap,Runnable go){
        TextView t=label(l,text,14,primary?BG:INK,gap);
        t.setGravity(Gravity.CENTER);t.setBackground(bg(primary?GREEN:SOFT,16));t.setMinHeight(dp(50));pad(t,6,9);
        t.setTypeface(Typeface.create("sans-serif-medium",0));t.setFocusable(true);
        t.setOnClickListener(v->{v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);go.run();});
        t.setOnTouchListener((v,e)->{v.setAlpha(e.getActionMasked()==MotionEvent.ACTION_DOWN?.69f:1f);return false;});
        return t;
    }
    void enable(View v,boolean enabled){v.setEnabled(enabled);v.setAlpha(enabled?1:.4f);}
    void toast(String msg){Toast.makeText(this,msg,Toast.LENGTH_SHORT).show();}
    @Override public void onCreate(Bundle b){
        super.onCreate(b);
        hub=new Hub(this);
        updates=new Updates(this);
        vault=new Vault(getSharedPreferences("private",MODE_PRIVATE));
        remote=vault.get("remote");
        getWindow().setStatusBarColor(BG);getWindow().setNavigationBarColor(BG);
        root=new LinearLayout(this);root.setOrientation(1);root.setBackgroundColor(BG);
        if(Build.VERSION.SDK_INT>=30){
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((v,i)->{
                Insets a=i.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
                v.setPadding(a.left,a.top,a.right,a.bottom);return i;
            });
        }
        setContentView(root);
        LinearLayout head=group(root,true,0);pad(head,19,14);
        label(head,"PC Dashboard",17,INK,0).setTypeface(Typeface.DEFAULT_BOLD);
        badge=label(head,"●  Подключение",13,MUTED,0);badge.setGravity(Gravity.END);
        scroll=new ScrollView(this);scroll.setVerticalScrollBarEnabled(false);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        body=new LinearLayout(this);body.setOrientation(1);pad(body,18,10);
        scroll.addView(body,new ScrollView.LayoutParams(-1,-2));
        nav=group(root,true,0);pad(nav,14,10);
        String incoming=fromLink(getIntent());
        connectView(incoming.isEmpty()?vault.get("ip"):incoming);
        if(!vault.get("value").isEmpty()){
            busy=true;enable(submit,false);
            worker.execute(()->{
                try{
                    Pc saved=new Pc(vault.get("ip"),vault.bytes("cert"));
                    String secret=vault.read(saved);
                    Pc.Pass restored=vault.readPass(saved);
                    post(()->{pass=restored;open(saved,secret);});
                }catch(Exception e){post(()->fail("Повтори привязку к компьютеру."));}
            });
        }
    }
    String fromLink(Intent intent){
        Uri u=intent.getData();
        if(u==null||!"pcdashboard".equals(u.getScheme())||!"connect".equals(u.getHost())||!u.isHierarchical())return "";
        String ip=u.getQueryParameter("ip");return ip==null?"":Pc.local(ip);
    }
    @Override protected void onNewIntent(Intent i){
        super.onNewIntent(i);
        String a=fromLink(i);
        if(pc==null&&!busy&&!a.isEmpty()){address.setText(a);pin.setText("");}
    }
    void post(Runnable action){ui.post(()->{if(!isFinishing()&&!isDestroyed())action.run();});}
    @Override protected void onResume(){super.onResume();visible=true;retryHome=0;poll(null);}
    @Override protected void onPause(){visible=false;hub.desk.dropQueued();hub.desk.stopMovie();hub.desk.live.pause();ui.removeCallbacks(again);super.onPause();}
    @Override protected void onDestroy(){hub.destroy();hub.desk.commands.shutdownNow();hub.desk.live.frames.shutdownNow();ui.removeCallbacksAndMessages(null);worker.shutdownNow();super.onDestroy();}
    @Override protected void onActivityResult(int request,int result,Intent data){
        super.onActivityResult(request,result,data);
        hub.result(request,result,data);
    }
    void hideKeyboard(){
        ((InputMethodManager)getSystemService(INPUT_METHOD_SERVICE)).hideSoftInputFromWindow(root.getWindowToken(),0);
    }
    EditText field(LinearLayout l,String hint,boolean secret){
        EditText t=new EditText(this);
        t.setInputType(secret?InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_VARIATION_PASSWORD:InputType.TYPE_CLASS_PHONE);
        t.setHint(hint);t.setHintTextColor(MUTED);t.setTextColor(INK);t.setTextSize(18);t.setSingleLine();
        t.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        t.setFilters(new InputFilter[]{new InputFilter.LengthFilter(secret?8:40)});
        t.setBackground(bg(BG,15));pad(t,14,14);if(secret)t.setLetterSpacing(.12f);
        return add(l,t,-2,10);
    }
    void connectView(String a){
        hub.clear();
        updates.reset();
        body.setAlpha(1f);body.removeAllViews();nav.setVisibility(View.GONE);
        badge.setText("●  Настройка");badge.setTextColor(MUTED);
        label(body,"Подключить ПК",30,INK,8);
        label(body,"Подключи телефон к домашнему Wi-Fi и открой PC Dashboard на компьютере.",15,MUTED,10);
        LinearLayout c=panel(body,22);title(c,"АДРЕС КОМПЬЮТЕРА");
        address=field(c,"IP из окна на ПК",false);address.setText(a);
        label(c,"КОД «ПРИЛОЖЕНИЕ»",12,MUTED,19);
        pin=field(c,"8 цифр",true);
        error=label(c,"",14,WARN,8);error.setVisibility(View.GONE);
        submit=button(c,"Сверить отпечаток",true,16,this::pair);
        button(body,"Открыть в браузере  ↗",false,14,this::browser);
        hub.wakeButton(body);
        label(body,"Удалённый пульт откроется в браузере. Вход на компьютере и в браузере выполняется с одного аккаунта.",13,MUTED,12);
        scroll.scrollTo(0,0);
    }
    void fail(String msg){
        busy=false;enable(submit,true);submit.setText("Сверить отпечаток");
        error.setVisibility(msg.isEmpty()?View.GONE:View.VISIBLE);error.setText(msg);
    }
    void pair(){
        if(busy)return;
        String ip=Pc.local(address.getText().toString()), code=pin.getText().toString();
        if(ip.isEmpty()){fail("Введи домашний IPv4 из левой части окна на ПК.");return;}
        if(!code.matches("[0-9]{8}")){fail("Нужны все 8 цифр из колонки «Приложение».");return;}
        hideKeyboard();busy=true;enable(submit,false);submit.setText("Ищу ПК…");error.setVisibility(View.GONE);
        worker.execute(()->{
            try{
                Pc candidate=new Pc(ip,null);
                post(()->{
                    if(!visible){fail("");return;}
                    new AlertDialog.Builder(this).setTitle(candidate.fingerprint)
                    .setMessage("Сравни все символы со строкой «Отпечаток ПК для Android» на "+ip+". Код отправится только после подтверждения.")
                    .setNegativeButton("Отмена",(d,n)->fail(""))
                    .setOnCancelListener(d->fail(""))
                    .setPositiveButton("Совпадает",(d,n)->{
                        submit.setText("Подключаю…");pin.setText("");
                        worker.execute(()->{
                            try{
                                String token=new JSONObject(candidate.send("pair","",code)).getString("token");
                                if(!token.matches("[A-Fa-f0-9]{64}"))throw new JSONException("token");
                                vault.save(candidate,token);
                                post(()->{pass=null;remote="";open(candidate,token);});
                            }catch(Pc.Refused e){post(()->fail(e.status==429?"Запроси новый код на ПК.":"Проверь код приложения на ПК."));}
                            catch(Exception e){post(()->fail("Не удалось установить защищённое соединение. Обнови код и повтори."));}
                        });
                    }).show();
                });
            }catch(Exception e){post(()->fail("ПК недоступен. Проверь Wi-Fi, адрес и разрешение в брандмауэре."));}
        });
    }
    void open(Pc p,String token){Renewal.schedule(this,true);WakeWatch.schedule(this);pc=p;key=token;busy=false;revision++;page(3);poll(null);}
    void launch(String url){
        if(!Pc.remote(url)){toast("Нужен HTTPS-адрес Dev Tunnels с порта 47321");return;}
        try{startActivity(new Intent(Intent.ACTION_VIEW,Uri.parse(url)).addCategory(Intent.CATEGORY_BROWSABLE));}
        catch(ActivityNotFoundException e){toast("Установи браузер");}
    }
    void browser(){
        if(Pc.remote(remote)){launch(remote);return;}
        EditText t=new EditText(this);t.setHint("https://…devtunnels.ms/");t.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);
        new AlertDialog.Builder(this).setTitle("Адрес удалённого пульта")
            .setMessage("Вставь ссылку «Через интернет» из окна на ПК. После подключения дома она сохранится автоматически.")
            .setView(t).setPositiveButton("Открыть",(d,n)->launch(t.getText().toString().trim()))
            .setNegativeButton("Отмена",null).show();
    }
    void page(int nextTab){
        tab=nextTab;body.removeAllViews();nav.removeAllViews();nav.setVisibility(View.VISIBLE);
        String[] names={"Система","Пульт",updates.navTitle(),"Обзор","Сцены"};
        int[] order={3,0,1,4,2};
        for(int i=0;i<order.length;i++){
            int t=order[i];TextView item=button(nav,names[t],tab==t,i==0?0:4,()->{if(tab!=t)page(t);});
            item.setTextSize(12);pad(item,1,6);item.setSingleLine(true);
            item.setAutoSizeTextTypeUniformWithConfiguration(9,13,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        }
        scroll.scrollTo(0,0);
        hub.resetViews();
        label(body,new String[]{"Система","Пульт","Подключение","Мой компьютер","Сценарии"}[tab],29,INK,2);
        if(tab==3)hub.home();else if(tab==4)hub.scenes();else
        if(tab==0){
            hub.system();
            uptime=label(body,"Получаю данные…",14,MUTED,5);
            LinearLayout c=panel(body,18);
            title(c,"ЗАГРУЗКА   /   60 СЕК");
            LinearLayout r=group(c,true,12);
            LinearLayout a=group(r,false,0),b=group(r,false,8);
            label(a,"●  CPU",13,GREEN,0);label(b,"●  GPU",13,VIOLET,0);
            cpu=label(a,"—",31,INK,4);gpu=label(b,"—",31,INK,4);
            plot=add(c,new Plot(),102,10);
            LinearLayout m=group(body,true,12);
            a=panel(m,0);b=panel(m,12);
            title(a,"ПРОЦЕССОР");title(b,"ВИДЕОКАРТА");
            ct=label(a,"—",26,GREEN,9);gt=label(b,"—",26,VIOLET,9);
            cn=label(a,"—",12,MUTED,6);gn=label(b,"—",12,MUTED,6);
            trim(cn,2);trim(gn,2);cn.setMinLines(2);gn.setMinLines(2);
            c=panel(body,12);title(c,"ПАМЯТЬ");mem=label(c,"—",18,INK,8);
            memory=add(c,new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal),10,10);
            memory.setProgressTintList(ColorStateList.valueOf(GREEN));
            c=panel(body,12);title(c,"СЕТЬ   /   МБИТ/С");r=group(c,true,9);
            down=label(r,"↓  —",21,GREEN,0);up=label(r,"↑  —",21,VIOLET,6);
        }else if(tab==1){
            hub.control();
            LinearLayout c=panel(body,18);title(c,"МЕДИА");
            LinearLayout r=group(c,true,15);
            art=new ImageView(this);art.setScaleType(ImageView.ScaleType.CENTER_CROP);art.setBackground(bg(SOFT,13));
            art.setClipToOutline(true);r.addView(art,new LinearLayout.LayoutParams(dp(64),dp(64)));
            cover="";art.setImageResource(R.drawable.icon);
            LinearLayout meta=group(r,false,14);
            track=label(meta,"—",18,INK,0);artist=label(meta,"",14,MUTED,5);
            trim(track,2);trim(artist,1);
            position=slider(c,"seek","Позиция");elapsed=label(c,"",12,MUTED,0);
            r=group(c,true,12);
            prev=button(r,"Назад",false,0,()->poll("prev"));
            play=button(r,"Пуск",true,6,()->poll("play"));
            next=button(r,"Далее",false,6,()->poll("next"));
            c=panel(body,12);title(c,"ЗВУК");
            mainName=label(c,"",14,VIOLET,10);mainName.setVisibility(View.GONE);
            volume=label(c,"—",22,INK,7);
            sound=slider(c,"volume","Громкость");
            extraLevels=group(c,false,0);
            mute=button(c,"Без звука",false,4,()->poll("mute"));
            output=button(c,"Выбрать выход",false,9,this::chooseDevice);
            multi=button(c,"Multi Audio",false,9,this::multiAudio);
            c=panel(body,12);title(c,"ЯРКОСТЬ МОНИТОРА");brightness=label(c,"—",19,INK,8);
            light=slider(c,"brightness","Яркость");
        }else{
            LinearLayout c=panel(body,18);title(c,"ДОМАШНИЙ WI-FI");
            label(c,pc.ip,23,INK,10);label(c,"HTTPS   ·   "+pc.fingerprint,14,GREEN,7);
            button(c,"Обновить",false,16,()->poll(null));
            c=panel(body,12);title(c,"ВНЕ ДОМА");
            ticketText=label(c,"",15,MUTED,10);
            modeButton=button(c,"Проверить через интернет",true,16,()->{
                forceAway=!forceAway;retryHome=0;
                showState();poll(null);
            });
            button(c,"Открыть в браузере  ↗",false,10,this::browser);
            hub.preferences();
            updates.attach(body);
            button(body,"Забыть компьютер",false,24,this::forget).setTextColor(WARN);
        }
        if(!online&&tab!=2){
            TextView outside=button(body,"Открыть в браузере  ↗",false,12,this::browser);
            body.removeView(outside);body.addView(outside,1);
        }
        showState();
    }
    void forget(){
        new AlertDialog.Builder(this).setTitle("Забыть этот компьютер?")
            .setMessage("Для подключения понадобится новый код. Если ПК недоступен, отзови доступ в окне на компьютере.")
            .setNegativeButton("Отмена",null).setPositiveButton("Забыть",(d,n)->{
                Pc old=pc;String token=key;Pc.Pass channel=current();
                pass=null;away=forceAway=false;retryHome=0;
                ++revision;ui.removeCallbacks(again);pc=null;key="";busy=false;online=false;state=null;remote="";
                vault.prefs.edit().clear().apply();Renewal.schedule(this,false);hub.forget();
                connectView(old.ip);
                worker.execute(()->{try{old.via(channel,"logout",token,".");}catch(Exception ignored){}});
            }).show();
    }
    void renderOutputLevels(JSONObject s){
        JSONArray rows=s.optBoolean("endpointLevels")?s.optJSONArray("outputs"):null;
        String main="";
        java.util.ArrayList<JSONObject> copies=new java.util.ArrayList<>();
        if(rows!=null)for(int i=0;i<rows.length();i++){
            JSONObject row=rows.optJSONObject(i);if(row==null)continue;
            if(row.optBoolean("active"))main=row.optString("key");
            else if(row.optBoolean("copy"))copies.add(row);
        }
        if(main.isEmpty())copies.clear();
        mainName.setVisibility(copies.isEmpty()?View.GONE:View.VISIBLE);
        mainName.setText(s.optString("device")+"  ·  Основной");
        StringBuilder ids=new StringBuilder(main);
        for(JSONObject row:copies)ids.append(':').append(row.optString("key"));
        if(!ids.toString().equals(extraLevels.getTag())){
            extraLevels.removeAllViews();extraLevels.setTag(ids.toString());
            for(JSONObject row:copies){
                String command="multi="+main+":"+row.optString("key")+":level:";
                String name=row.optString("label");
                LinearLayout box=group(extraLevels,false,6);
                label(box,name,14,GREEN,0);
                TextView caption=label(box,"—",22,INK,7);
                SeekBar bar=add(box,new SeekBar(this),46,4);
                bar.setMax(100);bar.setContentDescription("Громкость Windows · "+name);
                bar.setProgressTintList(ColorStateList.valueOf(GREEN));
                bar.setThumbTintList(ColorStateList.valueOf(GREEN));
                bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
                    public void onStartTrackingTouch(SeekBar b){}
                    public void onProgressChanged(SeekBar b,int v,boolean user){if(user)caption.setText(v+" %");}
                    public void onStopTrackingTouch(SeekBar b){poll(command+b.getProgress());}
                });
            }
        }
        for(int i=0;i<copies.size();i++){
            JSONObject row=copies.get(i);LinearLayout box=(LinearLayout)extraLevels.getChildAt(i);
            TextView caption=(TextView)box.getChildAt(1);SeekBar bar=(SeekBar)box.getChildAt(2);
            int level=row.optInt("level",-1);boolean ready=row.optInt("status")==1;
            enable(bar,online&&level>=0&&ready);
            if(!bar.isPressed()){
                bar.setProgress(Math.max(0,level));
                caption.setText(!ready?"Подключение…":unit(level," %")+(row.optBoolean("muted")?"  ·  Без звука":""));
            }
        }
    }
    void multiAudio(){
        if(!online||state==null||!state.has("multi"))return;
        JSONArray list=state.optJSONArray("outputs");if(list==null)return;
        JSONObject main=null;
        java.util.ArrayList<JSONObject> targets=new java.util.ArrayList<>();
        java.util.ArrayList<String> names=new java.util.ArrayList<>();
        for(int i=0;i<list.length();i++){
            JSONObject row=list.optJSONObject(i);
            if(row==null||!row.optBoolean("eligible"))continue;
            if(row.optBoolean("active")){main=row;continue;}
            targets.add(row);
            boolean copy=row.optBoolean("copy");
            String info=!copy?"":row.optInt("status")==1?
                "  ·  "+unit(row.optInt("level",row.optInt("gain",-1)),"%")+"  ·  "+row.optInt("delay")+" мс":
                row.optInt("status")<0?"  ·  Повтор…":"  ·  Запуск…";
            names.add((copy?"✓   ":"＋   ")+row.optString("label")+info);
        }
        if(main==null){toast("Сначала выбери основной физический выход");return;}
        String source=main.optString("key");
        AlertDialog.Builder dialog=new AlertDialog.Builder(this).setTitle("Multi Audio\n"+main.optString("label")+"  ·  "+unit(state.optInt("volume",-1),"%"))
            .setNegativeButton("Закрыть",null);
        if(names.isEmpty())dialog.setMessage("Подключи ещё одни наушники или колонки.");
        else dialog.setItems(names.toArray(new String[0]),(d,n)->copyOptions(source,targets.get(n)));
        if(state.optInt("multi")>0)dialog.setNeutralButton("Остановить все",(d,n)->poll("multi=stop"));
        dialog.show();
    }
    SeekBar copySlider(LinearLayout box,String title,String unit,int value,int max,int step){
        TextView caption=label(box,title+"   "+value+unit,15,INK,12);
        SeekBar slider=add(box,new SeekBar(this),48,0);slider.setContentDescription(title);
        slider.setMax(max/step);slider.setProgress(value/step);
        slider.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(SeekBar s,int v,boolean user){caption.setText(title+"   "+v*step+unit);}
            public void onStartTrackingTouch(SeekBar s){}
            public void onStopTrackingTouch(SeekBar s){}
        });
        return slider;
    }
    void copyOptions(String source,JSONObject row){
        boolean copy=row.optBoolean("copy");
        String prefix="multi="+source+":"+row.optString("key")+":";
        LinearLayout box=new LinearLayout(this);box.setOrientation(LinearLayout.VERTICAL);
        box.setBackgroundColor(CARD);pad(box,20,13);
        boolean windows=state.optBoolean("endpointLevels");
        int start=row.optInt("initial",-1);
        if(windows){
            String hint=copy?"Громкость этой пары меняется в разделе «Звук».":
                start<0?"Оба выхода начнут с меньшей громкости Windows.":
                (state.optInt("multi")==0?"Оба выхода Windows начнут с ":"Новый выход Windows начнёт с ")+start+"%.";
            label(box,hint,15,!copy&&start>60?WARN:GREEN,8);
            if(!copy)label(box,"Затем регулируй каждую пару отдельно в разделе «Звук».",13,MUTED,6);
        }
        SeekBar gain=windows?null:copySlider(box,"Громкость копии","%",row.optInt("gain",35),100,1);
        SeekBar delay=copySlider(box,"Доп. задержка"," мс",row.optInt("delay"),400,10);
        label(box,"Если этот выход звучит раньше основного, добавь задержку. Смена основного выхода отключит копии.",13,MUTED,8);
        AlertDialog.Builder dialog=new AlertDialog.Builder(this).setTitle(row.optString("label")).setView(box)
            .setNegativeButton("Отмена",null)
            .setPositiveButton(copy?"Сохранить":"Добавить",(d,n)->poll(prefix+(windows?(copy?"delay":"join"):Integer.toString(gain.getProgress()))+":"+delay.getProgress()*10));
        if(copy)dialog.setNeutralButton("Убрать",(d,n)->poll(prefix+"-1:0"));
        dialog.show();
    }
    void chooseDevice(){
        JSONArray choices=state==null?null:state.optJSONArray("outputs");
        if(choices==null||choices.length()==0){toast("Нет доступных выходов");return;}
        String[] names=new String[choices.length()];int active=-1;
        for(int i=0;i<names.length;i++){
            JSONObject a=choices.optJSONObject(i);names[i]=a.optString("label");
            if(a.optBoolean("active"))active=i;
        }
        new AlertDialog.Builder(this).setTitle("Куда вывести звук")
            .setSingleChoiceItems(names,active,(dialog,n)->{dialog.dismiss();poll("device="+choices.optJSONObject(n).optString("key"));})
            .setNegativeButton("Отмена",null).show();
    }
    SeekBar slider(LinearLayout l,String action,String name){
        SeekBar s=add(l,new SeekBar(this),46,4);s.setMax(100);
        s.setContentDescription(name);s.setProgressTintList(ColorStateList.valueOf(GREEN));
        s.setThumbTintList(ColorStateList.valueOf(GREEN));
        s.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onStartTrackingTouch(SeekBar s){}
            public void onProgressChanged(SeekBar s,int value,boolean user){
                if(user&&s==sound)volume.setText(value+" %");
                if(user&&s==light)brightness.setText(Math.max(1,value)+" %");
            }
            public void onStopTrackingTouch(SeekBar s){
                poll(action+"="+Math.max(s==light?1:0,s.getProgress()));
            }
        });
        return s;
    }
    String unit(int v,String unit){return v<0?"—":v+unit;}
    String rate(double n){return n<0?"—":String.format(Locale.getDefault(),n<10?"%.2f":"%.1f",n);}
    String clock(int seconds){return String.format(Locale.US,"%d:%02d",seconds/60,seconds%60);}
    void showState(){
        badge.setText(online?(away?(viaMini?"●  Мини 2":"●  Интернет"):"●  Дома"):state!=null?"●  Нет связи":"●  Поиск ПК");
        badge.setTextColor(online?GREEN:MUTED);
        hub.paint();
        if(tab==3||tab==4){body.setAlpha(1);return;}
        if(tab==2){
            updates.render();
            body.setAlpha(1f);
            boolean usable=pass!=null&&pass.valid();
            String info;
            if(usable){
                String end=new java.text.SimpleDateFormat("dd.MM, HH:mm",Locale.getDefault()).format(new java.util.Date(pass.until*1000));
                info="Автопродление · до "+end+" · "+(forceAway?"выбран интернет":"автовыбор сети");
            }else if(!online)info="Для получения ключа открой приложение в домашней сети. Сейчас доступен вход в браузере.";
            else if(state==null||state.optString("remote","").isEmpty())info="Включи туннель на компьютере.";
            else if(!state.optBoolean("mobile"))info="На ПК включи «Доступ из APK вне дома» в разделе «Сеть» и перезапусти пульт.";
            else if(!state.optBoolean("pendingKey",true))info="Не удалось обновить ключ. Проверь вход в Dev Tunnels на ПК.";
            else info="Получаю ключ у компьютера…";
            if(canMini())info="Мини 2  ·  привязана\n"+(usable?"Dev Tunnels  ·  "+info:"Доступ через Мини 2 не зависит от суточного ключа.");
            ticketText.setText(info);
            modeButton.setText(forceAway?"Вернуть автовыбор сети":"Проверить через интернет");
            enable(modeButton,usable||canMini()||forceAway);return;
        }
        body.setAlpha(online?1f:.68f);
        JSONObject s=state;
        if(tab==1)for(View v:new View[]{play,prev,next,sound,light,position,mute,output,multi})enable(v,online);
        if(s==null)return;
        if(tab==0){
            long seconds=s.optLong("uptime");
            uptime.setText(online?"В работе  "+seconds/3600+" ч "+seconds/60%60+" мин":"Последние данные  ·  ПК недоступен");
            cpu.setText(unit(s.optInt("cpu",-1)," %"));gpu.setText(unit(s.optInt("gpu",-1)," %"));
            ct.setText(unit(s.optInt("ct",-1)," °C"));gt.setText(unit(s.optInt("gt",-1)," °C"));
            cn.setText(s.optString("cn","CPU"));gn.setText(s.optString("gn","GPU"));
            mem.setText(s.optString("used")+" / "+s.optString("total")+" ГиБ     "+s.optInt("ram")+" %");
            memory.setProgress(s.optInt("ram"),true);
            down.setText("↓  "+rate(s.optDouble("down",-1)));up.setText("↑  "+rate(s.optDouble("up",-1)));
            plot.invalidate();
        }else{
            String name=s.optString("title","");
            track.setText(name.isEmpty()||"null".equals(name)?"Нет воспроизведения":name);
            artist.setText(s.optString("artist",""));
            String pic=s.optString("cover","");
            if(!pic.equals(cover)){
                cover=pic;art.setImageResource(R.drawable.icon);
                if(!pic.isEmpty())try{
                    byte[] data=android.util.Base64.decode(pic,0);
                    Bitmap bmp=BitmapFactory.decodeByteArray(data,0,data.length);
                    if(bmp!=null)art.setImageBitmap(bmp);
                }catch(IllegalArgumentException ignored){}
            }
            play.setText(s.optBoolean("playing")?"Пауза":"Пуск");
            enable(play,online&&s.optBoolean("play"));enable(prev,online&&s.optBoolean("prev"));enable(next,online&&s.optBoolean("next"));
            int len=s.optInt("length"),pos=s.optInt("pos"),v=s.optInt("volume",-1),b=s.optInt("light",-1);
            position.setVisibility(len>0?View.VISIBLE:View.GONE);
            elapsed.setText(len>0?clock(pos)+"   /   "+clock(len):"");
            if(len>0&&!position.isPressed())position.setProgress((int)(pos*100L/len));
            enable(position,online&&s.optBoolean("seek"));
            if(!sound.isPressed()){sound.setProgress(Math.max(0,v));volume.setText(unit(v," %"));}
            renderOutputLevels(s);
            mute.setText(s.optBoolean("muted")?"Включить звук":s.optInt("multi")>0?"Выключить звук на всех":"Выключить звук");
            enable(mute,online&&v>=0);enable(sound,online&&v>=0);
            multi.setVisibility(s.has("multi")?View.VISIBLE:View.GONE);
            multi.setText(s.optInt("multi")==0?"Multi Audio   ·   Добавить выход":"Multi Audio   ·   Копий  "+s.optInt("multi"));
            output.setText("Выход   ·   "+s.optString("device","Выбрать"));
            if(!light.isPressed()){
                light.setProgress(Math.max(0,b));brightness.setText(b<0?"Недоступна":unit(b," %"));
            }
            enable(light,online&&b>=0&&!s.optBoolean("pending"));
        }
    }
    private static final class Snapshot {
        JSONObject data; Pc.Pass route,updated;boolean erase;
    }
    private Snapshot readStatus(Pc host,String token,Pc.Pass saved,boolean preferRemote,boolean force)throws Exception{
        Pc.Pass relay=host.mini;
        boolean first=relay!=null&&relay.valid()&&(force||preferRemote&&viaMini);
        if(first){
            try{return relayStatus(host,token,relay);}
            catch(Exception e){if(force&&(saved==null||!saved.valid()))throw e;}
        }
        try{
            Snapshot snap=standardStatus(host,token,saved,preferRemote,force);
            if(snap.route==null)vault.syncRelay(host,token);
            return snap;
        }catch(Exception e){
            if(first||relay==null||!relay.valid()||e instanceof Pc.Refused&&!((Pc.Refused)e).remote&&((Pc.Refused)e).status==401)throw e;
            return relayStatus(host,token,relay);
        }
    }
    private Snapshot relayStatus(Pc host,String token,Pc.Pass relay)throws Exception{
        Snapshot snap=new Snapshot();
        snap.data=new JSONObject(host.via(relay,"status",token,"v2"));snap.data.remove("grant");snap.route=relay;
        return snap;
    }
    private Snapshot standardStatus(Pc host,String token,Pc.Pass saved,boolean preferRemote,boolean force)throws Exception{
        Snapshot snap=new Snapshot();
        if(saved==null||saved.until<=System.currentTimeMillis()/1000+43200){
            Pc.Pass cached=vault.readPass(host);
            if(cached!=null&&(saved==null||cached.until>saved.until)){saved=cached;snap.updated=cached;}
        }
        boolean valid=saved!=null&&saved.valid();
        String request=valid&&saved.until-System.currentTimeMillis()/1000>43200?"v2":"v2grant";
        Pc.Pass channel=valid&&preferRemote?saved:null;
        try{
            snap.data=new JSONObject(host.via(channel,"status",token,request));
        }catch(Exception first){
            if(!valid||force||channel==null&&first instanceof Pc.Refused&&((Pc.Refused)first).status==401)throw first;
            channel=channel==null?saved:null;
            snap.data=new JSONObject(host.via(channel,"status",token,request));
        }
        snap.route=channel;
        String link=snap.data.optString("remote","");
        String grant=snap.data.optString("grant","");
        snap.data.remove("grant");
        if(Pc.remote(link)&&(!snap.data.optBoolean("mobile")||saved!=null&&!saved.url.equals(link)))snap.erase=true;
        if(!grant.isEmpty()&&Pc.remote(link)&&(!snap.erase||channel==null)){
            Pc.Pass updated=new Pc.Pass(link,grant,snap.data.optLong("expires"));
            if(updated.valid()){
                vault.storePass(host,updated);
                snap.updated=updated;snap.erase=false;
            }
        }
        return snap;
    }
    void poll(String command){
        if(!visible||pc==null||busy&&command==null)return;
        if(command!=null&&!online)return;
        ui.removeCallbacks(again);
        busy=true;
        Pc target=pc;String token=key;
        Pc.Pass saved=pass,current=current();
        boolean hadMini=canMini();
        boolean force=forceAway&&(hadMini||pass!=null&&pass.valid()),prefer=force||away&&SystemClock.elapsedRealtime()<retryHome;
        int generation=revision;
        worker.execute(()->{
            try{
                if(command!=null){
                    try{target.via(current,"command",token,command);}
                    catch(Pc.Refused e){
                        if(e.status==401)throw e;
                        post(()->toast(e.status==429?"Повтори через секунду":"Команда недоступна"));
                    }
                    Thread.sleep(240);
                }
                Snapshot snapshot=readStatus(target,token,saved,prefer,force);
                JSONObject result=snapshot.data;
                post(()->{
                    if(revision!=generation)return;
                    boolean wasAway=away;
                    away=snapshot.route!=null;
                    viaMini=away&&snapshot.route.relay!=null;
                    if(away&&(!wasAway||!prefer))retryHome=SystemClock.elapsedRealtime()+90000;
                    if(snapshot.erase){vault.clearPass();pass=null;forceAway=false;}
                    if(snapshot.updated!=null)pass=snapshot.updated;
                    if(!canMini()&&(pass==null||!pass.valid()))forceAway=false;
                    String url=result.optString("remote","");
                    if(Pc.remote(url)&&!url.equals(remote)){
                        remote=url;vault.prefs.edit().putString("remote",remote).apply();
                    }
                    boolean redraw=!online||hadMini!=canMini();
                    online=true;busy=false;state=result;
                    updates.receive(result);
                    hub.feed(result);
                    if(redraw)page(tab);else showState();
                    schedule();
                });
            }catch(Exception e){
                post(()->{
                    if(revision!=generation)return;
                    busy=false;
                    boolean was=online;online=false;
                    if(e instanceof Pc.Refused&&!((Pc.Refused)e).remote&&((Pc.Refused)e).status==401){
                        revision++;pc=null;state=null;key="";pass=null;vault.clearPass();vault.clearRelay();away=forceAway=viaMini=false;retryHome=0;
                        Renewal.schedule(this,false);hub.forget();vault.prefs.edit().remove("value").remove("iv").apply();
                        body.setAlpha(1);connectView(target.ip);fail("Срок доступа истёк или доступ отозван. Введи новый код.");
                        return;
                    }
                    if(was)page(tab);else showState();
                    if(!canMini()&&(pass==null||!pass.valid())){forceAway=false;if(tab==2)showState();}
                    if(force)badge.setText("●  Нет туннеля");else badge.setText(e instanceof SSLException?"●  Проверь сертификат":"●  ПК недоступен");
                    if(command!=null)toast("Нет подтверждения от ПК");
                    schedule();
                });
            }
        });
    }
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] results){
        super.onRequestPermissionsResult(request,permissions,results);
        if(request==79&&results.length>0&&results[0]==0&&pc!=null)hub.enableWakeAlert();
    }
    void schedule(){
        ui.removeCallbacks(again);
        if(visible)ui.postDelayed(again,online?(away?2600:1500):5000);
    }
    final class Plot extends View {
        final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
        Plot(){super(Main.this);setContentDescription("Загрузка процессора и видеокарты за минуту");}
        @Override protected void onDraw(Canvas c){
            float w=getWidth(),h=getHeight()-dp(6);
            paint.setShader(null);paint.setStyle(Paint.Style.STROKE);paint.setStrokeWidth(dp(1));paint.setColor(0x18ffffff);
            for(int i=0;i<5;i++)c.drawLine(0,dp(3)+h*i/4,w,dp(3)+h*i/4,paint);
            JSONArray samples=state==null?null:state.optJSONArray("samples");
            if(samples==null||samples.length()==0)return;
            long last=samples.optJSONArray(samples.length()-1).optLong(0);
            for(int j=1;j<=2;j++){
                int color=j==1?GREEN:VIOLET;
                Path line=new Path();float x=0,y=0;boolean first=true;
                for(int i=0;i<samples.length();i++){
                    JSONArray point=samples.optJSONArray(i);
                    int n=point.optInt(j,-1);if(n<0){first=true;continue;}
                    x=w*(1-(last-point.optLong(0))/60f)-dp(3);y=dp(3)+h*(1-Math.min(n,100)/100f);
                    if(first)line.moveTo(x,y);else line.lineTo(x,y);
                    first=false;
                }
                paint.setColor(color);paint.setStyle(Paint.Style.STROKE);paint.setStrokeWidth(dp(2));
                paint.setStrokeCap(Paint.Cap.ROUND);paint.setStrokeJoin(Paint.Join.ROUND);c.drawPath(line,paint);
                paint.setStyle(Paint.Style.FILL);if(!first)c.drawCircle(x,y,dp(3),paint);
            }
        }
    }
}
