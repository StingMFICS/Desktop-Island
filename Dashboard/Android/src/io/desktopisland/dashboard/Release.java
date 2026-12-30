package io.desktopisland.dashboard;

import java.security.MessageDigest;
import java.io.IOException;
import java.util.Locale;

final class Release {
    final int code,size;
    final String name,sha;
    Release(int version,String label,int bytes,String hash){
        if(version<1||bytes<4096||bytes>8388608||!label.matches("[0-9]{1,6}(\\.[0-9]{1,6}){1,3}")||
                !hash.matches("[A-F0-9]{64}"))throw new IllegalArgumentException();
        code=version;name=label;size=bytes;sha=hash;
    }
    void verifyBytes(byte[] data)throws Exception{
        if(size!=data.length)throw new IOException("Incomplete APK");
        StringBuilder text=new StringBuilder();
        for(byte b:MessageDigest.getInstance("SHA-256").digest(data))text.append(String.format(Locale.US,"%02X",b&255));
        if(!text.toString().equals(sha))throw new SecurityException("Digest");
    }
    boolean newer(long installed){return code>installed;}
    boolean accepts(long installed,long candidate,String packageId,String version,boolean signer){
        return newer(installed)&&candidate==code&&"io.desktopisland.dashboard".equals(packageId)&&name.equals(version)&&signer;
    }
}
