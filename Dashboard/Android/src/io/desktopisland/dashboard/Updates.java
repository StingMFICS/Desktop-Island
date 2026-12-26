package io.desktopisland.dashboard;

import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.Signature;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.LinearLayout;
import android.widget.TextView;
import java.io.*;
import java.util.Arrays;
import org.json.JSONObject;

final class Updates {
    private final Main a;
    private final PackageInfo current;
    private TextView message,action;
    private Release latest,verified;
    private String note="";
    private boolean downloading,checking,offered;
    private int request;
    Updates(Main activity){
        a=activity;
        try{current=a.getPackageManager().getPackageInfo(a.getPackageName(),flags());}
        catch(PackageManager.NameNotFoundException e){throw new IllegalStateException(e);}
    }
    private static int flags(){return Build.VERSION.SDK_INT>=28?PackageManager.GET_SIGNING_CERTIFICATES:PackageManager.GET_SIGNATURES;}
    private static Signature[] keys(PackageInfo p){
        if(Build.VERSION.SDK_INT<28)return p.signatures;
        return p.signingInfo==null?null:p.signingInfo.getApkContentsSigners();
    }
    private static long version(PackageInfo p){return Build.VERSION.SDK_INT>=28?p.getLongVersionCode():p.versionCode;}
    private boolean available(){return latest!=null&&latest.newer(version(current));}
    private boolean ready(){return available()&&verified!=null&&verified.sha.equals(latest.sha)&&ApkProvider.file(a).isFile();}
    void reset(){request++;downloading=checking=offered=false;latest=verified=null;message=action=null;note="";}
    void attach(LinearLayout body){
        LinearLayout c=a.panel(body,12);
        a.title(c,"ОБНОВЛЕНИЯ");
        a.label(c,"PC Dashboard   "+current.versionName,18,Main.INK,9);
        message=a.label(c,"",14,Main.MUTED,7);
        action=a.button(c,"Проверить обновления",false,14,this::click);
        render();
    }
    void receive(JSONObject state){
        boolean was=available();
        JSONObject meta=state.optJSONObject("androidRelease");
        if(meta!=null){
            try{
                Release candidate=new Release(meta.optInt("code"),meta.optString("name"),meta.optInt("bytes"),meta.optString("sha"));
                if(latest==null||!candidate.sha.equals(latest.sha)){note="";latest=candidate;offered=false;}
            }catch(IllegalArgumentException e){latest=null;note="ПК передал неверные сведения о сборке.";}
        }else if(state.has("androidRelease")){
            latest=null;note="В папке пульта на ПК нет подходящего APK.";
        }
        if(available()&&!offered&&a.visible){
            offered=true;
            a.toast("Доступна версия "+latest.name+" · открой «Связь»");
        }
        if(was!=available()&&a.nav.getChildCount()==5)
            ((TextView)a.nav.getChildAt(4)).setText(navTitle());
        render();
    }
    String navTitle(){return available()?"Связь  •":"Связь";}
    void render(){
        if(message==null||a.tab!=2)return;
        boolean update=available();
        String status=!a.online?"Для проверки подключись к ПК.":latest==null?"Проверка через привязанный ПК":
            update?"Доступна "+latest.name+"   ·   "+((latest.size+1023)/1024)+" КБ":
            latest.code==version(current)?"Установлена версия с ПК.":"На телефоне более новая версия.";
        if(!note.isEmpty())status=note;
        if(ready())status="Подпись и файл проверены. Можно устанавливать.";
        if(checking)status="Запрашиваю версию на ПК…";
        if(downloading)status="Загружаю и проверяю APK…";
        message.setText(status);
        action.setText(ready()?"Установить "+latest.name:update?"Скачать "+latest.name:"Проверить обновления");
        action.setTextColor(update?Main.BG:Main.INK);
        action.setBackground(a.bg(update?Main.GREEN:Main.SOFT,16));
        a.enable(action,!checking&&!downloading&&(a.online||ready()));
    }
    private void click(){
        if(ready()){install();return;}
        if(!a.online||a.pc==null||checking||downloading)return;
        int n=++request;
        Pc endpoint=a.pc;Pc.Pass route=a.away?a.pass:null;String session=a.key;
        Release item=available()?latest:null;
        checking=item==null;downloading=item!=null;note="";render();
        a.worker.execute(()->{
            try{
                if(item==null){
                    JSONObject reply=new JSONObject(endpoint.via(route,"status",session,"check"));
                    a.post(()->{
                        if(n!=request)return;
                        checking=false;receive(reply);
                        if(!reply.has("androidRelease"))note="Версия пока недоступна. Проверь сервер на ПК.";
                        else if(latest!=null&&!available())note="Проверено. На ПК нет более новой сборки.";
                        render();
                    });
                }else{
                    byte[] data=endpoint.download(route,session,item.sha);
                    item.verifyBytes(data);
                    File f=ApkProvider.file(a);
                    try(FileOutputStream out=new FileOutputStream(f)){out.write(data);}
                    validate(f,item);
                    a.post(()->{
                        if(n!=request)return;
                        verified=item;downloading=false;render();
                        if(ready()&&a.visible&&a.tab==2)confirm();
                    });
                }
            }catch(Exception e){
                a.post(()->{
                    if(n!=request)return;
                    downloading=checking=false;verified=null;
                    note=e instanceof SecurityException?"Подпись, версия или файл не совпадают. Установка отменена.":
                        e instanceof Pc.Refused&&((Pc.Refused)e).status==409?"Сборка изменилась. Дождись обновления данных.":
                        "Не удалось получить обновление. Проверь связь и повтори.";
                    render();
                });
            }
        });
    }
    private void validate(File f,Release item){
        PackageInfo apk=a.getPackageManager().getPackageArchiveInfo(f.getPath(),flags());
        Signature[] ours=keys(current);
        if(apk==null||!item.accepts(version(current),version(apk),apk.packageName,apk.versionName,
                ours!=null&&ours.length>0&&Arrays.equals(ours,keys(apk))))throw new SecurityException("Identity");
    }
    private void confirm(){
        new AlertDialog.Builder(a).setTitle("Установить "+verified.name+"?")
            .setMessage("Android запросит подтверждение. Текущая привязка к компьютеру сохранится.")
            .setNegativeButton("Позже",null).setPositiveButton("Установить",(d,n)->install()).show();
    }
    private void install(){
        if(!ready()||!a.visible)return;
        try{
            if(!a.getPackageManager().canRequestPackageInstalls()){
                new AlertDialog.Builder(a).setTitle("Разрешение Android")
                    .setMessage("Разреши установку приложений из PC Dashboard. Затем вернись сюда и нажми «Установить». Разрешение можно убрать после обновления.")
                    .setNegativeButton("Отмена",null).setPositiveButton("Настройки",(d,n)->{
                        try{a.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,Uri.parse("package:"+a.getPackageName())));}
                        catch(Exception e){a.toast("Открой настройки установки приложений в Android");}
                    }).show();
                return;
            }
            Intent install=new Intent(Intent.ACTION_VIEW).setDataAndType(ApkProvider.URI,ApkProvider.MIME)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            a.startActivity(install);
        }catch(Exception e){a.toast("Не удалось открыть установщик Android");}
    }
}