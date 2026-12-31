package com.yunghsin.gifdup;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ContentResolver;
import android.content.Intent;
import android.graphics.Movie;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.provider.DocumentsContract;
import android.view.View;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ProgressBar;
import android.widget.SeekBar;
import android.widget.TextView;
import android.widget.Toast;

import java.io.InputStream;
import java.io.OutputStream;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicInteger;

public class MainActivity extends Activity {

    private static final int REQ_PICK = 1001;

    private Button btnPick, btnScan, btnStop, btnBackup, btnDelete, btnUndo;
    private TextView txtFolder, txtHint, txtStats, txtThresh;
    private CheckBox chkSub, chkByte, chkPixel, chkNear;
    private SeekBar seek;
    private ProgressBar bar;
    private ListView list;

    private Uri treeUri;
    private String rootDocId;
    private final List<GifInfo> files = new ArrayList<GifInfo>();
    private List<DupGroup> groups = new ArrayList<DupGroup>();
    private ResultAdapter adapter;

    private volatile boolean cancel;
    private volatile boolean scanning;
    private final Handler ui = new Handler();

    private final List<UndoEntry> undoLog = new ArrayList<UndoEntry>();

    private static class UndoEntry {
        String parentDocId;
        String name;
        Uri backupUri;
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        btnPick = (Button) findViewById(R.id.btnPick);
        btnScan = (Button) findViewById(R.id.btnScan);
        btnStop = (Button) findViewById(R.id.btnStop);
        btnBackup = (Button) findViewById(R.id.btnBackup);
        btnDelete = (Button) findViewById(R.id.btnDelete);
        btnUndo = (Button) findViewById(R.id.btnUndo);
        txtFolder = (TextView) findViewById(R.id.txtFolder);
        txtHint = (TextView) findViewById(R.id.txtHint);
        txtStats = (TextView) findViewById(R.id.txtStats);
        txtThresh = (TextView) findViewById(R.id.txtThresh);
        chkSub = (CheckBox) findViewById(R.id.chkSub);
        chkByte = (CheckBox) findViewById(R.id.chkByte);
        chkPixel = (CheckBox) findViewById(R.id.chkPixel);
        chkNear = (CheckBox) findViewById(R.id.chkNear);
        seek = (SeekBar) findViewById(R.id.seek);
        bar = (ProgressBar) findViewById(R.id.bar);
        list = (ListView) findViewById(R.id.list);

        adapter = new ResultAdapter(this, new ResultAdapter.OnCheckChanged() {
            public void onChanged() { updateStats(); }
        });
        list.setAdapter(adapter);

        btnPick.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) { pickFolder(); }
        });
        btnScan.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) { startScan(); }
        });
        btnStop.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                cancel = true;
                txtHint.setText("正在停止…");
            }
        });
        btnBackup.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) { confirmBackup(); }
        });
        btnDelete.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) { confirmDelete(); }
        });
        btnUndo.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) { doUndo(); }
        });

        chkNear.setOnCheckedChangeListener(new android.widget.CompoundButton.OnCheckedChangeListener() {
            public void onCheckedChanged(android.widget.CompoundButton b, boolean checked) {
                seek.setEnabled(checked);
            }
        });
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            public void onProgressChanged(SeekBar s, int progress, boolean fromUser) {
                txtThresh.setText(String.valueOf(progress + 1));
            }
            public void onStartTrackingTouch(SeekBar s) { }
            public void onStopTrackingTouch(SeekBar s) { }
        });

        list.setOnItemClickListener(new android.widget.AdapterView.OnItemClickListener() {
            public void onItemClick(android.widget.AdapterView<?> parent, View view, int position, long id) {
                Object o = adapter.getItem(position);
                if (o instanceof GifInfo) showPreview((GifInfo) o);
            }
        });

        updateButtons();
        txtThresh.setText(String.valueOf(seek.getProgress() + 1));
    }

    // ================= 選資料夾 =================
    private void pickFolder() {
        Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
        i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION
                | Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
        startActivityForResult(i, REQ_PICK);
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == REQ_PICK && res == RESULT_OK && data != null && data.getData() != null) {
            treeUri = data.getData();
            try {
                getContentResolver().takePersistableUriPermission(treeUri,
                        Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            } catch (Exception e) { }
            try {
                rootDocId = DocumentsContract.getTreeDocumentId(treeUri);
            } catch (Exception e) {
                rootDocId = null;
            }
            txtFolder.setText(prettyTreeName(treeUri));
            startScan();
        }
    }

    private String prettyTreeName(Uri u) {
        String s = u.getLastPathSegment();
        if (s == null) return "已選擇資料夾";
        int p = s.indexOf(':');
        if (p >= 0) s = s.substring(p + 1);
        if (s.length() == 0) s = "根目錄";
        return s;
    }

    // ================= 掃描 =================
    private void startScan() {
        if (scanning) return;
        if (treeUri == null || rootDocId == null) {
            toast("請先選擇資料夾");
            return;
        }
        final boolean needPixel = chkPixel.isChecked() || chkNear.isChecked();
        if (!chkByte.isChecked() && !needPixel) {
            toast("請至少勾選一種比對方式");
            return;
        }
        final boolean useByte = chkByte.isChecked();
        final boolean usePixel = chkPixel.isChecked();
        final boolean useNear = chkNear.isChecked();
        final int thres = seek.getProgress() + 1;
        final boolean recurse = chkSub.isChecked();

        cancel = false;
        scanning = true;
        files.clear();
        groups.clear();
        adapter.clear();
        updateStats();
        updateButtons();
        btnScan.setEnabled(false);
        btnStop.setEnabled(true);
        bar.setProgress(0);
        txtHint.setText("列出檔案中…");

        final ContentResolver cr = getContentResolver();
        new Thread(new Runnable() {
            public void run() {
                List<GifInfo> list0 = Engine.scan(cr, treeUri, recurse, new Engine.Progress() {
                    public void step(int done, int total, String text) {
                        final int d = done;
                        final String t = text;
                        ui.post(new Runnable() {
                            public void run() { txtHint.setText("已找到 " + d + " 個 GIF：" + t); }
                        });
                    }
                });
                files.addAll(list0);
                final int total = files.size();
                if (total == 0) {
                    ui.post(new Runnable() {
                        public void run() {
                            scanning = false;
                            btnScan.setEnabled(true);
                            btnStop.setEnabled(false);
                            txtHint.setText("這個資料夾沒有 GIF。");
                            updateStats();
                        }
                    });
                    return;
                }
                ui.post(new Runnable() {
                    public void run() { txtHint.setText("分析 0 / " + total + " …"); }
                });

                int threads = Math.max(1, Math.min(4, Runtime.getRuntime().availableProcessors()));
                ExecutorService pool = Executors.newFixedThreadPool(threads);
                final AtomicInteger done = new AtomicInteger(0);
                final CountDownLatch latch = new CountDownLatch(files.size());
                for (final GifInfo g : files) {
                    pool.execute(new Runnable() {
                        public void run() {
                            if (!cancel) {
                                Engine.analyze(MainActivity.this, g, needPixel);
                            }
                            final int d = done.incrementAndGet();
                            if (d % 3 == 0 || d == total) {
                                ui.post(new Runnable() {
                                    public void run() {
                                        bar.setProgress(total > 0 ? (int) (d * 100L / total) : 0);
                                        txtHint.setText("分析 " + d + " / " + total + " …");
                                    }
                                });
                            }
                            latch.countDown();
                        }
                    });
                }
                try { latch.await(); } catch (Exception e) { }
                pool.shutdown();

                if (cancel) {
                    ui.post(new Runnable() {
                        public void run() {
                            scanning = false;
                            btnScan.setEnabled(true);
                            btnStop.setEnabled(false);
                            txtHint.setText("已停止。");
                        }
                    });
                    return;
                }

                ui.post(new Runnable() {
                    public void run() { txtHint.setText("比對中…"); }
                });
                final List<DupGroup> gs = Engine.build(files, useByte, usePixel, useNear, thres);

                ui.post(new Runnable() {
                    public void run() {
                        groups = gs;
                        adapter.setData(groups);
                        scanning = false;
                        btnScan.setEnabled(true);
                        btnStop.setEnabled(false);
                        bar.setProgress(100);
                        txtHint.setText("完成。點任一列可預覽。");
                        updateStats();
                        updateButtons();
                    }
                });
            }
        }).start();
    }

    // ================= 統計 =================
    private void updateStats() {
        if (files.isEmpty()) {
            txtStats.setText("尚未掃描");
            updateButtons();
            return;
        }
        long waste = 0;
        int dup = 0;
        for (DupGroup g : groups) { waste += g.wastedBytes(); dup += g.members.size() - 1; }
        int checked = checkedFiles().size();
        txtStats.setText("掃描 " + files.size() + " 個 GIF · " + groups.size() + " 組重複（"
                + dup + " 個多餘）· 可省 " + formatSize(waste) + " · 已勾選 " + checked);
        updateButtons();
    }

    private String formatSize(long b) {
        if (b < 1024) return b + " B";
        if (b < 1048576) return String.format("%.1f KB", b / 1024.0);
        return String.format("%.2f MB", b / 1048576.0);
    }

    private void updateButtons() {
        int n = checkedFiles().size();
        boolean on = n > 0 && !scanning;
        btnBackup.setEnabled(on);
        btnDelete.setEnabled(on);
        btnUndo.setEnabled(!scanning && undoLog.size() > 0);
    }

    private List<GifInfo> checkedFiles() {
        List<GifInfo> out = new ArrayList<GifInfo>();
        for (GifInfo g : files) if (g.checked) out.add(g);
        return out;
    }

    // ================= 預覽 =================
    private void showPreview(final GifInfo g) {
        final MovieView mv = new MovieView(this);
        int px = (int) (getResources().getDisplayMetrics().density * 260);
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.addView(mv, new LinearLayout.LayoutParams(px, px));
        TextView tv = new TextView(this);
        tv.setText(g.displayName + "\n" + g.sizeText() + " · " + g.dimText() + " · " + g.frameText());
        tv.setTextSize(12);
        tv.setPadding(0, (int) (8 * getResources().getDisplayMetrics().density), 0, 0);
        box.addView(tv);

        new AlertDialog.Builder(this)
                .setTitle("預覽")
                .setView(box)
                .setPositiveButton("關閉", null)
                .show();

        new Thread(new Runnable() {
            public void run() {
                try {
                    InputStream in = getContentResolver().openInputStream(g.uri);
                    java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream();
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = in.read(buf)) > 0) bos.write(buf, 0, n);
                    in.close();
                    byte[] data = bos.toByteArray();
                    final Movie m = Movie.decodeByteArray(data, 0, data.length);
                    ui.post(new Runnable() {
                        public void run() {
                            if (m != null) mv.setMovie(m);
                        }
                    });
                } catch (Throwable t) { }
            }
        }).start();
    }

    // ================= 移到備份 =================
    private void confirmBackup() {
        final List<GifInfo> sel = checkedFiles();
        if (sel.isEmpty()) return;
        long bytes = 0;
        for (GifInfo g : sel) bytes += g.size;
        new AlertDialog.Builder(this)
                .setTitle("移到備份資料夾")
                .setMessage("把 " + sel.size() + " 個重複 GIF（" + formatSize(bytes) + "）移到「"
                        + "GIF_重複備份_…」？\n\n這個動作可以用「復原」搬回來。")
                .setPositiveButton("開始", new android.content.DialogInterface.OnClickListener() {
                    public void onClick(android.content.DialogInterface d, int w) { runBackup(sel); }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void runBackup(final List<GifInfo> sel) {
        txtHint.setText("搬移中…");
        btnBackup.setEnabled(false);
        btnDelete.setEnabled(false);
        final ContentResolver cr = getContentResolver();
        new Thread(new Runnable() {
            public void run() {
                int ok = 0;
                String err = null;
                try {
                    Uri rootDoc = DocumentsContract.buildDocumentUriUsingTree(treeUri, rootDocId);
                    String dirName = "GIF_重複備份_" + new java.text.SimpleDateFormat("yyyyMMdd-HHmmss")
                            .format(new java.util.Date());
                    Uri backupDir = DocumentsContract.createDocument(cr, rootDoc,
                            DocumentsContract.Document.MIME_TYPE_DIR, dirName);
                    if (backupDir == null) throw new Exception("無法建立備份資料夾");

                    Set<String> usedNames = new HashSet<String>();
                    for (GifInfo g : sel) {
                        try {
                            String target = uniqueName(usedNames, g.name);
                            Uri dst = DocumentsContract.createDocument(cr, backupDir, "image/gif", target);
                            if (dst == null) continue;
                            copy(cr, g.uri, dst);
                            DocumentsContract.deleteDocument(cr, g.uri);
                            UndoEntry e = new UndoEntry();
                            e.parentDocId = g.parentDocId;
                            e.name = g.name;
                            e.backupUri = dst;
                            undoLog.add(e);
                            usedNames.add(target);
                            ok++;
                        } catch (Exception ex) {
                            err = ex.getMessage();
                        }
                    }
                } catch (Exception ex) {
                    err = ex.getMessage();
                }
                final int n = ok;
                final String e2 = err;
                ui.post(new Runnable() {
                    public void run() {
                        txtHint.setText("已移到備份：" + n + " 個" + (e2 != null ? "（" + e2 + "）" : ""));
                        pruneMissing();
                        updateStats();
                        updateButtons();
                    }
                });
            }
        }).start();
    }

    private String uniqueName(Set<String> used, String name) {
        if (!used.contains(name.toLowerCase())) return name;
        String stem = name;
        String ext = "";
        int dot = name.lastIndexOf('.');
        if (dot > 0) { stem = name.substring(0, dot); ext = name.substring(dot); }
        int i = 2;
        while (true) {
            String cand = stem + "_" + i + ext;
            if (!used.contains(cand.toLowerCase())) return cand;
            i++;
        }
    }

    private void copy(ContentResolver cr, Uri src, Uri dst) throws Exception {
        InputStream in = cr.openInputStream(src);
        OutputStream os = cr.openOutputStream(dst, "w");
        if (in == null || os == null) throw new Exception("無法開啟串流");
        try {
            byte[] buf = new byte[65536];
            int n;
            while ((n = in.read(buf)) > 0) os.write(buf, 0, n);
            os.flush();
        } finally {
            try { in.close(); } catch (Exception e) { }
            try { os.close(); } catch (Exception e) { }
        }
    }

    // ================= 刪除 =================
    private void confirmDelete() {
        final List<GifInfo> sel = checkedFiles();
        if (sel.isEmpty()) return;
        long bytes = 0;
        for (GifInfo g : sel) bytes += g.size;
        new AlertDialog.Builder(this)
                .setTitle("刪除")
                .setMessage("要刪除 " + sel.size() + " 個重複 GIF（" + formatSize(bytes) + "）？\n\n"
                        + "刪除後無法用「復原」還原（Android 沒有資源回收筒）。")
                .setPositiveButton("刪除", new android.content.DialogInterface.OnClickListener() {
                    public void onClick(android.content.DialogInterface d, int w) { runDelete(sel); }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void runDelete(final List<GifInfo> sel) {
        txtHint.setText("刪除中…");
        final ContentResolver cr = getContentResolver();
        new Thread(new Runnable() {
            public void run() {
                int ok = 0;
                for (GifInfo g : sel) {
                    try {
                        if (DocumentsContract.deleteDocument(cr, g.uri)) ok++;
                    } catch (Exception e) { }
                }
                final int n = ok;
                ui.post(new Runnable() {
                    public void run() {
                        txtHint.setText("已刪除 " + n + " 個檔案");
                        pruneMissing();
                        updateStats();
                        updateButtons();
                    }
                });
            }
        }).start();
    }

    /** 把已經被刪除／搬走的項目從清單移除，並清掉不足兩項的組 */
    private void pruneMissing() {
        ContentResolver cr = getContentResolver();
        for (int i = files.size() - 1; i >= 0; i--) {
            GifInfo g = files.get(i);
            boolean exists = true;
            try {
                android.database.Cursor c = cr.query(g.uri, new String[] {
                        DocumentsContract.Document.COLUMN_DOCUMENT_ID }, null, null, null);
                if (c != null) { exists = c.getCount() > 0; c.close(); } else exists = false;
            } catch (Exception e) { exists = false; }
            if (!exists) files.remove(i);
        }

        Map<GifInfo, DupGroup> owner = new HashMap<GifInfo, DupGroup>();
        for (DupGroup g : groups) for (GifInfo m : g.members) owner.put(m, g);
        for (int i = groups.size() - 1; i >= 0; i--) {
            DupGroup g = groups.get(i);
            for (int k = g.members.size() - 1; k >= 0; k--) {
                if (!files.contains(g.members.get(k))) g.members.remove(k);
            }
            if (g.members.size() < 2) groups.remove(i);
        }
        adapter.setData(groups);
    }

    // ================= 復原 =================
    private void doUndo() {
        if (undoLog.isEmpty()) { toast("沒有可復原的動作"); return; }
        txtHint.setText("復原中…");
        btnUndo.setEnabled(false);
        final ContentResolver cr = getContentResolver();
        new Thread(new Runnable() {
            public void run() {
                int ok = 0;
                for (int i = undoLog.size() - 1; i >= 0; i--) {
                    UndoEntry e = undoLog.get(i);
                    try {
                        Uri parent = DocumentsContract.buildDocumentUriUsingTree(treeUri, e.parentDocId);
                        Uri dst = DocumentsContract.createDocument(cr, parent, "image/gif", e.name);
                        if (dst == null) continue;
                        copy(cr, e.backupUri, dst);
                        DocumentsContract.deleteDocument(cr, e.backupUri);
                        ok++;
                    } catch (Exception ex) { }
                }
                undoLog.clear();
                final int n = ok;
                ui.post(new Runnable() {
                    public void run() {
                        txtHint.setText("已復原 " + n + " 個檔案，請重新掃描確認。");
                        updateButtons();
                        startScan();
                    }
                });
            }
        }).start();
    }

    private void toast(String s) {
        Toast.makeText(this, s, Toast.LENGTH_SHORT).show();
    }

    @Override
    public void onBackPressed() {
        if (scanning) { cancel = true; return; }
        super.onBackPressed();
    }
}
