package io.desktopisland.dashboard;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.Locale;
import javax.net.ssl.*;

/** Only the public certificate is retrieved before the user verifies the PC. */
final class Pc {
    static final class Refused extends IOException {
        final int status;
        boolean remote;
        Refused(int status){super("HTTP "+status);this.status=status;}
    }
    static String local(String input){
        String s=input.trim().replaceFirst("^http://","").replaceFirst("/$","").replaceFirst(":47321$","");
        if(!s.matches("[0-9]{1,3}(\\.[0-9]{1,3}){3}"))return "";
        String[] parts=s.split("\\.");
        for(String p:parts)if(Integer.parseInt(p)>255||(p.startsWith("0")&&p.length()>1))return "";
        int a=Integer.parseInt(parts[0]),b=Integer.parseInt(parts[1]);
        return a==10||a==192&&b==168||a==172&&b>=16&&b<=31?s:"";
    }
    static boolean remote(String url){
        return url.matches("https://[a-z0-9-]+-47321\\.[a-z0-9-]+\\.devtunnels\\.ms/?");
    }
    final String ip, fingerprint;
    final byte[] der;
    private final SSLSocketFactory factory;
    final SSLContext context;
    volatile Pass mini;
    long nextBind;
    private final String origin;
    Pc(String ip,byte[] saved)throws Exception{
        if(ip.isEmpty()||!ip.equals(local(ip)))throw new IOException("IP");
        this.ip=ip;
        origin=ip+":47321";
        byte[] raw=saved==null?request(null,null,null,8192,null):saved;
        X509Certificate cert=(X509Certificate)CertificateFactory.getInstance("X.509")
                .generateCertificate(new ByteArrayInputStream(raw));
        cert.checkValidity();
        cert.verify(cert.getPublicKey());
        if(cert.getBasicConstraints()>=0)throw new GeneralSecurityException();
        der=cert.getEncoded();
        StringBuilder text=new StringBuilder();
        byte[] hash=MessageDigest.getInstance("SHA-256").digest(der);
        for(int i=0;i<6;i++)text.append(String.format(Locale.US,"%02X",hash[i]&255));
        fingerprint=text.toString();
        KeyStore trust=KeyStore.getInstance(KeyStore.getDefaultType());
        trust.load(null,null);
        trust.setCertificateEntry("pc",cert);
        TrustManagerFactory tm=TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm());
        tm.init(trust);
        SSLContext ssl=SSLContext.getInstance("TLS");
        ssl.init(null,tm.getTrustManagers(),null);
        context=ssl;factory=ssl.getSocketFactory();
    }
    String send(String path,String token,String body)throws Exception{
        return new String(request(path,token,body,2097152,null),StandardCharsets.UTF_8);
    }
    static final class Pass {
        final MiniLink relay;
        Pass(MiniLink link){relay=link;url="";access="";until=0;}
        final String url,access;
        final long until;
        Pass(String url,String access,long until)throws IOException{
            if(!remote(url)||!url.endsWith("/")||!access.matches("[a-zA-Z0-9._-]{64,4096}"))throw new IOException("Grant");
            relay=null;this.url=url;this.access=access;this.until=until;
        }
        boolean valid(){return relay!=null?relay.valid():until>System.currentTimeMillis()/1000+30;}
        String proof(String session)throws Exception{
            if(relay!=null)return session;
            javax.crypto.Mac mac=javax.crypto.Mac.getInstance("HmacSHA256");
            mac.init(new javax.crypto.spec.SecretKeySpec(session.getBytes(StandardCharsets.US_ASCII),"HmacSHA256"));
            StringBuilder result=new StringBuilder();
            for(byte b:mac.doFinal(("PC Dashboard/"+url).getBytes(StandardCharsets.US_ASCII)))
                result.append(String.format(Locale.US,"%02X",b&255));
            return result.toString();
        }
    }
    String via(Pass pass,String path,String session,String data)throws Exception{
        if(pass==null)return send(path,session,data);
        if(!pass.valid()||!path.matches("status|command|logout"))throw new IOException("Expired");
        return new String(request(path,pass.proof(session),data,2097152,pass),StandardCharsets.UTF_8);
    }
    byte[] action(Pass pass,String session,String command)throws Exception{
        if(pass!=null&&!pass.valid())throw new IOException("Expired");
        if(command.length()>65536)throw new IOException("Too long");
        return request("act",pass==null?session:pass.proof(session),command,2097152,pass);
    }
    byte[] download(Pass pass,String session,String sha)throws Exception{
        if(pass!=null&&!pass.valid())throw new IOException("Expired");
        return request("apk",pass==null?session:pass.proof(session),sha,8388608,pass);
    }
    private byte[] request(String path,String token,String body,int limit,Pass pass)throws Exception{
        if(pass!=null&&pass.relay!=null)return pass.relay.request(this,path,token,body,limit,false);
        boolean initial=path==null;
        URL url=new URL(pass!=null?pass.url+path:initial?"http://"+origin+"/identity":"https://"+origin+"/"+path);
        HttpURLConnection conn=(HttpURLConnection)url.openConnection(Proxy.NO_PROXY);
        boolean reusable=pass!=null&&"act".equals(path)&&(body.startsWith("desk:av=")||"desk:swift".equals(body)||"desk:wide".equals(body)||"desk:live".equals(body));
        boolean complete=false;
        try{
            conn.setInstanceFollowRedirects(false);
            conn.setUseCaches(false);
            conn.setConnectTimeout(pass==null?2200:5500);
            conn.setReadTimeout("apk".equals(path)?20000:(pass==null?4200:7000));
            if(!reusable)conn.setRequestProperty("Connection","close");
            if(!initial){
                HttpsURLConnection secure=(HttpsURLConnection)conn;
                if(pass==null)secure.setSSLSocketFactory(factory);
                else secure.setRequestProperty("X-Tunnel-Authorization","tunnel "+pass.access);
                secure.setRequestMethod("POST");
                secure.setRequestProperty("X-Desktop-Island",pass==null?"android":"android-remote");
                secure.setRequestProperty("Content-Type","text/plain");
                if(!token.isEmpty())secure.setRequestProperty("X-Device-Key",token);
                byte[] bytes=body.getBytes(StandardCharsets.UTF_8);
                secure.setDoOutput(true);
                secure.setFixedLengthStreamingMode(bytes.length);
                try(OutputStream out=secure.getOutputStream()){out.write(bytes);}
            }
            int result=conn.getResponseCode();
            if(result!=200){Refused failure=new Refused(result);failure.remote=pass!=null;throw failure;}
            try(InputStream in=conn.getInputStream(); ByteArrayOutputStream data=new ByteArrayOutputStream()){
                byte[] buffer=new byte[4096];int n;
                while((n=in.read(buffer))!=-1){
                    if(data.size()+n>limit)throw new IOException("Size");
                    data.write(buffer,0,n);
                }
                complete=true;return data.toByteArray();
            }
        }finally{if(!complete||!reusable)conn.disconnect();}
    }
}
