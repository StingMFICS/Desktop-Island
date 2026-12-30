package io.desktopisland.dashboard;

import java.net.*;
import java.util.Arrays;

final class WakePacket {
    static String domain(String raw){
        String name=raw.trim().toLowerCase(java.util.Locale.ROOT);
        if(name.length()>253||!name.matches("(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.)+[a-z]{2,63}")||
           name.endsWith(".local")||name.endsWith(".localhost")||name.endsWith(".lan")||name.endsWith(".internal"))
            throw new IllegalArgumentException("Invalid host");
        return name;
    }
    static InetAddress choose(InetAddress[] addresses,int port,long until,long now)throws Exception{
        InetAddress one=null;
        for(InetAddress address:addresses)if(address instanceof Inet4Address){
            InetAddress next=target(address.getHostAddress(),port,until,now);
            if(one!=null&&!one.equals(next))throw new IllegalArgumentException("Multiple WAN addresses");
            one=next;
        }
        if(one==null)throw new UnknownHostException();
        return one;
    }
    static InetAddress remote(String name,String ip,int port,long until,long now)throws Exception{
        if(name.isEmpty())return target(ip,port,until,now);
        return choose(InetAddress.getAllByName(domain(name)),port,until,now);
    }
    static String remaining(long until,long now){
        long left=Math.max(0,until-now);
        return String.format(java.util.Locale.ROOT,"%02d:%02d:%02d",left/3600,(left/60)%60,left%60);
    }
    static byte[] build(String mac){
        if(!mac.matches("[0-9A-Fa-f]{12}"))throw new IllegalArgumentException();
        byte[] data=new byte[102];
        Arrays.fill(data,0,6,(byte)255);
        for(int i=0;i<96;i++){
            int j=i%6*2;
            data[i+6]=(byte)Integer.parseInt(mac.substring(j,j+2),16);
        }
        return data;
    }
    static InetAddress target(String ip,int port,long until,long now) throws Exception {
        if(!ip.matches("([0-9]{1,3}\\.){3}[0-9]{1,3}"))throw new IllegalArgumentException();
        byte[] bytes=new byte[4];int i=0;
        for(String s:ip.split("\\.")){
            int v=Integer.parseInt(s);if(v>255)throw new IllegalArgumentException();
            bytes[i++]=(byte)v;
        }
        InetAddress dest=InetAddress.getByAddress(bytes);
        if(port==9&&until==0&&dest.isSiteLocalAddress())return dest;
        int first=bytes[0]&255,second=bytes[1]&255;
        if(port<49152||port>65535||until<=now||until>now+86460||first==0||first>=224||
            (first==100&&second>=64&&second<128)||dest.isLoopbackAddress()||
            dest.isLinkLocalAddress()||dest.isSiteLocalAddress())throw new IllegalArgumentException();
        return dest;
    }
}
