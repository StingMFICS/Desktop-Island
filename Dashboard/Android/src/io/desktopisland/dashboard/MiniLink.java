package io.desktopisland.dashboard;

import java.io.*;
import java.net.*;
import java.nio.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.security.spec.PKCS8EncodedKeySpec;
import java.util.*;
import javax.net.ssl.*;

/** The outer socket authenticates the relay and phone. Only the inner TLS
 * engine sees Dashboard headers and credentials. It runs on opaque streams
 * so Android cannot reuse a native socket descriptor under the outer TLS. */
final class MiniLink {
    private final SSLSocketFactory factory;
    private final byte[] pin;
    private final String host,wan,local;
    private final int port;
    private final X509Certificate device,server;
    private static X509Certificate cert(byte[] raw)throws Exception{
        return (X509Certificate)CertificateFactory.getInstance("X.509").generateCertificate(new ByteArrayInputStream(raw));
    }
    MiniLink(String host,String wan,String local,int port,byte[] serverDer,byte[] deviceDer,byte[] key)throws Exception{
        this.host=WakePacket.domain(host);this.wan=wan;this.port=port;this.local=Pc.local(local);
        if(this.local.isEmpty()||!this.local.equals(local)||port<49152||port>65535)throw new IOException("Relay");
        pin=serverDer.clone();server=cert(pin);device=cert(deviceDer);server.verify(server.getPublicKey());
        if(!valid())throw new IOException("Date");
        KeyStore trust=KeyStore.getInstance(KeyStore.getDefaultType());trust.load(null,null);
        trust.setCertificateEntry("mini",server);
        TrustManagerFactory tm=TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm());tm.init(trust);
        PrivateKey pk=KeyFactory.getInstance("EC").generatePrivate(new PKCS8EncodedKeySpec(key));
        KeyStore keys=KeyStore.getInstance(KeyStore.getDefaultType());keys.load(null,null);
        char[] tmp=new char[0];keys.setKeyEntry("client",pk,tmp,new X509Certificate[]{device});
        KeyManagerFactory km=KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm());km.init(keys,tmp);
        SSLContext ssl=SSLContext.getInstance("TLS");ssl.init(km.getKeyManagers(),tm.getTrustManagers(),null);
        factory=ssl.getSocketFactory();
    }
    boolean valid(){
        try{device.checkValidity();server.checkValidity();return true;}catch(Exception e){return false;}
    }
    private static void verify(SSLSession session,byte[] expected)throws Exception{
        X509Certificate peer=(X509Certificate)session.getPeerCertificates()[0];
        peer.checkValidity();
        if(!MessageDigest.isEqual(peer.getEncoded(),expected))throw new SSLPeerUnverifiedException("Pin");
    }
    private SSLSocket connect(InetAddress addr)throws Exception{
        SSLSocket socket=(SSLSocket)factory.createSocket();
        try{
            socket.setEnabledProtocols(new String[]{"TLSv1.2"});
            socket.connect(new InetSocketAddress(addr,port),3300);
            socket.setTcpNoDelay(true);socket.setSoTimeout(5500);
            socket.startHandshake();verify(socket.getSession(),pin);return socket;
        }catch(Exception e){try{socket.close();}catch(Exception ignored){}throw e;}
    }
    private SSLSocket open(boolean home)throws Exception{
        if(!valid())throw new IOException("Date");
        if(home)return connect(InetAddress.getByName(local));
        InetAddress cached=publicIp(InetAddress.getByName(wan)),fresh=null;
        try{
            for(InetAddress ip:InetAddress.getAllByName(host))if(ip instanceof Inet4Address){
                if(fresh!=null&&!fresh.equals(ip))throw new IOException("DDNS");
                fresh=publicIp(ip);
            }
        }catch(IOException e){fresh=null;}
        if(fresh!=null&&!fresh.equals(cached)){
            try{return connect(fresh);}catch(Exception failed){/* no command sent */}
        }
        return connect(cached);
    }
    private InetAddress publicIp(InetAddress address)throws IOException{
        if(!(address instanceof Inet4Address)||address.isAnyLocalAddress()||address.isSiteLocalAddress()||
           address.isLoopbackAddress()||address.isLinkLocalAddress()||address.isMulticastAddress())throw new IOException("Address");
        byte[] b=address.getAddress();int a=b[0]&255,c=b[1]&255;
        if(a==0||a>=224||a==100&&c>=64&&c<128)throw new IOException("Address");
        return address;
    }
    private void command(SSLSocket s,int value)throws Exception{
        OutputStream out=s.getOutputStream();out.write(value);out.flush();
        if(s.getInputStream().read()!='K')throw new IOException("No confirmation");
    }
    void ping(boolean home)throws Exception{try(SSLSocket s=open(home)){command(s,'P');}}
    void wake()throws Exception{wake(false);}
    void wake(boolean home)throws Exception{try(SSLSocket s=open(home)){command(s,'W');}}
    byte[] request(Pc pc,String path,String session,String data,int limit,boolean home)throws Exception{
        if(!path.matches("status|command|act|logout|apk")||!session.matches("[A-Za-z0-9_-]{64}")||"mini-bind".equals(data))
            throw new IOException("Request");
        byte[] body=data.getBytes(StandardCharsets.UTF_8);
        if(body.length>65536)throw new IOException("Body");
        try(SSLSocket socket=open(home)){
            command(socket,'C');socket.setSoTimeout("apk".equals(path)?20000:8000);
            SSLEngine engine=pc.context.createSSLEngine(pc.ip,47321);
            engine.setUseClientMode(true);engine.setEnabledProtocols(new String[]{"TLSv1.2"});
            Stream stream=new Stream(engine,socket);
            stream.start(pc.der);
            String h="POST /"+path+" HTTP/1.1\r\nHost: "+pc.ip+":47321\r\nX-Desktop-Island: android-mini\r\n"+
                "X-Device-Key: "+session+"\r\nConnection: close\r\nContent-Type: text/plain\r\nContent-Length: "+body.length+"\r\n\r\n";
            stream.send(h.getBytes(StandardCharsets.US_ASCII));stream.send(body);
            return stream.response(limit);
        }
    }
    private static final class Stream {
        final SSLEngine engine;
        final InputStream in;
        final OutputStream out;
        final ByteBuffer wire=ByteBuffer.allocate(65536),frame=ByteBuffer.allocate(65536),plain=ByteBuffer.allocate(65536);
        final long deadline=System.nanoTime()+45000000000L;
        Stream(SSLEngine e,SSLSocket s)throws Exception{engine=e;in=s.getInputStream();out=s.getOutputStream();wire.flip();}
        void check()throws IOException{if(System.nanoTime()>deadline)throw new SocketTimeoutException();}
        void wrap(ByteBuffer b)throws Exception{
            check();frame.clear();SSLEngineResult r=engine.wrap(b,frame);
            if(r.getStatus()!=SSLEngineResult.Status.OK||r.bytesProduced()==0)throw new IOException("Wrap");
            out.write(frame.array(),0,frame.position());out.flush();
        }
        void unwrap()throws Exception{
            while(true){
                check();plain.clear();
                SSLEngineResult r=engine.unwrap(wire,plain);
                if(r.getStatus()==SSLEngineResult.Status.OK)return;
                if(r.getStatus()!=SSLEngineResult.Status.BUFFER_UNDERFLOW)throw new IOException("Unwrap");
                wire.compact();if(!wire.hasRemaining())throw new IOException("Record");
                int n=in.read(wire.array(),wire.position(),wire.remaining());if(n<=0)throw new EOFException();
                wire.position(wire.position()+n);wire.flip();
            }
        }
        void start(byte[] pin)throws Exception{
            engine.beginHandshake();
            for(int i=0;i<80;i++){
                switch(engine.getHandshakeStatus()){
                    case NEED_WRAP:wrap(ByteBuffer.allocate(0));break;
                    case NEED_UNWRAP:unwrap();break;
                    case NEED_TASK:Runnable task;while((task=engine.getDelegatedTask())!=null)task.run();break;
                    case NOT_HANDSHAKING:case FINISHED:verify(engine.getSession(),pin);return;
                    default:throw new IOException("Handshake");
                }
            }
            throw new IOException("Handshake length");
        }
        void send(byte[] b)throws Exception{ByteBuffer src=ByteBuffer.wrap(b);while(src.hasRemaining())wrap(src);}
        byte[] response(int limit)throws Exception{
            ByteArrayOutputStream headers=new ByteArrayOutputStream();
            byte[] data=null;int used=0,tail=0;
            while(true){
                unwrap();plain.flip();
                if(data==null){
                    while(plain.hasRemaining()){
                        int b=plain.get()&255;headers.write(b);tail=(tail<<8)|b;
                        if(headers.size()>16384)throw new IOException("Headers");
                        if(tail==0x0d0a0d0a){
                            String[] lines=headers.toString("US-ASCII").split("\r\n");
                            int status=Integer.parseInt(lines[0].split(" ")[1]);
                            if(status!=200){Pc.Refused failure=new Pc.Refused(status);failure.remote=true;throw failure;}
                            int length=-1;
                            for(String line:lines)if(line.regionMatches(true,0,"Content-Length:",0,15)){
                                if(length!=-1)throw new IOException("Duplicate length");
                                length=Integer.parseInt(line.substring(15).trim());
                            }
                            if(length<0||length>limit)throw new IOException("Length");
                            data=new byte[length];break;
                        }
                    }
                }
                if(data!=null){
                    int n=plain.remaining();if(n>data.length-used)throw new IOException("Excess");
                    plain.get(data,used,n);used+=n;if(used==data.length)return data;
                }
            }
        }
    }
}
