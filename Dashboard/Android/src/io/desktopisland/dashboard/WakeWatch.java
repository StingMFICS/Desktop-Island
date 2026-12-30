package io.desktopisland.dashboard;

import android.app.*;
import android.app.job.*;
import android.content.*;
import android.os.*;
import org.json.JSONObject;

// A short check after WoL plus a low-frequency, opt-in readiness check for manual boots.
// Only a successful authenticated response from the paired PC counts.
public final class WakeWatch extends JobService {
    static final int NOW=4732111,REGULAR=4732112;
    static final String CHANNEL="wake";
    private final java.util.concurrent.ConcurrentHashMap<Integer,Thread> threads=new java.util.concurrent.ConcurrentHashMap<>();
    static SharedPreferences settings(Context c){return c.getSharedPreferences("hub",0);}
    static boolean allowed(Context c){
        NotificationManager m=c.getSystemService(NotificationManager.class);
        NotificationChannel ch=m.getNotificationChannel(CHANNEL);
        return m.areNotificationsEnabled()&&(ch==null||ch.getImportance()!=NotificationManager.IMPORTANCE_NONE);
    }
    static void schedule(Context c){
        try{
            JobScheduler scheduler=c.getSystemService(JobScheduler.class);
            if(!settings(c).getBoolean("wakeNotify",false)){scheduler.cancel(REGULAR);scheduler.cancel(NOW);return;}
            if(scheduler.getPendingJob(REGULAR)==null)
                scheduler.schedule(new JobInfo.Builder(REGULAR,new ComponentName(c,WakeWatch.class))
                   .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setPersisted(true).setPeriodic(30*60*1000L).build());
        }catch(RuntimeException ignored){}
    }
    static void arm(Context c,boolean outside){
        SharedPreferences p=settings(c);
        if(!p.getBoolean("wakeNotify",false)||!allowed(c))return;
        p.edit().putLong("wakeWatch",System.currentTimeMillis()+300000L).putBoolean("wakeAway",outside).apply();
        try{
            JobInfo.Builder b=new JobInfo.Builder(NOW,new ComponentName(c,WakeWatch.class))
               .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY);
            JobScheduler scheduler=c.getSystemService(JobScheduler.class);
            if(Build.VERSION.SDK_INT>=31){
                try{if(scheduler.schedule(b.setExpedited(true).build())==JobScheduler.RESULT_SUCCESS)return;}
                catch(RuntimeException ignored){}
                b.setExpedited(false);
            }
            scheduler.schedule(b.setMinimumLatency(5000).setOverrideDeadline(12000).build());
        }catch(RuntimeException ignored){}
    }
    static synchronized void received(Context c,JSONObject info){
        SharedPreferences p=settings(c);
        long now=System.currentTimeMillis(),end=info.optLong("wakeEnd",-1);
        String id=info.optString("wakeId","");
        if(end>now/1000 && end<=now/1000+86400 && !id.isEmpty() && !p.getString("mac","").isEmpty() &&
                !p.getString("wakeId","").isEmpty()){
            boolean same=id.equals(p.getString("wakeId",""));
            if((same||!p.getString("ddns","").isEmpty())&&p.getLong("wakeEnd",0)!=end)
                p.edit().putLong("wakeEnd",end).apply();
            else if(!same&&p.getString("ddns","").isEmpty())p.edit().putLong("wakeEnd",0).apply();
        }else if(end==0&&info.optBoolean("wakeDisabled"))p.edit().putLong("wakeEnd",0).apply();
        long boot=info.optLong("boot",0),old=p.getLong("lastBoot",0);
        boolean fresh=boot>0&&old>0&&boot>old+60;
        boolean asked=p.getLong("wakeWatch",0)>now;
        if(boot>0&&Math.abs(boot-old)>2)p.edit().putLong("lastBoot",boot).apply();
        if(asked)p.edit().remove("wakeWatch").apply();
        if(!(asked||fresh)||!p.getBoolean("wakeNotify",false)||!allowed(c))return;
        try{
            NotificationManager m=c.getSystemService(NotificationManager.class);
            m.createNotificationChannel(new NotificationChannel(CHANNEL,"Готовность ПК",NotificationManager.IMPORTANCE_DEFAULT));
            m.notify(NOW,new Notification.Builder(c,CHANNEL).setSmallIcon(android.R.drawable.stat_notify_sync)
                 .setContentTitle("ПК готов к управлению").setContentText("Desktop Island ответил. Нажми, чтобы открыть пульт.")
                 .setContentIntent(Glance.link(c)).setAutoCancel(true).build());
        }catch(RuntimeException ignored){}
    }
    private boolean check(boolean outside) throws Exception{
        Vault v=new Vault(getSharedPreferences("private",MODE_PRIVATE));
        String marker=v.get("value");if(marker.isEmpty())return false;
        Pc pc=new Pc(v.get("ip"),v.bytes("cert"));
        String token=v.read(pc);Pc.Pass pass=v.readPass(pc);
        if(outside&&pass==null&&pc.mini==null)return false;
        String reply;
        try{reply=pc.via(outside?(pass!=null?pass:pc.mini):null,"status",token,"wakecheck");}
        catch(Exception fail){
            if(!outside&&pass!=null){
                try{reply=pc.via(pass,"status",token,"wakecheck");}
                catch(Exception e){if(pc.mini==null)return false;reply=pc.via(pc.mini,"status",token,"wakecheck");}
            }else if(pc.mini!=null&&(!outside||pass!=null))reply=pc.via(pc.mini,"status",token,"wakecheck");
            else return false;
        }
        JSONObject info=new JSONObject(reply);
        if(!info.optBoolean("ready")||!v.get("value").equals(marker)||Thread.currentThread().isInterrupted())return false;
        received(this,info);return true;
    }
    @Override public boolean onStartJob(JobParameters args){
        int id=args.getJobId();
        Thread thread=new Thread(()->{
            try{
                SharedPreferences p=settings(this);
                if(!p.getBoolean("wakeNotify",false))return;
                if(id==REGULAR){check(false);return;}
                while(p.getLong("wakeWatch",0)>System.currentTimeMillis()&&p.getBoolean("wakeNotify",false)){
                    Thread.sleep(6500);
                    if(p.getLong("wakeWatch",0)<=System.currentTimeMillis())break;
                    try{if(check(p.getBoolean("wakeAway",false)))break;}catch(Exception ignored){}
                }
            }catch(Exception ignored){}
            finally{
                Thread self=Thread.currentThread();
                new Handler(Looper.getMainLooper()).post(()->{if(threads.remove(id,self))jobFinished(args,false);});
            }
        },"dashboard-ready");
        Thread old=threads.put(id,thread);if(old!=null)old.interrupt();
        thread.start();return true;
    }
    @Override public boolean onStopJob(JobParameters p){
        Thread t=threads.remove(p.getJobId());if(t!=null)t.interrupt();
        return p.getJobId()==NOW&&settings(this).getLong("wakeWatch",0)>System.currentTimeMillis();
    }
}
