package com.yunghsin.gifdup;

import android.net.Uri;

/**
 * 單一 GIF 的中繼資料（純 SAF，不依賴 androidx）。
 */
public class GifInfo {

    public Uri uri;             // 可直接 openInputStream 的 document uri
    public String docId;
    public String parentDocId;  // 所屬資料夾（原位置，復原時用）
    public String rootDocId;    // 備份資料夾要建在這一層
    public String displayName;  // 相對路徑（顯示用）
    public String name;         // 檔名
    public long size;
    public int width, height;
    public long duration;       // 毫秒
    public String sha256;
    public String pixelKey;
    public double[] thumb;      // 8x8 灰階，共 64 個
    public String error;
    public boolean analyzed;
    public boolean checked;

    public String sizeText() {
        if (size < 1024) return size + " B";
        if (size < 1048576) return String.format("%.1f KB", size / 1024.0);
        return String.format("%.2f MB", size / 1048576.0);
    }

    public String dimText() {
        return width > 0 ? (width + " × " + height) : "-";
    }

    public String frameText() {
        if (width <= 0) return "-";
        if (duration <= 0) return "靜態";
        return String.format("%.1f 秒", duration / 1000.0);
    }
}
