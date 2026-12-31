package com.yunghsin.gifdup;

import java.util.ArrayList;
import java.util.List;

/**
 * 一組判定為重複的檔案。
 */
public class DupGroup {

    public List<GifInfo> members = new ArrayList<GifInfo>();
    public String kind = "";
    public int similarity = 100;

    public long wastedBytes() {
        long s = 0;
        for (int i = 1; i < members.size(); i++) s += members.get(i).size;
        return s;
    }

    public String sizeText(long bytes) {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1048576) return String.format("%.1f KB", bytes / 1024.0);
        return String.format("%.2f MB", bytes / 1048576.0);
    }
}
