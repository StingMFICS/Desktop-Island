package io.desktopisland.dashboard;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;
import java.io.File;
import java.io.FileNotFoundException;

// The installer receives a temporary read grant for one file, never a directory.
public final class ApkProvider extends ContentProvider {
    static final String MIME="application/vnd.android.package-archive";
    static final Uri URI=Uri.parse("content://io.desktopisland.dashboard.updates/PC-Dashboard.apk");
    static File file(Context context){return new File(context.getCacheDir(),"PC-Dashboard.apk");}
    @Override public boolean onCreate(){return true;}
    @Override public String getType(Uri uri){return URI.equals(uri)?MIME:null;}
    @Override public ParcelFileDescriptor openFile(Uri uri,String mode)throws FileNotFoundException{
        if(!"r".equals(mode)||!URI.equals(uri))throw new FileNotFoundException();
        return ParcelFileDescriptor.open(file(getContext()),ParcelFileDescriptor.MODE_READ_ONLY);
    }
    @Override public Cursor query(Uri uri,String[] columns,String selection,String[] args,String sort){
        if(!URI.equals(uri))return null;
        File f=file(getContext());
        if(columns==null)columns=new String[]{OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE};
        MatrixCursor results=new MatrixCursor(columns);
        if(f.isFile()){
            MatrixCursor.RowBuilder row=results.newRow();
            for(String col:columns){
                if(OpenableColumns.DISPLAY_NAME.equals(col))row.add(f.getName());
                else if(OpenableColumns.SIZE.equals(col))row.add(f.length());
                else row.add(null);
            }
        }
        return results;
    }
    @Override public Uri insert(Uri u,ContentValues v){throw new UnsupportedOperationException();}
    @Override public int update(Uri u,ContentValues v,String s,String[] a){throw new UnsupportedOperationException();}
    @Override public int delete(Uri u,String s,String[] a){throw new UnsupportedOperationException();}
}
