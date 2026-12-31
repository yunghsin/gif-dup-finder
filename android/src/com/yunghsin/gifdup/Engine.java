package com.yunghsin.gifdup;

import android.content.ContentResolver;
import android.content.Context;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Movie;
import android.net.Uri;
import android.provider.DocumentsContract;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;

/**
 * 掃描、解碼、比對。全部走 SAF（DocumentsContract），不需要任何第三方函式庫。
 */
public class Engine {

    public interface Progress {
        /** total < 0 表示總數未知 */
        void step(int done, int total, String text);
    }

    public static final long MAX_BYTES_FOR_PIXEL = 12L * 1024 * 1024;
    private static final int SAMPLES = 8;
    private static final int MAX_EDGE = 500;

    // ================= 掃描 =================
    public static List<GifInfo> scan(ContentResolver cr, Uri treeUri, boolean recurse, Progress p) {
        List<GifInfo> out = new ArrayList<GifInfo>();
        String rootId;
        try {
            rootId = DocumentsContract.getTreeDocumentId(treeUri);
        } catch (Exception e) {
            return out;
        }
        walk(cr, treeUri, rootId, rootId, "", recurse, out, p);
        Collections.sort(out, new Comparator<GifInfo>() {
            public int compare(GifInfo a, GifInfo b) {
                return a.displayName.compareToIgnoreCase(b.displayName);
            }
        });
        return out;
    }

    private static void walk(ContentResolver cr, Uri treeUri, String rootId, String parentDocId,
                             String prefix, boolean recurse, List<GifInfo> out, Progress p) {
        Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, parentDocId);
        Cursor c = null;
        try {
            c = cr.query(children, new String[] {
                    DocumentsContract.Document.COLUMN_DOCUMENT_ID,
                    DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                    DocumentsContract.Document.COLUMN_MIME_TYPE,
                    DocumentsContract.Document.COLUMN_SIZE
            }, null, null, null);
            if (c == null) return;
            while (c.moveToNext()) {
                String id = c.getString(0);
                String name = c.getString(1);
                String mime = c.getString(2);
                long size = c.isNull(3) ? 0L : c.getLong(3);
                if (name == null) continue;

                if (DocumentsContract.Document.MIME_TYPE_DIR.equals(mime)) {
                    if (recurse && !name.startsWith(".") && !name.startsWith("GIF_重複備份")) {
                        walk(cr, treeUri, rootId, id, prefix + name + "/", recurse, out, p);
                    }
                } else if (name.toLowerCase().endsWith(".gif")) {
                    GifInfo g = new GifInfo();
                    g.docId = id;
                    g.parentDocId = parentDocId;
                    g.rootDocId = rootId;
                    g.uri = DocumentsContract.buildDocumentUriUsingTree(treeUri, id);
                    g.name = name;
                    g.displayName = prefix + name;
                    g.size = size;
                    out.add(g);
                    if (p != null) p.step(out.size(), -1, g.displayName);
                }
            }
        } catch (Exception e) {
            // 個別目錄讀不到就跳過，不要中斷整次掃描
        } finally {
            if (c != null) c.close();
        }
    }

    // ================= 單檔分析 =================
    public static void analyze(Context ctx, GifInfo g, boolean needPixel) {
        try {
            g.sha256 = sha256(ctx.getContentResolver(), g.uri);
        } catch (Throwable t) {
            g.error = "讀取失敗";
        }
        if (needPixel) {
            try {
                readPixelData(ctx, g);
            } catch (Throwable t) {
                if (g.error == null) g.error = "解碼失敗";
            }
        }
        g.analyzed = true;
    }

    private static String sha256(ContentResolver cr, Uri uri) throws Exception {
        MessageDigest md = MessageDigest.getInstance("SHA-256");
        InputStream in = cr.openInputStream(uri);
        if (in == null) throw new Exception("無法開啟");
        try {
            byte[] buf = new byte[65536];
            int n;
            while ((n = in.read(buf)) > 0) md.update(buf, 0, n);
        } finally {
            in.close();
        }
        return hex(md.digest());
    }

    private static byte[] readAll(ContentResolver cr, Uri uri, long max) throws Exception {
        InputStream in = cr.openInputStream(uri);
        if (in == null) throw new Exception("無法開啟");
        try {
            ByteArrayOutputStream bos = new ByteArrayOutputStream(1 << 16);
            byte[] buf = new byte[65536];
            int n;
            long total = 0;
            while ((n = in.read(buf)) > 0) {
                total += n;
                if (total > max) throw new Exception("檔案過大");
                bos.write(buf, 0, n);
            }
            return bos.toByteArray();
        } finally {
            in.close();
        }
    }

    /**
     * 用 Movie 沿時間軸均勻取樣渲染，算出「畫面」指紋。
     * 兩個 GIF 只要同一時刻畫出來的像素一樣，就視為畫面相同（即使編碼、調色板、幀時長不同）。
     */
    private static void readPixelData(Context ctx, GifInfo g) throws Exception {
        if (g.size > MAX_BYTES_FOR_PIXEL) return;   // 太大不做畫面比對，只比位元

        byte[] data = readAll(ctx.getContentResolver(), g.uri, MAX_BYTES_FOR_PIXEL);
        Movie m = Movie.decodeByteArray(data, 0, data.length);
        if (m == null) { g.error = "無法解碼"; return; }

        int w = m.width();
        int h = m.height();
        if (w <= 0 || h <= 0) { g.error = "尺寸異常"; return; }
        g.width = w;
        g.height = h;
        g.duration = m.duration();

        float scale = 1f;
        int maxEdge = Math.max(w, h);
        if (maxEdge > MAX_EDGE) scale = (float) MAX_EDGE / maxEdge;
        int bw = Math.max(1, Math.round(w * scale));
        int bh = Math.max(1, Math.round(h * scale));

        StringBuilder key = new StringBuilder();
        key.append(bw).append('x').append(bh).append('|');
        double[] sum = new double[64];
        int thumbFrames = 0;

        int sampleCount = m.duration() <= 0 ? 1 : SAMPLES;
        for (int i = 0; i < sampleCount; i++) {
            long t = m.duration() <= 0 ? 0 : (m.duration() * (long) i) / sampleCount;
            m.setTime((int) t);

            Bitmap bmp = Bitmap.createBitmap(bw, bh, Bitmap.Config.ARGB_8888);
            bmp.eraseColor(Color.TRANSPARENT);
            Canvas cv = new Canvas(bmp);
            if (scale != 1f) cv.scale(scale, scale);
            m.draw(cv, 0, 0);

            key.append(md5OfBitmap(bmp)).append(';');

            if (thumbFrames < SAMPLES) {
                double[] t8 = gray8(bmp);
                for (int k = 0; k < 64; k++) sum[k] += t8[k];
                thumbFrames++;
            }
            bmp.recycle();
        }
        for (int k = 0; k < 64; k++) sum[k] = thumbFrames > 0 ? sum[k] / thumbFrames : 0;
        g.thumb = sum;
        g.pixelKey = key.toString();
    }

    private static String md5OfBitmap(Bitmap b) throws Exception {
        int w = b.getWidth();
        int h = b.getHeight();
        int[] px = new int[w * h];
        b.getPixels(px, 0, w, 0, 0, w, h);
        byte[] buf = new byte[px.length * 4];
        for (int i = 0; i < px.length; i++) {
            int v = px[i];
            buf[i * 4] = (byte) (v >>> 24);
            buf[i * 4 + 1] = (byte) (v >>> 16);
            buf[i * 4 + 2] = (byte) (v >>> 8);
            buf[i * 4 + 3] = (byte) v;
        }
        MessageDigest md = MessageDigest.getInstance("MD5");
        return hex(md.digest(buf));
    }

    private static double[] gray8(Bitmap src) {
        double[] r = new double[64];
        Bitmap t = Bitmap.createScaledBitmap(src, 8, 8, true);
        int[] px = new int[64];
        t.getPixels(px, 0, 8, 0, 0, 8, 8);
        for (int i = 0; i < 64; i++) {
            int v = px[i];
            int a = (v >>> 24);
            int rr = (v >>> 16) & 0xFF;
            int gg = (v >>> 8) & 0xFF;
            int bb = v & 0xFF;
            // 透明處當白色底，避免透明 GIF 全部變黑
            double lum = (rr + gg + bb) / 3.0;
            lum = lum * (a / 255.0) + 255.0 * (1 - a / 255.0);
            r[i] = lum;
        }
        if (t != src) t.recycle();
        return r;
    }

    private static String hex(byte[] d) {
        StringBuilder sb = new StringBuilder(d.length * 2);
        for (byte b : d) sb.append(String.format("%02x", b));
        return sb.toString();
    }

    // ================= 分組 =================
    public static List<DupGroup> build(List<GifInfo> files, boolean useByte, boolean usePixel,
                                       boolean useNear, int threshold) {
        List<DupGroup> result = new ArrayList<DupGroup>();
        HashSet<GifInfo> used = new HashSet<GifInfo>();

        // 1) 位元完全相同
        if (useByte) {
            Map<String, List<GifInfo>> map = new HashMap<String, List<GifInfo>>();
            for (GifInfo g : files) {
                if (g.sha256 == null) continue;
                String k = g.size + "|" + g.sha256;
                List<GifInfo> list = map.get(k);
                if (list == null) { list = new ArrayList<GifInfo>(); map.put(k, list); }
                list.add(g);
            }
            for (List<GifInfo> list : map.values()) {
                if (list.size() < 2) continue;
                DupGroup dg = new DupGroup();
                dg.kind = "位元完全相同";
                dg.members.addAll(list);
                used.addAll(list);
                result.add(dg);
            }
        }

        // 2) 畫面完全相同（把已判定位元重複的當錨點，重新編碼的併進同一組）
        if (usePixel) {
            Map<GifInfo, DupGroup> owner = new HashMap<GifInfo, DupGroup>();
            for (DupGroup dg : result) for (GifInfo g : dg.members) owner.put(g, dg);

            Map<String, List<GifInfo>> map = new HashMap<String, List<GifInfo>>();
            for (GifInfo g : files) {
                if (g.pixelKey == null) continue;
                List<GifInfo> list = map.get(g.pixelKey);
                if (list == null) { list = new ArrayList<GifInfo>(); map.put(g.pixelKey, list); }
                list.add(g);
            }
            for (List<GifInfo> list : map.values()) {
                if (list.size() < 2) continue;
                DupGroup target = null;
                for (GifInfo g : list) {
                    if (owner.containsKey(g)) { target = owner.get(g); break; }
                }
                if (target != null) {
                    boolean merged = false;
                    for (GifInfo g : list) {
                        if (owner.containsKey(g)) continue;
                        target.members.add(g);
                        owner.put(g, target);
                        used.add(g);
                        merged = true;
                    }
                    if (merged) target.kind = "位元＋畫面重複";
                } else {
                    DupGroup dg = new DupGroup();
                    dg.kind = "畫面完全相同";
                    dg.members.addAll(list);
                    for (GifInfo g : list) { owner.put(g, dg); used.add(g); }
                    result.add(dg);
                }
            }
        }

        // 3) 內容近似（只在尺寸相同的桶裡比，避免 O(n²) 爆炸）
        if (useNear) {
            Map<String, List<GifInfo>> buckets = new HashMap<String, List<GifInfo>>();
            for (GifInfo g : files) {
                if (used.contains(g) || g.thumb == null) continue;
                String k = g.width + "x" + g.height;
                List<GifInfo> list = buckets.get(k);
                if (list == null) { list = new ArrayList<GifInfo>(); buckets.put(k, list); }
                list.add(g);
            }
            for (List<GifInfo> bucket : buckets.values()) {
                List<DupGroup> near = new ArrayList<DupGroup>();
                for (GifInfo g : bucket) {
                    DupGroup best = null;
                    int bestDiff = Integer.MAX_VALUE;
                    for (DupGroup dg : near) {
                        int d = thumbDistance(dg.members.get(0).thumb, g.thumb);
                        if (d < bestDiff) { bestDiff = d; best = dg; }
                    }
                    if (best != null && bestDiff <= threshold) {
                        best.members.add(g);
                    } else {
                        DupGroup dg = new DupGroup();
                        dg.kind = "內容近似";
                        dg.members.add(g);
                        near.add(dg);
                    }
                }
                for (DupGroup dg : near) {
                    if (dg.members.size() < 2) continue;
                    int worst = 0;
                    for (int i = 1; i < dg.members.size(); i++) {
                        worst = Math.max(worst, thumbDistance(dg.members.get(0).thumb, dg.members.get(i).thumb));
                    }
                    dg.similarity = 100 - (int) Math.round(worst / 255.0 * 100);
                    for (GifInfo g : dg.members) used.add(g);
                    result.add(dg);
                }
            }
        }

        Collections.sort(result, new Comparator<DupGroup>() {
            public int compare(DupGroup a, DupGroup b) {
                int byKind = a.kind.compareTo(b.kind);
                if (byKind != 0) return byKind;
                int byCount = b.members.size() - a.members.size();
                if (byCount != 0) return byCount;
                return a.members.get(0).displayName.compareToIgnoreCase(b.members.get(0).displayName);
            }
        });
        return result;
    }

    public static int thumbDistance(double[] a, double[] b) {
        if (a == null || b == null || a.length != b.length) return Integer.MAX_VALUE;
        double sum = 0;
        for (int i = 0; i < a.length; i++) sum += Math.abs(a[i] - b[i]);
        return (int) Math.round(sum / a.length);
    }
}
