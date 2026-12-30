package io.desktopisland.dashboard;

import android.app.job.*;
import android.content.ComponentName;
import android.content.Context;
import android.os.Handler;
import android.os.Looper;
import org.json.JSONObject;

// This job only requests a temporary connect grant. It cannot start a desktop session.
public final class Renewal extends JobService {
    private static final int ID=4732103;
    private volatile Thread task;
    static void schedule(Context context,boolean enabled){
        try{
            JobScheduler scheduler=context.getSystemService(JobScheduler.class);
            if(!enabled){scheduler.cancel(ID);return;}
            if(scheduler.getPendingJob(ID)!=null)return;
            scheduler.schedule(new JobInfo.Builder(ID,new ComponentName(context,Renewal.class))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                .setPersisted(true).setPeriodic(3*60*60*1000L).build());
        }catch(RuntimeException ignored){}
    }
    @Override public boolean onStartJob(JobParameters args){
        Thread t=new Thread(()->{
            try{refresh();}catch(Exception ignored){}
            final Thread current=Thread.currentThread();
            new Handler(Looper.getMainLooper()).post(()->{
                if(task==current){task=null;jobFinished(args,false);}
            });
        },"dashboard-renew");
        task=t;t.start();return true;
    }
    @Override public boolean onStopJob(JobParameters p){
        Thread t=task;task=null;if(t!=null)t.interrupt();return false;
    }
    private void refresh()throws Exception{
        Vault v=new Vault(getSharedPreferences("private",MODE_PRIVATE));
        String marker=v.get("value");
        if(marker.isEmpty()||!Pc.remote(v.get("remote")))return;
        Pc host=new Pc(v.get("ip"),v.bytes("cert"));
        Pc.Pass prior=v.readPass(host);
        if(prior!=null&&prior.until>System.currentTimeMillis()/1000+43200)return;
        String token=v.read(host);
        Pc.Pass route=null;
        for(int i=0;i<6&&task==Thread.currentThread();i++){
            if(!v.get("value").equals(marker))return;
            String value;
            try{value=host.via(route,"status",token,"renew");}
            catch(Exception unavailable){
                if(route!=null||prior==null||unavailable instanceof Pc.Refused)return;
                route=prior;value=host.via(route,"status",token,"renew");
            }
            JSONObject status=new JSONObject(value);
            String link=status.optString("remote"),grant=status.optString("grant");
            if(Pc.remote(link)&&!grant.isEmpty()&&(route==null||link.equals(route.url))){
                Pc.Pass updated=new Pc.Pass(link,grant,status.optLong("expires"));
                if(updated.valid()&&task==Thread.currentThread()&&v.get("value").equals(marker)&&
                   updated.until>v.prefs.getLong("until",0))v.storePass(host,updated);
                return;
            }
            if(!status.optBoolean("pendingKey"))return;
            Thread.sleep(1500);
        }
    }
}
