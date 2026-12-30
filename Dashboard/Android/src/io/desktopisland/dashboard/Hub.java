package io.desktopisland.dashboard;

import android.app.*;
import android.content.*;
import android.os.*;
import android.graphics.*;
import android.hardware.biometrics.*;
import android.net.Uri;
import android.view.*;
import android.widget.*;
import android.util.Base64;
import org.json.*;
import java.util.*;
import java.net.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import static io.desktopisland.dashboard.Main.*;

final class Hub {
    final Main a;
    final SharedPreferences prefs;
    final Desk desk;
    JSONObject p=new JSONObject();
    Runnable pending;
    CancellationSignal auth;
    boolean applying,awaitingPower;
    long waiting;
    int confirmRev;
    long checked,lastWidget;
    final Map<String,TextView> fields=new HashMap<>();
    final Map<String,String> labels=new LinkedHashMap<>();
    final List<String> notices=new ArrayList<>();
    final Map<String,Boolean> events=new HashMap<>();
    final String[] cards={"pc","vpn","battery","scene","network","alerts"};
    final String[] captions={"Состояние ПК","Happ","Устройства","Быстрые действия","Интернет","События"};
    Hub(Main main){
        a=main;desk=new Desk(this);
        prefs=a.getSharedPreferences("hub",0);
        labels.put("display","Погасить мониторы");labels.put("lock","Заблокировать Windows");
        labels.put("night","Ночной режим вкл./выкл.");labels.put("mute","Звук вкл./выкл.");
        labels.put("vpn=on","Подключить Happ");labels.put("vpn=off","Отключить Happ");
        labels.put("mic","Микрофон вкл./выкл.");labels.put("volume=15","Громкость 15%");
        labels.put("volume=40","Громкость 40%");labels.put("brightness=20","Яркость 20%");
        labels.put("brightness=70","Яркость 70%");labels.put("pause=30","Пауза через 30 минут");
        labels.put("launch=Steam","Открыть Steam");labels.put("launch=CS2","Открыть CS2");
        labels.put("launch=Happ","Открыть Happ");labels.put("launch=Opera","Открыть Opera");
        labels.put("timer=sleep:45","Сон через 45 минут");
    }
    Runnable expireWake;void resetViews(){if(expireWake!=null)a.ui.removeCallbacks(expireWake);expireWake=null;fields.clear();}
    void forget(){prefs.edit().remove("mac").remove("broadcast").remove("wan").remove("wakePort").remove("wakeEnd").remove("ddns").remove("wakeId").remove("wakeWatch").remove("lastBoot").remove("wakeNotify").apply();WakeWatch.schedule(a);Glance.update(a,null);lastWidget=0;}
    void clear(){resetViews();p=new JSONObject();notices.clear();events.clear();pending=null;applying=false;awaitingPower=false;waiting=0;desk.close();}
    void destroy(){resetViews();if(auth!=null)auth.cancel();desk.close();}
    void result(int request,int result,Intent data){
        if(request==67){
            Runnable r=pending;pending=null;
            if(result==Activity.RESULT_OK&&r!=null&&a.revision==confirmRev)r.run();
        }else desk.result(request,result,data);
    }
    boolean connected(){
        if(!a.online||a.pc==null){a.toast("Нет соединения с ПК");return false;}
        if(p.optInt("api")!=2){a.toast("Нужен Desktop Island 5.1 на ПК");return false;}
        return true;
    }
    void verify(String title,Runnable action){
        if(!connected())return;
        KeyguardManager km=(KeyguardManager)a.getSystemService(Context.KEYGUARD_SERVICE);
        if(!km.isDeviceSecure()){a.toast("Сначала настрой блокировку телефона");return;}
        int rev=a.revision;
        if(Build.VERSION.SDK_INT>=30){
            if(auth!=null)auth.cancel();
            auth=new CancellationSignal();
            new BiometricPrompt.Builder(a).setTitle(title).setSubtitle("Подтверди действие на телефоне")
              .setAllowedAuthenticators(BiometricManager.Authenticators.BIOMETRIC_STRONG|BiometricManager.Authenticators.DEVICE_CREDENTIAL)
              .build().authenticate(auth,a.getMainExecutor(),new BiometricPrompt.AuthenticationCallback(){
                @Override public void onAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result){
                    if(rev==a.revision&&!a.isDestroyed())action.run();
                }
                @Override public void onAuthenticationError(int code,CharSequence reason){if(!a.isDestroyed())a.toast(reason.toString());}
              });
        }else{
            Intent i=km.createConfirmDeviceCredentialIntent(title,"Подтверди действие на телефоне");
            if(i!=null){pending=action;confirmRev=rev;a.startActivityForResult(i,67);}
        }
    }
    void confirm(String title,String message,String command){
        if(!connected())return;
        new AlertDialog.Builder(a).setTitle(title).setMessage(message).setNegativeButton("Отмена",null)
           .setPositiveButton("Продолжить",(d,k)->verify(title,()->execute(command))).show();
    }
    void secure(String title,String action){verify(title,()->execute(action));}
    void execute(String command){
        if(!connected()||applying){if(applying)a.toast("Дождись завершения команды");return;}
        int rev=a.revision;Pc pc=a.pc;String token=a.key;Pc.Pass route=a.current();
        String[] sequence=command.split(";");
        applying=true;
        boolean powerChange=command.equals("off")||command.equals("stop")||command.equals("restart")||command.startsWith("timer=");
        if(powerChange)paintPower();
        a.worker.execute(()->{
            int done=0;
            try{
                for(String op:sequence){
                    if(done>0)Thread.sleep(450);
                    if(Thread.interrupted()||rev!=a.revision)throw new IOException();
                    String body=new String(pc.action(route,token,op),StandardCharsets.UTF_8);
                    String nonce=new JSONObject(body).optString("challenge","");
                    if(!nonce.isEmpty()){
                        if(!nonce.matches("[A-F0-9]{32}"))throw new IOException();
                        pc.action(route,token,"accept="+nonce);
                    }
                    done++;
                }
                a.post(()->{if(rev==a.revision){
                    applying=false;
                    if(powerChange)awaitingPower=true;
                    a.toast(command.startsWith("vpn=")?"Запрос отправлен. Проверь статус Happ":
                      command.equals("desk")?(p.optBoolean("trustedDesk")?"Открываю управление":"Подтверди запрос в окне на ПК"):command.equals("off")?"Выключение через 30 с. Отмена в «Обзоре» или «Пульте»":
                      command.equals("restart")?"Перезагрузка через 30 с. Отмена на вкладке «Пульт»":
                      command.equals("stop")?"Таймер питания отменён":"Запрос принят");
                    if(command.equals("desk"))waiting=SystemClock.elapsedRealtime()+46000;
                    a.poll(null);
                }});
            }catch(Exception e){
                int completed=done;
                a.post(()->{if(rev==a.revision){
                    applying=false;
                    if(powerChange)awaitingPower=true;
                    a.toast((completed>0?"Выполнено "+completed+" из "+sequence.length+". ":"")+
                         (e instanceof Pc.Refused?"Команда недоступна на ПК":"Нет подтверждения от ПК"));
                    a.poll(null);
                }});
            }
        });
    }
    JSONObject obj(String key){JSONObject x=p.optJSONObject(key);return x==null?new JSONObject():x;}
    JSONArray arr(String key){JSONArray x=p.optJSONArray(key);return x==null?new JSONArray():x;}
    String val(JSONObject x,String key,String unit){return x.isNull(key)||x.optDouble(key,-1)<0?"—":x.optString(key)+unit;}
    String show(String key,String unit){return val(p,key,unit);}
    LinearLayout block(String caption){
        LinearLayout c=a.panel(a.body,12);a.title(c,caption);return c;
    }
    TextView line(LinearLayout c,String key,int size,int color){
        TextView t=a.label(c,"—",size,color,9);fields.put(key,t);return t;
    }
    void put(String key,String text){
        TextView t=fields.get(key);
        if(t!=null&&!text.contentEquals(t.getText()))t.setText(text);
    }
    void pair(LinearLayout c,String text,Runnable left,String other,Runnable right){
        LinearLayout r=a.group(c,true,10);a.button(r,text,false,0,left);a.button(r,other,false,7,right);
    }
    void choices(String title,List<String> items,java.util.function.IntConsumer click){
        if(items.isEmpty()){a.toast("Список пока пуст");return;}
        new AlertDialog.Builder(a).setTitle(title).setItems(items.toArray(new String[0]),(d,n)->click.accept(n))
            .setNegativeButton("Отмена",null).show();
    }
    void info(String title,String content){
        new AlertDialog.Builder(a).setTitle(title).setMessage(content.isEmpty()?"Пока нет данных":content).setPositiveButton("Закрыть",null).show();
    }
    List<String> order(){
        List<String> ret=new ArrayList<>();
        for(String k:prefs.getString("order",String.join(",",cards)).split(","))if(Arrays.asList(cards).contains(k)&&!ret.contains(k))ret.add(k);
        return ret;
    }
    void home(){
        powerButton();
        for(String card:order()){
            LinearLayout c;
            switch(card){
             case "pc":
              c=block("СЕЙЧАС");line(c,"pc",21,GREEN);line(c,"mem",14,MUTED);line(c,"warning",14,WARN);
              pair(c,"Система",()->a.page(0),"Пульт",()->a.page(1));break;
             case "vpn":
              c=block("HAPP   /   WINDOWS");line(c,"vpn",18,INK);line(c,"server",14,MUTED);
              pair(c,"Подключить",()->vpn(true),"Отключить",()->vpn(false));
              a.button(c,"Серверы и проверка сети",false,9,this::vpnPanel);break;
             case "battery":
              c=block("УСТРОЙСТВА");line(c,"battery",15,INK);a.button(c,"Прогноз и история",false,12,this::history);break;
             case "scene":
              c=block("БЫСТРЫЕ ДЕЙСТВИЯ");pair(c,"Экран выкл.",()->execute("display"),"Блокировка",()->secure("Заблокировать ПК","lock"));
              pair(c,"Ночной режим",()->execute("night"),"Программы",this::apps);break;
             case "network":
              c=block("ИНТЕРНЕТ");line(c,"net",18,VIOLET);line(c,"delay",14,MUTED);line(c,"checks",13,INK);
              pair(c,"Проверить сайты",this::sites,"Внешний IP",this::externalIP);break;
             case "alerts":c=block("СОБЫТИЯ");line(c,"alerts",14,INK);break;
            }
        }
        a.button(a.body,"Настроить обзор",false,16,this::editor);
        wakeButton(a.body);
    }
    void vpn(boolean on){
        confirm(on?"Подключить Happ?":"Отключить Happ?","При изменении VPN связь с ПК может временно пропасть. Статус обновится после проверки подключения.",on?"vpn=on":"vpn=off");
    }
    void sites(){
        new AlertDialog.Builder(a).setTitle("Проверить доступность?").setMessage("ПК отправит HTTPS-запросы к GitHub, Steam и Microsoft. Это проверка подключения с ПК.")
          .setPositiveButton("Проверить",(d,n)->execute("sites")).setNegativeButton("Отмена",null).show();
    }
    void externalIP(){confirm("Узнать внешний IP?","ПК обратится к api.ipify.org. Сервис увидит внешний адрес этого запроса.","ip");}
    void vpnPanel(){
        boolean auto=obj("vpn").optBoolean("automatic");
        choices("Happ на ПК",Arrays.asList("Открыть Happ на ПК","Выбрать сервер через экран ПК","Проверить доступ к сайтам",
            auto?"Выключить восстановление":"Повторить подключение при обрыве"),i->{
             if(i==0)secure("Открыть Happ","launch=Happ");
             if(i==1)desk.open();
             if(i==2)sites();
             if(i==3)confirm("Восстановление VPN",auto?"Отключить автоматическую попытку?":"Один повтор после потери подтверждённого соединения. Также сработает при ручном отключении на ПК.","auto="+(auto?"off":"on"));
          });
    }
    void history(){
        StringBuilder text=new StringBuilder();
        JSONArray d=arr("devices");
        for(int i=0;i<d.length();i++){
            JSONObject x=d.optJSONObject(i);text.append(x.optString("name")).append("\n").append(x.optString("forecast")).append("\n");
            JSONArray levels=x.optJSONArray("trend");if(levels!=null)for(int k=0;k<levels.length();k++)text.append(levels.optInt(k)).append("%  ");
            text.append("\n\n");
        }
        for(int i=0;i<arr("events").length();i++)text.append(arr("events").optString(i)).append("\n");
        info("Заряд и потери связи",text.toString());
    }
    void editor(){
        List<String> order=order(),lines=new ArrayList<>();
        for(String k:order)lines.add("✓  "+captions[Arrays.asList(cards).indexOf(k)]);
        List<String> keys=new ArrayList<>(order);
        for(int i=0;i<cards.length;i++)if(!order.contains(cards[i])){keys.add(cards[i]);lines.add("+  "+captions[i]);}
        choices("Настроить обзор",lines,n->{
            String key=keys.get(n);
            if(!order.contains(key)){order.add(key);save(order);return;}
            choices(lines.get(n),Arrays.asList("Выше","Ниже","Скрыть"),i->{
                if(i==2&&order.size()>1)order.remove(n);
                if(i==0&&n>0)Collections.swap(order,n,n-1);
                if(i==1&&n<order.size()-1)Collections.swap(order,n,n+1);
                save(order);
            });
        });
    }
    void save(List<String> order){prefs.edit().putString("order",String.join(",",order)).apply();a.page(3);}
    void system(){
        LinearLayout c=block("ИГРЫ   /   PRESENTMON");line(c,"game",17,GREEN);line(c,"low",14,MUTED);
        pair(c,"Замер FPS",()->tasks(true),"Остановить",()->execute("stopgame"));
        a.button(c,"Сравнить сессии",false,9,this::sessions);
        c=block("КОМПОНЕНТЫ");line(c,"hardware",15,INK);line(c,"health",14,MUTED);
        pair(c,"Частоты CPU",this::cores,"Процессы",()->tasks(false));
        c=block("ДИСКИ   /   WINDOWS");line(c,"drives",15,INK);a.button(c,"Здоровье дисков",false,10,this::storage);
        c=block("СЕТЬ");line(c,"delay",14,MUTED);line(c,"checks",13,INK);
    }
    void control(){
        powerButton();
        LinearLayout c=block("УПРАВЛЕНИЕ");line(c,"timer",14,GREEN);
        pair(c,"Таймер выключения",()->timer("off"),"Оставить Гц",()->execute("keep"));
        pair(c,"Питание",this::power,"Программы",this::apps);
        pair(c,"Процессы",()->tasks(false),"Экран и ввод",desk::open);
        pair(c,"Герцовка",this::rates,"Схемы питания",this::plans);
        pair(c,"Погасить экран",()->execute("display"),"Смена сервера",this::vpnPanel);
        c=block("ЗВУК");line(c,"mic",14,MUTED);
        pair(c,"Микшер",this::mix,"Микрофон",()->secure("Переключить микрофон","mic"));
        pair(c,"Таймер паузы",()->timer("pause"),"Ночной режим",()->execute("night"));
    }

    void scenes(){
        LinearLayout c=block("СЦЕНАРИИ");
        a.label(c,"Перед запуском проверь список действий. Они выполняются по порядку.",14,MUTED,8);
        String[] defaults={"volume=40;brightness=70","volume=15;brightness=20;pause=30","display;lock",""};
        String[] names={"За работу","Перед сном","Ухожу","Мой сценарий"};
        for(int i=0;i<4;i++){
            int id=i;
            String name=prefs.getString("name"+i,names[i]),cmd=prefs.getString("scene"+i,defaults[i]);
            c=block(name);
            String summary=describe(cmd);
            a.label(c,summary.isEmpty()?"Выбери действия":summary,14,INK,9);
            pair(c,"Запустить",()->{
                if(summary.isEmpty()){editScene(id,name,cmd);return;}
                for(String op:cmd.split(";"))if(!labels.containsKey(op))return;
                confirm(name,summary,cmd);
            },"Изменить",()->editScene(id,name,cmd));
        }
    }
    String describe(String cmd){
        List<String> list=new ArrayList<>();
        for(String op:cmd.split(";"))if(labels.containsKey(op))list.add(labels.get(op));
        return String.join("\n",list);
    }
    void editScene(int id,String name,String cmd){
        EditText t=new EditText(a);t.setSingleLine();t.setText(name);
        List<String> keys=new ArrayList<>(labels.keySet());
        List<String> selected=new ArrayList<>(Arrays.asList(cmd.split(";")));selected.remove("");
        boolean[] state=new boolean[keys.size()];
        for(int i=0;i<keys.size();i++)state[i]=selected.contains(keys.get(i));
        new AlertDialog.Builder(a).setTitle("Сценарий по порядку выбора").setView(t)
            .setMultiChoiceItems(labels.values().toArray(new String[0]),state,(d,i,on)->{
                if(on)selected.add(keys.get(i));else selected.remove(keys.get(i));
            }).setNegativeButton("Отмена",null).setPositiveButton("Сохранить",(d,n)->{
                String next=t.getText().toString().trim();
                if(next.isEmpty()||next.length()>32||selected.size()>6){a.toast("До 32 знаков в имени и до 6 действий");return;}
                prefs.edit().putString("name"+id,next).putString("scene"+id,String.join(";",selected)).apply();a.page(4);
            }).show();
    }
    void preferences(){
        LinearLayout c=block("МОЙ ПУЛЬТ");
        a.button(c,"Настроить обзор",false,10,this::editor);
        boolean on=prefs.getBoolean("alerts",false);
        a.button(c,on?"Отключить уведомления":"Включить уведомления",false,8,()->{
            if(!on&&Build.VERSION.SDK_INT>=33&&a.checkSelfPermission("android.permission.POST_NOTIFICATIONS")!=0)
                a.requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"},78);
            prefs.edit().putBoolean("alerts",!on).apply();a.page(2);
        });
        a.label(c,"Температура, заряд и связь с ПК проверяются при открытом пульте. Виджет показывает время последнего замера.",13,MUTED,9);
        wakeButton(c);wakeOptions(c);
    }
    void wakeOptions(LinearLayout c){
        boolean notify=prefs.getBoolean("wakeNotify",false)&&WakeWatch.allowed(a);
        a.button(c,notify?"Готовность ПК  ·  уведомления вкл.":"Уведомить о готовности ПК",false,10,()->{
            if(notify){prefs.edit().putBoolean("wakeNotify",false).remove("wakeWatch").apply();WakeWatch.schedule(a);a.page(2);return;}
            if(Build.VERSION.SDK_INT>=33&&a.checkSelfPermission("android.permission.POST_NOTIFICATIONS")!=0){
                a.requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"},79);return;
            }
            enableWakeAlert();
        });
        a.label(c,"После пробуждения пульт ждёт ответа до 5 минут. Другие включения проверяются примерно раз в 30 минут. Android может отложить проверку.",13,MUTED,8);
        String dns=prefs.getString("ddns","");
        a.button(c,dns.isEmpty()?"Настроить DDNS":"DDNS  ·  "+dns,false,9,()->{
            EditText name=new EditText(a);name.setSingleLine(true);name.setHint("home.example.org");name.setText(dns);
            name.setInputType(android.text.InputType.TYPE_CLASS_TEXT|android.text.InputType.TYPE_TEXT_VARIATION_URI);
            AlertDialog.Builder builder=new AlertDialog.Builder(a).setTitle("Адрес домашнего роутера")
             .setMessage("Сначала настрой DDNS на роутере. По домашнему Wi-Fi укажи только имя хоста, без пароля и порта. Пульт проверит его по внешнему IPv4 роутера.")
             .setView(name).setNegativeButton("Отмена",null)
             .setPositiveButton("Проверить",(d,n)->verifyDNS(name.getText().toString()));
            if(!dns.isEmpty())builder.setNeutralButton("Убрать",(d,n)->{
                prefs.edit().remove("ddns").apply();a.page(2);a.poll(null);
            });
            builder.show();
        });
    }
    void enableWakeAlert(){
        if(!WakeWatch.allowed(a)){a.toast("Разреши уведомления PC Dashboard в Android");return;}
        prefs.edit().putBoolean("wakeNotify",true).apply();WakeWatch.schedule(a);if(a.tab==2)a.page(2);
    }
    void verifyDNS(String raw){
        JSONObject info=obj("net").optJSONObject("wake");
        if(a.away||!a.online||info==null){a.toast("Подключись к ПК по домашнему Wi-Fi с активным пробросом");return;}
        int rev=a.revision;
        a.worker.execute(()->{
            try{
                String host=WakePacket.domain(raw);
                String actual=WakePacket.remote(host,"",info.optInt("port"),info.optLong("until"),System.currentTimeMillis()/1000).getHostAddress();
                if(!actual.equals(info.optString("ip")))throw new IllegalArgumentException();
                a.post(()->{if(rev==a.revision&&a.online&&!a.away&&actual.equals(prefs.getString("wan",""))){
                    prefs.edit().putString("ddns",host).apply();a.toast("Адрес подтверждён");if(a.tab==2)a.page(2);
                }});
            }catch(Exception e){a.post(()->a.toast("Нужен один публичный IPv4, совпадающий с адресом роутера"));}
        });
    }
    void sendWake(boolean outside){
        String mac=prefs.getString("mac",""),ip=prefs.getString(outside?"wan":"broadcast","");
        String dns=outside?prefs.getString("ddns",""):"";
        int port=outside?prefs.getInt("wakePort",0):9;
        long end=outside?prefs.getLong("wakeEnd",0):0;
        if(outside&&(end<=System.currentTimeMillis()/1000||port<49152)){
            a.toast("Срок истёк. Продли на ПК и открой пульт по домашнему Wi-Fi");return;
        }
        int rev=a.revision;
        a.worker.execute(()->{
            try(DatagramSocket socket=new DatagramSocket()){
                InetAddress dest=outside?WakePacket.remote(dns,ip,port,end,System.currentTimeMillis()/1000):WakePacket.target(ip,port,end,System.currentTimeMillis()/1000);
                if(a.revision!=rev)return;
                byte[] data=WakePacket.build(mac);
                socket.setBroadcast(!outside);
                for(int i=0;i<(outside?3:1);i++){
                    if(i>0)Thread.sleep(450);
                    if(a.revision!=rev||(outside&&System.currentTimeMillis()/1000>=end))return;
                    socket.send(new DatagramPacket(data,data.length,dest,port));
                }
                a.post(()->{if(rev==a.revision){
                    WakeWatch.arm(a,outside);
                    a.toast("Запрос отправлен. Дождись связи с ПК");
                    a.ui.postDelayed(()->{if(rev==a.revision&&a.visible)a.poll(null);},5000);
                }});
            }catch(Exception e){a.post(()->a.toast(outside?"Проверь DDNS, интернет и срок проброса":"Проверь домашнюю сеть"));}
        });
    }
    boolean checkingMini;
    String miniResult="";
    void miniRequest(boolean wake,boolean local,TextView feedback){
        if(!a.canMini())return;
        if(checkingMini){a.toast("Уже проверяю Мини 2");return;}
        final int revision=a.revision;
        final Pc target=a.pc;final MiniLink link=target.mini.relay;
        final String session=a.key;
        final boolean verifyPc=a.online&&!wake;
        checkingMini=true;
        feedback.setText(wake?"Передаю команду Мини 2…":"Проверяю защищённое соединение…");
        new Thread(()->{
            boolean ok=false,ack=false;
            try{
                if(revision!=a.revision||Thread.currentThread().isInterrupted())return;
                if(wake)link.wake();else link.ping(local);
                ack=true;
                if(verifyPc){
                    byte[] data=link.request(target,"status",session,"wakecheck",32768,local);
                    if(!new JSONObject(new String(data,java.nio.charset.StandardCharsets.UTF_8)).optBoolean("ready"))throw new java.io.IOException();
                }
                ok=true;
            }catch(Exception ignored){}
            final boolean complete=ok,answered=ack;
            a.post(()->{
                checkingMini=false;
                if(a.revision!=revision||a.pc!=target)return;
                String route=local?"по Wi-Fi":"через интернет";
                miniResult=complete?(wake?"Мини 2 передала пакет. Жду ответа ПК…":
                    (verifyPc?"Мини 2 и ПК доступны ":"Мини 2 доступна ")+route):
                    answered?"Мини 2 отвечает. ПК пока не подтвердил связь.":
                    local?"Нет ответа от Мини 2. Проверь питание и домашнюю сеть.":
                    "Нет подтверждения от Мини 2. Проверь на мобильном интернете без Wi-Fi.";
                feedback.setText(miniResult);a.toast(miniResult);
                if(wake&&complete){WakeWatch.arm(a,true);a.ui.postDelayed(()->{
                    if(a.visible&&revision==a.revision)a.poll(null);
                },4500);}
            });
        },"Mini check").start();
    }
    void wakeButton(LinearLayout c){
        if(a.canMini()){
            if(a.online&&miniResult.startsWith("Мини 2 передала"))miniResult="ПК на связи";
            TextView detail=a.label(c,miniResult.isEmpty()?"Мини 2 привязана  ·  запуск вне дома":miniResult,14,GREEN,14);
            a.button(c,"Разбудить через Мини 2",true,8,()->{
                new AlertDialog.Builder(a).setTitle("Включить ПК через Мини 2?")
                 .setMessage("Колонка отправит пакет внутри дома. Подтверждение включения появится после запуска Dashboard.")
                 .setPositiveButton("Разбудить",(d,n)->miniRequest(true,false,detail)).setNegativeButton("Отмена",null).show();
            });
            if(a.tab==2){
                pair(c,"Проверить дома",()->miniRequest(false,true,detail),"Из интернета",()->miniRequest(false,false,detail));
                a.label(c,"Для второй проверки отключи Wi-Fi на телефоне. Обе проверки проходят без пробуждения ПК.",13,MUTED,7);
            }
        }
        if(prefs.getString("mac","").isEmpty())return;
        a.button(c,"Разбудить ПК  ·  дома",false,10,()->sendWake(false));
        if(a.canMini()&&a.tab!=2)return;
        long end=prefs.getLong("wakeEnd",0);
        if(end<=System.currentTimeMillis()/1000){
            if(a.canMini())return;
            String reason=obj("net").optString("wakeStatus","");
            a.label(c,(!reason.isEmpty()?reason+"\n":"")+"Для пробуждения через интернет продли доступ на ПК и открой пульт по домашнему Wi-Fi.",13,MUTED,8);
            return;
        }
        String clock=new java.text.SimpleDateFormat("dd.MM в HH:mm",Locale.getDefault()).format(new Date(end*1000L));
        TextView remoteWake=a.button(c,a.canMini()?"Резерв  ·  прямой пакет":"Разбудить ПК  ·  через интернет",!a.canMini(),8,()->{
            if(prefs.getLong("wakeEnd",0)!=end||end<=System.currentTimeMillis()/1000){
                a.toast("Срок проброса истёк");return;
            }
            new AlertDialog.Builder(a).setTitle("Разбудить через интернет?")
             .setMessage("Отключи Wi-Fi на телефоне. Пульт отправит три пакета с MAC-адресом ПК. Они не требуют входа в Windows. Проверь, вернулся ли ПК в сеть.")
             .setPositiveButton("Отправить",(d,n)->sendWake(true)).setNegativeButton("Отмена",null).show();
        });
        TextView valid=a.label(c,"",14,GREEN,7);
        expireWake=new Runnable(){
            public void run(){
                if(this!=expireWake)return;
                long now=System.currentTimeMillis()/1000;
                if(prefs.getLong("wakeEnd",0)!=end){if(a.visible&&(a.tab==2||a.tab==3)){a.page(a.tab);return;}}
                if(end<=now){
                    remoteWake.setEnabled(false);remoteWake.setAlpha(.5f);valid.setTextColor(MUTED);
                    valid.setText("Последний подтверждённый срок истёк. Обнови связь с включённым ПК.");return;
                }
                valid.setText((a.canMini()?"Только резерв  ·  ":"Осталось  ")+WakePacket.remaining(end,now)+"   ·   до "+clock);
                a.ui.postDelayed(this,1000L);
            }
        };
        expireWake.run();
    }

    void tasks(boolean game){
        if(game&&!obj("game").optBoolean("available")){a.toast("Нужен PresentMon на ПК");return;}
        List<String> names=new ArrayList<>(),keys=new ArrayList<>();
        JSONArray tasks=arr("processes");
        for(int i=0;i<tasks.length();i++){
            JSONObject x=tasks.optJSONObject(i);if(game&&!x.optBoolean("window"))continue;
            String name=x.optString("name")+(x.optBoolean("stuck")?"  ·  не отвечает":"");
            names.add(name+"\n"+val(x,"load","% CPU")+"   ·   "+val(x,"mb"," МиБ")+"   ·   "+x.optInt("pid"));
            keys.add(x.optString("tag",""));
        }
        choices(game?"Окно игры для замера":"Процессы  ·  нажми для закрытия",names,i->{
            if(keys.get(i).isEmpty()){a.toast("У процесса нет доступного окна");return;}
            confirm(game?"Начать замер FPS?":"Попросить окно закрыться?",names.get(i)+(game?"\nДо двух часов или до выхода из игры.":"\nСохрани изменения на ПК."),(game?"record=":"close=")+keys.get(i));
        });
    }
    void sessions(){
        StringBuilder s=new StringBuilder();JSONArray sessions=obj("game").optJSONArray("sessions");
        if(sessions!=null)for(int i=0;i<sessions.length();i++)s.append(sessions.optString(i)).append("\n\n");
        info("Прошлые замеры",s.toString());
    }
    void cores(){
        StringBuilder s=new StringBuilder();
        for(int i=0;i<arr("cpu").length();i++)s.append("CPU ").append(i).append("     ").append(arr("cpu").optInt(i)).append(" МГц\n");
        info("Частоты по данным Windows",s.toString());
    }
    void storage(){
        StringBuilder s=new StringBuilder();
        for(int i=0;i<arr("disks").length();i++){
            JSONObject d=arr("disks").optJSONObject(i);
            s.append(d.optString("name")).append("\n").append(d.optString("bus")).append("   ·   ").append(val(d,"size"," ГиБ"))
             .append("\n").append(d.optString("health")).append("   ·   ").append(val(d,"temp"," °C"))
             .append("\nИзнос  ").append(val(d,"wear","%")).append("\nНеисправимые ошибки чтения / записи\n")
             .append(val(d,"reads","")).append(" / ").append(val(d,"writes","")).append("\n\n");
        }
        info("Диски   "+p.optString("driveAt"),s.toString());
    }
    void apps(){
        List<String> apps=new ArrayList<>();for(int i=0;i<arr("apps").length();i++)apps.add(arr("apps").optString(i));
        choices("Запустить на ПК",apps,i->secure("Открыть "+apps.get(i),"launch="+apps.get(i)));
    }
    void powerButton(){
        TextView button=a.button(a.body,"Выключить ПК",false,12,()->{
            if(!connected()||applying||awaitingPower)return;
            if(p.optInt("timer")>0)execute("stop");
            else confirmShutdown();
        });
        fields.put("powerButton",button);
    }
    static String powerLabel(String task,int seconds){
        if(seconds<=0)return "Выключить ПК";
        String action="off".equals(task)?"выключение":"restart".equals(task)?"перезагрузку":"сон";
        String time=seconds<60?seconds+" с":String.format(Locale.ROOT,"%d:%02d",seconds/60,seconds%60);
        return "Отменить "+action+"  ·  "+time;
    }
    void paintPower(){
        TextView button=fields.get("powerButton");
        if(button==null)return;
        boolean ready=a.online&&a.pc!=null&&p.optInt("api")==2;
        int seconds=ready?p.optInt("timer"):0;
        boolean cancel=seconds>0;
        boolean enabled=ready&&!applying&&!awaitingPower;
        button.setEnabled(enabled);
        button.setAlpha(enabled?1f:.55f);
        if(!Boolean.valueOf(cancel).equals(button.getTag())){
            button.setTag(cancel);
            button.setTextColor(cancel?BG:WARN);
            button.setBackground(a.bg(cancel?GREEN:0xff392329,16));
        }
        put("powerButton",ready&&awaitingPower?"Проверяю таймер…":powerLabel(p.optString("task"),seconds));
    }
    void confirmShutdown(){
        if(awaitingPower||applying){a.toast("Дождись ответа ПК");return;}
        String warning=p.optInt("timer")>0?"Текущий таймер будет заменён. ":"";
        confirm("Выключить ПК через 30 секунд?",warning+"Сохрани открытые файлы. Отменить выключение можно в «Обзоре» или «Пульте», пока есть связь с ПК.","off");
    }
    void power(){
        choices("Питание",Arrays.asList("Заблокировать","Сон","Выключить через 30 с","Перезагрузить через 30 с","Таймер сна","Таймер выключения","Отменить таймер питания"),i->{
            if(i==6)execute("stop");
            else if(i==2)confirmShutdown();
            else if(i>=4)timer(i==4?"sleep":"off");
            else if(i==3)confirm("Перезагрузить ПК?","Сохрани работу. До выполнения будет 30 секунд для отмены.","restart");
            else confirm(i==0?"Заблокировать?":"Перевести ПК в сон?","Управление может прерваться.",i==0?"lock":"sleep");
        });
    }
    void timer(String mode){
        boolean pause=mode.equals("pause");
        List<String> times=new ArrayList<>(Arrays.asList("5","15","30","45","60","90","120","180","240"));
        if(pause)times.add("Отменить");
        choices(pause?"Пауза через, мин":"Питание через, мин",times,i->{
            if(pause)execute("pause="+(i==9?"0":times.get(i)));
            else confirm(mode.equals("sleep")?"Таймер сна":"Таймер выключения","Через "+times.get(i)+" мин. Замена текущего таймера.","timer="+mode+":"+times.get(i));
        });
    }
    void rates(){
        List<String> choices=new ArrayList<>();for(int i=0;i<arr("rates").length();i++)choices.add(arr("rates").optString(i));
        choices("Основной монитор  ·  "+show("refresh"," Гц"),choices,i->confirm("Установить "+choices.get(i)+" Гц?",
            "Подтверди режим кнопкой «Оставить Гц» на пульте за 20 секунд, иначе ПК вернёт прежний режим.","rate="+choices.get(i)));
    }
    void plans(){
        List<String> names=new ArrayList<>(),keys=new ArrayList<>();
        for(int i=0;i<arr("plans").length();i++){
            JSONObject x=arr("plans").optJSONObject(i);keys.add(x.optString("id"));
            names.add((p.optString("plan").equals(keys.get(i))?"✓  ":"")+x.optString("name"));
        }
        choices("Схема питания Windows",names,i->secure(names.get(i),"plan="+keys.get(i)));
    }
    void mix(){
        List<String> names=new ArrayList<>();JSONArray items=arr("mix");
        for(int i=0;i<items.length();i++){
            JSONObject x=items.optJSONObject(i);names.add(x.optString("name")+"    "+val(x,"level","%")+(x.optBoolean("muted")?"  ·  тихо":""));
        }
        choices("Громкость по приложениям",names,i->{
            JSONObject x=items.optJSONObject(i);String cmd="mix="+x.optInt("pid")+":";
            SeekBar slider=new SeekBar(a);slider.setMax(100);slider.setProgress(x.optInt("level"));
            new AlertDialog.Builder(a).setTitle(names.get(i)).setView(slider)
              .setPositiveButton("Применить",(d,k)->execute(cmd+slider.getProgress()))
              .setNeutralButton(x.optBoolean("muted")?"Вкл.":"Выкл.",(d,k)->execute(cmd+"-1"))
              .setNegativeButton("Отмена",null).show();
        });
    }

    void event(String key,boolean active,String name){
        Boolean before=events.put(key,active);
        if(!active||Boolean.TRUE.equals(before))return;
        notices.add(0,android.text.format.DateFormat.getTimeFormat(a).format(new Date())+"   "+name);
        if(notices.size()>12)notices.remove(12);
        if(!prefs.getBoolean("alerts",false))return;
        NotificationManager m=a.getSystemService(NotificationManager.class);
        if(!m.areNotificationsEnabled())return;
        m.createNotificationChannel(new NotificationChannel("pc","События ПК",NotificationManager.IMPORTANCE_DEFAULT));
        m.notify(key.hashCode(),new Notification.Builder(a,"pc").setSmallIcon(android.R.drawable.stat_notify_more)
            .setContentTitle("PC Dashboard").setContentText(name).setAutoCancel(true)
            .setContentIntent(Glance.link(a)).build());
    }
    void feed(JSONObject s){
        awaitingPower=false;
        p=s.optJSONObject("plus");if(p==null){p=new JSONObject();desk.close();return;}
        JSONObject n=obj("net");
        long before=prefs.getLong("wakeEnd",0);
        WakeWatch.received(a,n);
        String mac=n.optString("mac");
        boolean updated=before!=prefs.getLong("wakeEnd",0);
        if(!a.away&&mac.matches("[0-9A-Fa-f]{12}")){
            JSONObject wake=n.optJSONObject("wake");
            String ip=wake==null?"":wake.optString("ip","");
            int port=wake==null?0:wake.optInt("port",0);
            long end=wake==null?0:wake.optLong("until",0);
            String broadcast=n.optString("broadcast","");
            String marker=n.optString("wakeId","");
            boolean changed=!mac.equals(prefs.getString("mac",""));
            // A transient check on the PC must not erase a valid, previously confirmed window.
            if(wake==null&&!changed&&!n.optBoolean("wakeDisabled")){
                ip=prefs.getString("wan","");port=prefs.getInt("wakePort",0);
                end=prefs.getLong("wakeEnd",0);marker=prefs.getString("wakeId","");
            }
            if(changed||!broadcast.equals(prefs.getString("broadcast",""))||!marker.equals(prefs.getString("wakeId",""))||
               end!=prefs.getLong("wakeEnd",0)||port!=prefs.getInt("wakePort",0)||!ip.equals(prefs.getString("wan",""))){
                SharedPreferences.Editor edit=prefs.edit().putString("mac",mac).putString("broadcast",broadcast)
                 .putString("wan",ip).putInt("wakePort",port).putString("wakeId",marker).putLong("wakeEnd",end);
                if(changed)edit.remove("ddns");
                edit.apply();updated=true;
            }
        }
        if(updated&&(a.tab==3||a.tab==2))a.page(a.tab);
        desk.tick();
        if(waiting!=0&&SystemClock.elapsedRealtime()<waiting&&p.optInt("access")>0&&a.visible){
            waiting=0;desk.open();
        }
        event("lost",false,"");
        event("cpu",s.optInt("ct")>=90,"CPU достиг 90 °C");
        event("gpu",s.optInt("gt")>=85,"GPU достиг 85 °C");
        event("whea",p.optInt("whea")>0,"В Windows есть события WHEA за сутки");
        if(events.containsKey("vpn")||obj("vpn").optBoolean("verified"))
           event("vpn",!obj("vpn").optBoolean("verified"),"Соединение Happ не подтверждается");
        for(int i=0;i<arr("devices").length();i++){
            JSONObject d=arr("devices").optJSONObject(i);int l=d.optInt("level",-1);
            event("bat"+d.optString("name"),l>=0&&l<=15&&!d.optBoolean("charging")&&!d.optBoolean("stale"),d.optString("name")+"   "+l+"%");
        }
        if(SystemClock.elapsedRealtime()-lastWidget>15000||lastWidget==0){
            lastWidget=SystemClock.elapsedRealtime();Glance.update(a,s);
        }
    }
    String spark(JSONArray data){
        if(data==null||data.length()==0)return "";
        StringBuilder t=new StringBuilder();double max=1;
        int start=Math.max(0,data.length()-25);
        for(int i=start;i<data.length();i++)max=Math.max(max,data.optDouble(i,0));
        for(int i=start;i<data.length();i++)t.append("▁▂▃▄▅▆▇█".charAt(Math.max(0,Math.min(7,(int)(data.optDouble(i,0)*7/max)))));
        return "\n"+t+"\nКадры до "+max+" мс";
    }
    void paint(){
        paintPower();
        if(!a.online){if(a.state!=null)event("lost",true,"Нет связи с ПК");desk.close();return;}
        JSONObject s=a.state;if(s==null)return;
        if(!p.has("api")){put("pc","Обнови ПК до версии 5.1");return;}
        JSONObject vpn=obj("vpn"),net=obj("net"),gpu=obj("gpu"),game=obj("game");
        put("pc","CPU  "+val(s,"ct","°")+"    GPU  "+val(s,"gt","°"));
        put("mem","Загрузка   "+val(s,"cpu","%")+"   /   "+val(s,"gpu","%")+"     ОЗУ  "+val(s,"ram","%"));
        put("warning",p.optInt("access")>0?"До отключения экрана при бездействии  "+show("access"," с"):
             p.optInt("access")==-1?"Запрос ждёт ответа на ПК":s.optString("device",""));
        put("vpn",vpn.optBoolean("verified")?"Подключён":vpn.optBoolean("up")?"Запущен, проверка связи":"Нет соединения");
        put("server",(p.optString("note").isEmpty()?"":p.optString("note")+"\n")+vpn.optString("server","")+"    "+vpn.optString("delay","")+(vpn.optBoolean("automatic")?"   ·   Повтор вкл.":""));
        put("net","↓ "+a.rate(s.optDouble("down",-1))+"    ↑ "+a.rate(s.optDouble("up",-1))+" Мбит/с");
        put("delay","DNS   "+net.optString("delay")+"    Δ "+val(net,"delta"," мс")+"\nБез ответа   "+net.optString("loss")+"   ·   "+net.optInt("n")+" проб");
        put("checks",vpn.optString("checks","").isEmpty()?"Проверка сайтов запускается вручную":vpn.optString("checks"));
        put("alerts",notices.isEmpty()?"Пока всё спокойно":String.join("\n",notices));
        StringBuilder t=new StringBuilder();
        for(int i=0;i<arr("devices").length();i++){
            JSONObject d=arr("devices").optJSONObject(i);
            t.append(d.optString("name")).append("   ").append(val(d,"level","%")).append(d.optBoolean("stale")?"  ·  ранее":d.optBoolean("charging")?"  ·  зарядка":"").append("\n");
        }
        put("battery",t.length()==0?"Нет подключённых устройств":t.toString().trim());
        put("game",game.optBoolean("active")?game.optString("name")+"  ·  "+val(game,"live"," FPS"):game.optBoolean("available")?"Готов к замеру":"PresentMon не найден");
        put("low",game.optBoolean("active")?"1% low   "+val(game,"low","")+"    0,1% low   "+val(game,"rare","")+spark(game.optJSONArray("slow")):"Выбери запущенную игру");
        t.setLength(0);
        for(int i=0;i<arr("fans").length();i++){
            JSONObject x=arr("fans").optJSONObject(i);
            t.append("\n").append(x.optString("name")).append("    ").append(val(x,"value"," "+x.optString("unit")));
        }
        put("hardware","GPU   "+val(gpu,"mhz"," МГц")+"   ·   "+val(gpu,"watts"," Вт")+"\nВентилятор   "+val(gpu,"fan","%")+
          "\nVRAM   "+val(gpu,"used","")+" / "+val(gpu,"total"," МиБ")+"\nОЗУ   "+show("ramSpeed"," МТ/с")+t);
        put("health","За сутки   WHEA "+show("whea","")+"   ·   Диски "+show("ioErrors","")+(gpu.optInt("hot")>0?"\nGPU ограничен температурой":""));
        t.setLength(0);
        for(int i=0;i<arr("volumes").length();i++){
            JSONObject v=arr("volumes").optJSONObject(i);
            t.append(v.optString("name")).append("   свободно ").append(val(v,"free","")).append(" из ").append(val(v,"total"," ГиБ")).append("\n");
        }
        put("drives",t.length()==0?"Собираю данные…":t.toString().trim());
        put("mic",(p.optInt("mic")<0?"Нет микрофона":p.optInt("mic")==1?"Микрофон выключен":"Микрофон включён")+
            (p.optInt("pause")>0?"\nПауза через "+show("pause"," с"):"")+(p.optBoolean("night")?"\nНочной режим включён":""));
        put("timer",(p.optInt("timer")>0?(p.optString("task").equals("off")?"Выключение":p.optString("task").equals("restart")?"Перезагрузка":"Сон")+" через "+show("timer"," с"):"Монитор   "+show("refresh"," Гц"))+
            (p.optInt("revert")>0?"   ·   Откат через "+show("revert"," с"):"")+
            (p.optInt("access")>0?"\nОтключение при бездействии через   "+show("access"," с"):p.optInt("access")==-1?"\nПодтверди на ПК":""));
    }
}
