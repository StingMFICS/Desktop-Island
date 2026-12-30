package io.desktopisland.dashboard;

import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;
import java.security.KeyStore;
import java.nio.charset.StandardCharsets;
import javax.crypto.*;
import javax.crypto.spec.GCMParameterSpec;

final class Vault {
    final SharedPreferences prefs;
    private static final String ALIAS="dashboard-session";
    Vault(SharedPreferences prefs){this.prefs=prefs;}
    String get(String name){return prefs.getString(name,"");}
    byte[] bytes(String name){return Base64.decode(get(name),Base64.NO_WRAP);}
    String encode(byte[] bytes){return Base64.encodeToString(bytes,Base64.NO_WRAP);}
    private SecretKey key() throws Exception{
        KeyStore ks=KeyStore.getInstance("AndroidKeyStore");ks.load(null);
        if(ks.containsAlias(ALIAS))return (SecretKey)ks.getKey(ALIAS,null);
        KeyGenerator g=KeyGenerator.getInstance("AES","AndroidKeyStore");
        g.init(new KeyGenParameterSpec.Builder(ALIAS,KeyProperties.PURPOSE_ENCRYPT|KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
        return g.generateKey();
    }
    void clearPass(){prefs.edit().remove("ticket").remove("nonce").remove("until").apply();}
    void storePass(Pc pc,Pc.Pass pass)throws Exception{
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.ENCRYPT_MODE,key());
        c.updateAAD(pc.der);
        c.updateAAD((pass.url+pass.until).getBytes(StandardCharsets.UTF_8));
        String data=encode(c.doFinal(pass.access.getBytes(StandardCharsets.US_ASCII)));
        if(!get("cert").equals(encode(pc.der)))return;
        prefs.edit().putString("remote",pass.url).putString("ticket",data).putString("nonce",encode(c.getIV()))
            .putLong("until",pass.until).apply();
    }
    Pc.Pass readPass(Pc pc){
        try{
            String url=get("remote");long until=prefs.getLong("until",0);
            if(until<=System.currentTimeMillis()/1000+30)return null;
            Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
            c.init(Cipher.DECRYPT_MODE,key(),new GCMParameterSpec(128,bytes("nonce")));
            c.updateAAD(pc.der);c.updateAAD((url+until).getBytes(StandardCharsets.UTF_8));
            return new Pc.Pass(url,new String(c.doFinal(bytes("ticket")),StandardCharsets.US_ASCII),until);
        }catch(Exception e){return null;}
    }
    private Pc.Pass relay(Pc pc,String raw)throws Exception{
        org.json.JSONObject j=new org.json.JSONObject(raw);
        if(!pc.ip.equals(j.getString("pc")))throw new java.io.IOException("PC changed");
        return new Pc.Pass(new MiniLink(j.getString("host"),j.getString("wan"),j.getString("local"),j.getInt("port"),
            Base64.decode(j.getString("server"),Base64.NO_WRAP),Base64.decode(j.getString("device"),Base64.NO_WRAP),
            Base64.decode(j.getString("key"),Base64.NO_WRAP)));
    }
    private byte[] binding(String marker){
        return ("mini-v1/"+marker).getBytes(StandardCharsets.US_ASCII);
    }
    void syncRelay(Pc pc,String token){
        long now=android.os.SystemClock.elapsedRealtime();
        if(now<pc.nextBind)return;
        pc.nextBind=now+60000;
        String marker=get("value");
        if(marker.isEmpty()||!get("cert").equals(encode(pc.der)))return;
        try{
            String raw=pc.send("status",token,"mini-bind");
            Pc.Pass verified=relay(pc,raw);
            Cipher c=Cipher.getInstance("AES/GCM/NoPadding");c.init(Cipher.ENCRYPT_MODE,key());
            c.updateAAD(pc.der);c.updateAAD(binding(marker));
            String encrypted=encode(c.doFinal(raw.getBytes(StandardCharsets.UTF_8)));
            if(!marker.equals(get("value")))return;
            prefs.edit().putString("mini",encrypted).putString("miniIV",encode(c.getIV())).apply();
            pc.mini=verified;pc.nextBind=now+3600000;
        }catch(Pc.Refused e){
            if((e.status==404||e.status==403)&&marker.equals(get("value"))){
                pc.mini=null;clearRelay();
            }
        }catch(Exception ignored){}
    }
    void clearRelay(){prefs.edit().remove("mini").remove("miniIV").apply();}
    private void restoreRelay(Pc pc){
        if(get("mini").isEmpty())return;
        try{
            Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
            c.init(Cipher.DECRYPT_MODE,key(),new GCMParameterSpec(128,bytes("miniIV")));
            c.updateAAD(pc.der);c.updateAAD(binding(get("value")));
            pc.mini=relay(pc,new String(c.doFinal(bytes("mini")),StandardCharsets.UTF_8));
        }catch(Exception ignored){pc.mini=null;}
    }
    void save(Pc pc,String token)throws Exception{
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.ENCRYPT_MODE,key());
        c.updateAAD(pc.der);
        String data=encode(c.doFinal(token.getBytes(StandardCharsets.US_ASCII)));
        prefs.edit().clear().putString("ip",pc.ip).putString("cert",encode(pc.der))
                .putString("iv",encode(c.getIV())).putString("value",data).apply();
    }
    String read(Pc pc)throws Exception{
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.DECRYPT_MODE,key(),new GCMParameterSpec(128,bytes("iv")));
        c.updateAAD(pc.der);
        String value=new String(c.doFinal(bytes("value")),StandardCharsets.US_ASCII);
        restoreRelay(pc);return value;
    }
}
