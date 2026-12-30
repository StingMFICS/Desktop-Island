package io.desktopisland.dashboard;

import android.app.PendingIntent;
import android.appwidget.*;
import android.content.*;
import android.widget.RemoteViews;
import java.util.Date;
import org.json.JSONObject;

public final class Glance extends AppWidgetProvider {
    static PendingIntent link(Context c){
        return PendingIntent.getActivity(c,0,new Intent(c,Main.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT);
    }
    static String metric(JSONObject s,String k){int t=s.optInt(k,-1);return t<0?"—":t+"°";}
    static void update(Context c,JSONObject s){
        SharedPreferences.Editor edit=c.getSharedPreferences("glance",0).edit().clear();
        if(s!=null){
            JSONObject p=s.optJSONObject("plus"),vpn=p==null?null:p.optJSONObject("vpn");
            edit.putString("pc","CPU  "+metric(s,"ct")+"     GPU  "+metric(s,"gt"))
              .putString("details","RAM  "+s.optInt("ram")+"%     Happ  "+(vpn!=null&&vpn.optBoolean("verified")?"вкл.":"—"))
              .putString("stamp",new java.text.SimpleDateFormat("dd.MM   HH:mm",java.util.Locale.getDefault()).format(new Date()));
        }
        edit.apply();
        AppWidgetManager m=AppWidgetManager.getInstance(c);
        if(m!=null)new Glance().onUpdate(c,m,m.getAppWidgetIds(new ComponentName(c,Glance.class)));
    }
    @Override public void onUpdate(Context c,AppWidgetManager m,int[] ids){
        SharedPreferences p=c.getSharedPreferences("glance",0);
        RemoteViews v=new RemoteViews(c.getPackageName(),R.layout.widget);
        v.setTextViewText(R.id.pc,p.getString("pc","Открыть пульт"));
        v.setTextViewText(R.id.details,p.getString("details","Нажми для обновления"));
        v.setTextViewText(R.id.stamp,"PC    /    "+p.getString("stamp","ПК"));
        v.setOnClickPendingIntent(R.id.card,link(c));
        for(int id:ids)m.updateAppWidget(id,v);
    }
}
