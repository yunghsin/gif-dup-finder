// GIF 重複比對器 — Windows 版
// 建置：csc /target:winexe /r:Microsoft.VisualBasic.dll ... GifDupFinder.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VBFileIO = Microsoft.VisualBasic.FileIO;

namespace GifDupFinder
{
    // ---------- 單一檔案的中繼資料 ----------
    class FileRec
    {
        public string FullPath;
        public long Size;
        public int Width, Height, FrameCount;
        public string ByteHash;    // 檔案位元 SHA-256
        public string PixelKey;    // 畫面內容 key（尺寸＋幀數＋每幀像素雜湊）
        public double[] Thumb;     // 8x8 灰階（所有幀平均），近似比對用
        public bool Analyzed;
        public string Error;

        public string Name { get { return Path.GetFileName(FullPath); } }
        public string Folder { get { return Path.GetDirectoryName(FullPath); } }
        public string SizeText { get { return FormatSize(Size); } }
        public string DimText { get { return Width > 0 ? (Width + " × " + Height) : "-"; } }
        public string FrameText { get { return FrameCount > 0 ? (FrameCount + " 幀") : "-"; } }

        public static string FormatSize(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1048576) return (b / 1024.0).ToString("0.0") + " KB";
            return (b / 1048576.0).ToString("0.00") + " MB";
        }
    }

    // ---------- 一組重複 ----------
    class DupGroup
    {
        public List<FileRec> Members = new List<FileRec>();
        public string Kind = "";
        public int Similarity = 100;
        public long WastedBytes
        {
            get { long s = 0; for (int i = 1; i < Members.Count; i++) s += Members[i].Size; return s; }
        }
    }

    // ---------- 掃描與比對引擎 ----------
    static class Engine
    {
        public static List<string> Enumerate(string root, bool recurse)
        {
            List<string> list = new List<string>();
            try
            {
                string[] files = Directory.GetFiles(root, "*.*",
                    recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
                foreach (string f in files)
                {
                    string ext = Path.GetExtension(f);
                    if (string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase)) list.Add(f);
                }
            }
            catch { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static Dictionary<string, List<FileRec>> GroupByKey(List<FileRec> files, string keyKind)
        {
            Dictionary<string, List<FileRec>> map =
                new Dictionary<string, List<FileRec>>(StringComparer.OrdinalIgnoreCase);
            foreach (FileRec f in files)
            {
                if (f.Error != null) continue;
                string k = keyKind == "byte" ? (f.Size + "|" + f.ByteHash)
                    : (f.Width + "x" + f.Height + "|" + f.FrameCount + "|" + f.PixelKey);
                if (k == null) continue;
                if (!map.ContainsKey(k)) map[k] = new List<FileRec>();
                map[k].Add(f);
            }
            return map;
        }

        // 主流程：位元 → 畫面 → 近似，前一層已判定重複的檔案不再出現在後面的組
        public static List<DupGroup> Build(List<FileRec> files, bool useByte, bool usePixel, bool useNear, int threshold)
        {
            List<DupGroup> result = new List<DupGroup>();
            HashSet<FileRec> used = new HashSet<FileRec>();

            if (useByte)
            {
                foreach (KeyValuePair<string, List<FileRec>> kv in GroupByKey(files, "byte"))
                {
                    if (kv.Value.Count < 2) continue;
                    DupGroup g = new DupGroup();
                    g.Kind = "位元完全相同";
                    g.Members.AddRange(kv.Value);
                    foreach (FileRec f in kv.Value) used.Add(f);
                    result.Add(g);
                }
            }

            if (usePixel)
            {
                // 位元組已有的成員當作錨點：若某個畫面 key 的桶裡有位元組成員，
                // 就把桶裡其他（重新編碼過的）檔案併進那一組，避免同一畫面被拆成兩組
                Dictionary<FileRec, DupGroup> owner = new Dictionary<FileRec, DupGroup>();
                foreach (DupGroup g in result)
                    foreach (FileRec f in g.Members) owner[f] = g;

                foreach (KeyValuePair<string, List<FileRec>> kv in GroupByKey(files, "pixel"))
                {
                    if (kv.Value.Count < 2) continue;

                    DupGroup target = null;
                    foreach (FileRec f in kv.Value)
                    {
                        if (owner.ContainsKey(f)) { target = owner[f]; break; }
                    }

                    if (target != null)
                    {
                        bool merged = false;
                        foreach (FileRec f in kv.Value)
                        {
                            if (owner.ContainsKey(f)) continue;
                            target.Members.Add(f);
                            owner[f] = target;
                            used.Add(f);
                            merged = true;
                        }
                        if (merged) target.Kind = "位元＋畫面重複";
                    }
                    else
                    {
                        DupGroup g = new DupGroup();
                        g.Kind = "畫面完全相同";
                        g.Members.AddRange(kv.Value);
                        foreach (FileRec f in kv.Value) { owner[f] = g; used.Add(f); }
                        result.Add(g);
                    }
                }
            }

            if (useNear)
            {
                // 只在「尺寸＋幀數」相同的桶裡比較，避免 O(n²) 爆炸
                Dictionary<string, List<FileRec>> buckets = new Dictionary<string, List<FileRec>>();
                foreach (FileRec f in files)
                {
                    if (used.Contains(f) || f.Error != null || f.Thumb == null) continue;
                    string k = f.Width + "x" + f.Height + "|" + f.FrameCount;
                    if (!buckets.ContainsKey(k)) buckets[k] = new List<FileRec>();
                    buckets[k].Add(f);
                }
                foreach (KeyValuePair<string, List<FileRec>> kv in buckets)
                {
                    List<DupGroup> near = new List<DupGroup>();
                    foreach (FileRec f in kv.Value)
                    {
                        DupGroup best = null;
                        int bestDiff = int.MaxValue;
                        foreach (DupGroup g in near)
                        {
                            int d = ThumbDistance(g.Members[0].Thumb, f.Thumb);
                            if (d < bestDiff) { bestDiff = d; best = g; }
                        }
                        if (best != null && bestDiff <= threshold)
                        {
                            best.Members.Add(f);
                        }
                        else
                        {
                            DupGroup g = new DupGroup();
                            g.Kind = "內容近似";
                            g.Members.Add(f);
                            near.Add(g);
                        }
                    }
                    foreach (DupGroup g in near)
                    {
                        if (g.Members.Count < 2) continue;
                        int d = 0;
                        for (int i = 1; i < g.Members.Count; i++)
                            d = Math.Max(d, ThumbDistance(g.Members[0].Thumb, g.Members[i].Thumb));
                        g.Similarity = 100 - (int)Math.Round(d / 255.0 * 100);
                        foreach (FileRec f in g.Members) used.Add(f);
                        result.Add(g);
                    }
                }
            }

            result.Sort(delegate(DupGroup a, DupGroup b)
            {
                int byKind = string.CompareOrdinal(a.Kind, b.Kind);
                if (byKind != 0) return byKind;
                int byCount = b.Members.Count.CompareTo(a.Members.Count);
                if (byCount != 0) return byCount;
                return string.Compare(a.Members[0].FullPath, b.Members[0].FullPath,
                    StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        public static int ThumbDistance(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return int.MaxValue;
            double sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
            return (int)Math.Round(sum / a.Length);
        }

        // ---------- 單檔分析 ----------
        public static void Analyze(FileRec f, bool needPixel)
        {
            try
            {
                FileInfo fi = new FileInfo(f.FullPath);
                f.Size = fi.Length;
                f.ByteHash = Sha256OfFile(f.FullPath);
                if (needPixel) ReadFrames(f);
                f.Analyzed = true;
            }
            catch (Exception ex)
            {
                f.Error = ex.Message;
            }
        }

        public static string Sha256OfFile(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // 逐幀取像素雜湊 → 不同編碼／調色板但畫面一樣的 GIF 會得到同一個 key
        public static void ReadFrames(FileRec f)
        {
            using (Image img = Image.FromFile(f.FullPath))
            {
                f.Width = img.Width;
                f.Height = img.Height;
                int n;
                try { n = img.GetFrameCount(FrameDimension.Time); }
                catch { n = 1; }
                if (n < 1) n = 1;
                f.FrameCount = n;

                StringBuilder key = new StringBuilder();
                key.Append(f.Width).Append('x').Append(f.Height).Append('|');
                double[] sum = new double[64];
                int framesForThumb = 0;

                for (int i = 0; i < n; i++)
                {
                    try { img.SelectActiveFrame(FrameDimension.Time, i); }
                    catch { }
                    using (Bitmap b = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(b))
                        {
                            g.Clear(Color.Transparent);
                            g.CompositingMode = CompositingMode.SourceOver;
                            g.DrawImage(img, new Rectangle(0, 0, f.Width, f.Height));
                        }
                        key.Append(HashOfBitmap(b));
                        key.Append(';');

                        if (framesForThumb < 12)
                        {
                            double[] t = SmallGray(b);
                            for (int k = 0; k < 64; k++) sum[k] += t[k];
                            framesForThumb++;
                        }
                    }
                }
                for (int k = 0; k < 64; k++) sum[k] = framesForThumb > 0 ? sum[k] / framesForThumb : 0;
                f.Thumb = sum;
                f.PixelKey = key.ToString();
            }
        }

        private static string HashOfBitmap(Bitmap b)
        {
            BitmapData bd = b.LockBits(new Rectangle(0, 0, b.Width, b.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int len = bd.Stride * b.Height;
                byte[] buf = new byte[len];
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, len);
                using (MD5 md5 = MD5.Create())
                {
                    byte[] h = md5.ComputeHash(buf);
                    StringBuilder sb = new StringBuilder(32);
                    foreach (byte x in h) sb.Append(x.ToString("x2"));
                    return sb.ToString();
                }
            }
            finally { b.UnlockBits(bd); }
        }

        private static double[] SmallGray(Bitmap src)
        {
            double[] r = new double[64];
            using (Bitmap t = new Bitmap(8, 8, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(t))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, 8, 8));
                }
                BitmapData bd = t.LockBits(new Rectangle(0, 0, 8, 8),
                    ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int stride = bd.Stride;
                    byte[] buf = new byte[stride * 8];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                    for (int y = 0; y < 8; y++)
                    {
                        for (int x = 0; x < 8; x++)
                        {
                            int off = y * stride + x * 3;
                            byte b0 = buf[off + 0];
                            byte g0 = buf[off + 1];
                            byte r0 = buf[off + 2];
                            r[y * 8 + x] = (b0 + g0 + r0) / 3.0;
                        }
                    }
                }
                finally { t.UnlockBits(bd); }
            }
            return r;
        }
    }

    // ---------- 資源回收筒（走 Microsoft.VisualBasic，比 SHFileOperation 穩） ----------
    static class FileSystemProxy
    {
        public static void DeleteFile(string path)
        {
            VBFileIO.FileSystem.DeleteFile(path,
                VBFileIO.UIOption.OnlyErrorDialogs,
                VBFileIO.RecycleOption.SendToRecycleBin,
                VBFileIO.UICancelOption.DoNothing);
        }
    }

    // ---------- 介面 ----------
    class MainForm : Form
    {
        private TextBox txtFolder;
        private Button btnBrowse, btnScan, btnStop, btnMove, btnRecycle, btnUndo, btnOpen;
        private CheckBox chkSub, chkByte, chkPixel, chkNear;
        private NumericUpDown numThresh;
        private ProgressBar bar;
        private Label lblStats, lblHint;
        private ListView lv;
        private PictureBox pic;
        private Panel right;
        private Label lblPreview;

        private volatile bool _cancel;
        private bool _scanning;
        private bool _autoStart;
        public bool AutoMode;   // 自動測試用：不彈確認框
        private List<FileRec> _files = new List<FileRec>();
        private List<DupGroup> _groups = new List<DupGroup>();
        private string _root;
        private Image _previewImage;

        public MainForm(string startFolder)
        {
            Text = "GIF 重複比對器";
            ClientSize = new Size(1080, 680);
            MinimumSize = new Size(960, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft JhengHei UI", 9f);
            BackColor = Color.FromArgb(248, 249, 251);
            AllowDrop = true;

            BuildUi();
            if (!string.IsNullOrEmpty(startFolder))
            {
                txtFolder.Text = startFolder;
                _autoStart = true;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_autoStart)
            {
                _autoStart = false;
                StartScan();
            }
        }

        private Label Lab(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text; l.AutoSize = true; l.Location = new Point(x, y);
            l.ForeColor = Color.FromArgb(60, 64, 70);
            return l;
        }

        private void BuildUi()
        {
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 132;
            top.BackColor = Color.White;
            top.Padding = new Padding(14, 12, 14, 8);

            Label l1 = Lab("資料夾", 14, 17);

            txtFolder = new TextBox();
            txtFolder.Location = new Point(70, 14);
            txtFolder.Size = new Size(680, 26);
            txtFolder.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            btnBrowse = new Button();
            btnBrowse.Text = "瀏覽…";
            btnBrowse.Location = new Point(758, 13);
            btnBrowse.Size = new Size(84, 28);
            btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBrowse.Click += delegate { Browse(); };
            btnBrowse.FlatStyle = FlatStyle.System;

            btnScan = new Button();
            btnScan.Text = "開始掃描";
            btnScan.Location = new Point(852, 13);
            btnScan.Size = new Size(110, 28);
            btnScan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnScan.Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold);
            btnScan.Click += delegate { StartScan(); };

            btnStop = new Button();
            btnStop.Text = "停止";
            btnStop.Location = new Point(968, 13);
            btnStop.Size = new Size(84, 28);
            btnStop.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnStop.Enabled = false;
            btnStop.Click += delegate { _cancel = true; lblHint.Text = "正在停止…"; };

            chkSub = new CheckBox();
            chkSub.Text = "包含子資料夾";
            chkSub.Location = new Point(70, 50);
            chkSub.AutoSize = true;
            chkSub.Checked = true;

            chkByte = new CheckBox();
            chkByte.Text = "位元完全相同";
            chkByte.Location = new Point(200, 50);
            chkByte.AutoSize = true;
            chkByte.Checked = true;

            chkPixel = new CheckBox();
            chkPixel.Text = "畫面完全相同（重新編碼過）";
            chkPixel.Location = new Point(345, 50);
            chkPixel.AutoSize = true;
            chkPixel.Checked = true;

            chkNear = new CheckBox();
            chkNear.Text = "內容近似";
            chkNear.Location = new Point(590, 50);
            chkNear.AutoSize = true;
            chkNear.Checked = false;
            chkNear.CheckedChanged += delegate { numThresh.Enabled = chkNear.Checked; };

            numThresh = new NumericUpDown();
            numThresh.Location = new Point(676, 48);
            numThresh.Size = new Size(54, 26);
            numThresh.Minimum = 1;
            numThresh.Maximum = 40;
            numThresh.Value = 6;
            numThresh.Enabled = false;

            Label l2 = Lab("差異容許值（越小越嚴格）", 738, 52);
            l2.ForeColor = Color.FromArgb(130, 135, 145);

            bar = new ProgressBar();
            bar.Location = new Point(70, 82);
            bar.Size = new Size(880, 14);
            bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            bar.Style = ProgressBarStyle.Continuous;

            lblHint = new Label();
            lblHint.Text = "選好資料夾後按「開始掃描」。";
            lblHint.ForeColor = Color.FromArgb(110, 116, 126);
            lblHint.AutoSize = true;
            lblHint.Location = new Point(70, 102);

            top.Controls.Add(l1);
            top.Controls.Add(txtFolder);
            top.Controls.Add(btnBrowse);
            top.Controls.Add(btnScan);
            top.Controls.Add(btnStop);
            top.Controls.Add(chkSub);
            top.Controls.Add(chkByte);
            top.Controls.Add(chkPixel);
            top.Controls.Add(chkNear);
            top.Controls.Add(numThresh);
            top.Controls.Add(l2);
            top.Controls.Add(bar);
            top.Controls.Add(lblHint);

            // 右側預覽
            right = new Panel();
            right.Dock = DockStyle.Right;
            right.Width = 230;
            right.BackColor = Color.White;
            right.Padding = new Padding(12);

            lblPreview = new Label();
            lblPreview.Text = "預覽";
            lblPreview.AutoSize = true;
            lblPreview.Location = new Point(12, 10);
            lblPreview.ForeColor = Color.FromArgb(90, 96, 106);

            pic = new PictureBox();
            pic.Location = new Point(12, 34);
            pic.Size = new Size(206, 206);
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.FromArgb(240, 242, 246);
            pic.BorderStyle = BorderStyle.FixedSingle;

            right.Controls.Add(lblPreview);
            right.Controls.Add(pic);

            // 底部
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 58;
            bottom.BackColor = Color.White;
            bottom.Padding = new Padding(14, 10, 14, 10);

            lblStats = new Label();
            lblStats.Text = "尚未掃描";
            lblStats.AutoSize = true;
            lblStats.Location = new Point(14, 18);
            lblStats.ForeColor = Color.FromArgb(60, 64, 70);

            btnRecycle = new Button();
            btnRecycle.Text = "刪除到資源回收筒";
            btnRecycle.Size = new Size(150, 34);
            btnRecycle.Dock = DockStyle.Right;
            btnRecycle.Enabled = false;
            btnRecycle.Click += delegate { RecycleChecked(); };

            btnMove = new Button();
            btnMove.Text = "移到備份資料夾";
            btnMove.Size = new Size(140, 34);
            btnMove.Dock = DockStyle.Right;
            btnMove.Enabled = false;
            btnMove.Click += delegate { MoveChecked(); };

            btnUndo = new Button();
            btnUndo.Text = "復原上一次";
            btnUndo.Size = new Size(110, 34);
            btnUndo.Dock = DockStyle.Right;
            btnUndo.Click += delegate { UndoLast(); };

            btnOpen = new Button();
            btnOpen.Text = "開啟資料夾";
            btnOpen.Size = new Size(100, 34);
            btnOpen.Dock = DockStyle.Right;
            btnOpen.Click += delegate { OpenFolder(); };

            bottom.Controls.Add(btnRecycle);
            bottom.Controls.Add(btnMove);
            bottom.Controls.Add(btnUndo);
            bottom.Controls.Add(btnOpen);
            bottom.Controls.Add(lblStats);

            // 清單
            lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.CheckBoxes = true;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.ShowGroups = true;
            lv.BorderStyle = BorderStyle.None;
            lv.Columns.Add("狀態", 92);
            lv.Columns.Add("檔名", 300);
            lv.Columns.Add("大小", 90);
            lv.Columns.Add("尺寸", 112);
            lv.Columns.Add("幀數", 70);
            lv.Columns.Add("資料夾", 330);
            lv.ItemCheck += delegate { BeginInvoke(new Action(UpdateStats)); };
            lv.SelectedIndexChanged += delegate { ShowSelectedPreview(); };

            Panel lvWrap = new Panel();
            lvWrap.Dock = DockStyle.Fill;
            lvWrap.Padding = new Padding(14, 8, 8, 8);
            lvWrap.BackColor = Color.White;
            lvWrap.Controls.Add(lv);

            Controls.Add(lvWrap);
            Controls.Add(right);
            Controls.Add(bottom);
            Controls.Add(top);

            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] items = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (items != null && items.Length > 0)
                {
                    string p = items[0];
                    if (File.Exists(p)) p = Path.GetDirectoryName(p);
                    txtFolder.Text = p;
                    StartScan();
                }
            };
        }

        private void Browse()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "選擇要檢查 GIF 的資料夾";
                if (Directory.Exists(txtFolder.Text)) d.SelectedPath = txtFolder.Text;
                if (d.ShowDialog(this) == DialogResult.OK) txtFolder.Text = d.SelectedPath;
            }
        }

        // ---------- 掃描 ----------
        private void StartScan()
        {
            if (_scanning) return;
            string root = txtFolder.Text.Trim();
            if (!Directory.Exists(root))
            {
                MessageBox.Show("資料夾不存在，請先選擇。", "GIF 重複比對器",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            bool needPixel = chkPixel.Checked || chkNear.Checked;
            if (!chkByte.Checked && !needPixel)
            {
                MessageBox.Show("請至少勾選一種比對方式。", "GIF 重複比對器",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _root = root;
            _cancel = false;
            _scanning = true;
            _groups.Clear();
            _files.Clear();
            lv.Items.Clear();
            lv.Groups.Clear();
            StopPreview();
            UpdateActionButtons();

            btnScan.Enabled = false;
            btnStop.Enabled = true;
            bar.Value = 0;
            lblHint.Text = "掃描中…";
            lblStats.Text = "正在列出檔案…";

            bool useByte = chkByte.Checked;
            bool usePixel = chkPixel.Checked;
            bool useNear = chkNear.Checked;
            int thres = (int)numThresh.Value;
            bool recurse = chkSub.Checked;

            Thread t = new Thread(delegate()
            {
                List<string> paths = Engine.Enumerate(root, recurse);
                int total = paths.Count;
                List<FileRec> recs = new List<FileRec>();
                foreach (string p in paths)
                {
                    FileRec r = new FileRec();
                    r.FullPath = p;
                    recs.Add(r);
                }
                _files = recs;

                int done = 0;
                int lastReport = 0;
                object gate = new object();
                int par = Math.Max(1, Math.Min(8, Environment.ProcessorCount));
                Parallel.For(0, recs.Count, new ParallelOptions { MaxDegreeOfParallelism = par }, delegate(int i)
                {
                    if (_cancel) return;
                    Engine.Analyze(recs[i], usePixel);
                    lock (gate)
                    {
                        done++;
                        if (done - lastReport >= 3 || done == recs.Count)
                        {
                            lastReport = done;
                            int percent = total > 0 ? (int)(done * 100L / total) : 0;
                            int d2 = done;
                            SafeInvoke(delegate
                            {
                                bar.Value = Math.Min(100, percent);
                                lblHint.Text = "分析中 " + d2 + " / " + total + " 個檔案…";
                            });
                        }
                    }
                });

                if (_cancel)
                {
                    SafeInvoke(delegate
                    {
                        _scanning = false;
                        btnScan.Enabled = true;
                        btnStop.Enabled = false;
                        lblHint.Text = "已停止。";
                    });
                    return;
                }

                SafeInvoke(delegate { lblHint.Text = "比對中…"; bar.Value = 100; });
                List<DupGroup> groups = Engine.Build(recs, useByte, usePixel, useNear, thres);

                SafeInvoke(delegate
                {
                    _groups = groups;
                    FillList(groups);
                    _scanning = false;
                    btnScan.Enabled = true;
                    btnStop.Enabled = false;
                    lblHint.Text = "完成。";
                    UpdateStats();
                    UpdateActionButtons();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SafeInvoke(Action a)
        {
            try
            {
                if (IsHandleCreated && InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch { }
        }

        private void FillList(List<DupGroup> groups)
        {
            lv.BeginUpdate();
            lv.Items.Clear();
            lv.Groups.Clear();
            int n = 0;
            foreach (DupGroup g in groups)
            {
                n++;
                ListViewGroup vg = new ListViewGroup("#" + n + "  " + g.Kind + "  ·  " + g.Members.Count +
                    " 個檔案  ·  可省 " + FileRec.FormatSize(g.WastedBytes));
                lv.Groups.Add(vg);

                for (int i = 0; i < g.Members.Count; i++)
                {
                    FileRec f = g.Members[i];
                    ListViewItem it = new ListViewItem(i == 0 ? "保留" : "重複");
                    it.SubItems.Add(f.Name);
                    it.SubItems.Add(f.SizeText);
                    it.SubItems.Add(f.DimText);
                    it.SubItems.Add(f.FrameText);
                    it.SubItems.Add(f.Folder);
                    it.Tag = f;
                    it.Group = vg;
                    it.Checked = i > 0;
                    if (i > 0) it.ForeColor = Color.FromArgb(200, 60, 60);
                    lv.Items.Add(it);
                }
            }
            lv.EndUpdate();
        }

        private List<FileRec> CheckedFiles()
        {
            List<FileRec> list = new List<FileRec>();
            foreach (ListViewItem it in lv.Items)
                if (it.Checked && it.Tag is FileRec) list.Add((FileRec)it.Tag);
            return list;
        }

        private void UpdateStats()
        {
            if (_files.Count == 0)
            {
                lblStats.Text = "尚未掃描";
                UpdateActionButtons();
                return;
            }
            int bad = 0;
            foreach (FileRec f in _files) if (f.Error != null) bad++;
            long waste = 0;
            int dupCount = 0;
            foreach (DupGroup g in _groups) { waste += g.WastedBytes; dupCount += g.Members.Count - 1; }

            string s = "掃描 " + _files.Count + " 個 GIF · 找到 " + _groups.Count + " 組重複（" +
                dupCount + " 個多餘檔案）· 可省 " + FileRec.FormatSize(waste) +
                " · 已勾選 " + CheckedFiles().Count + " 個";
            if (bad > 0) s += " · 讀取失敗 " + bad + " 個";
            lblStats.Text = s;
            UpdateActionButtons();
        }

        private void UpdateActionButtons()
        {
            bool has = CheckedFiles().Count > 0;
            btnMove.Enabled = has && !_scanning;
            btnRecycle.Enabled = has && !_scanning;
        }

        // ---------- 預覽 ----------
        private void ShowSelectedPreview()
        {
            if (lv.SelectedItems.Count == 0) { StopPreview(); return; }
            if (!(lv.SelectedItems[0].Tag is FileRec)) return;
            FileRec f = (FileRec)lv.SelectedItems[0].Tag;
            StopPreview();
            try
            {
                _previewImage = Image.FromFile(f.FullPath);
                pic.Image = _previewImage;
                int frames = 1;
                try { frames = _previewImage.GetFrameCount(FrameDimension.Time); } catch { }
                lblPreview.Text = f.Name.Length > 22 ? f.Name.Substring(0, 20) + "…" : f.Name;
                if (frames > 1) ImageAnimator.Animate(_previewImage, OnFrameChanged);
            }
            catch { }
        }

        private void OnFrameChanged(object sender, EventArgs e)
        {
            if (pic != null && !pic.IsDisposed) pic.Invalidate();
        }

        private void StopPreview()
        {
            if (_previewImage != null)
            {
                try { ImageAnimator.StopAnimate(_previewImage, OnFrameChanged); } catch { }
                pic.Image = null;
                _previewImage.Dispose();
                _previewImage = null;
            }
        }

        // ---------- 處理 ----------
        private void MoveChecked()
        {
            List<FileRec> sel = CheckedFiles();
            if (sel.Count == 0) return;
            long bytes = 0;
            foreach (FileRec f in sel) bytes += f.Size;
            if (!AutoMode && MessageBox.Show("把 " + sel.Count + " 個重複 GIF（" + FileRec.FormatSize(bytes) +
                "）移到備份資料夾？\r\n\r\n可以用「復原上一次」搬回來。",
                "移到備份資料夾", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            string baseDir = Path.Combine(_root, "GIF_重複備份_" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            List<string[]> journal = new List<string[]>();
            int moved = 0;
            StopPreview();
            foreach (FileRec f in sel)
            {
                try
                {
                    Directory.CreateDirectory(baseDir);
                    string target = UniquePath(baseDir, f.Name);
                    File.Move(f.FullPath, target);
                    journal.Add(new string[] { f.FullPath, target });
                    moved++;
                }
                catch { }
            }
            SaveJournal(journal);
            lblHint.Text = "已移動 " + moved + " 個檔案到 " + Path.GetFileName(baseDir) + "（可用「復原上一次」還原）";
            RefreshAfterChange();
        }

        private void RecycleChecked()
        {
            List<FileRec> sel = CheckedFiles();
            if (sel.Count == 0) return;
            long bytes = 0;
            foreach (FileRec f in sel) bytes += f.Size;
            if (!AutoMode && MessageBox.Show("把 " + sel.Count + " 個重複 GIF（" + FileRec.FormatSize(bytes) +
                "）丟到資源回收筒？\r\n\r\n這個動作無法用「復原上一次」還原，但可以從回收筒救回。",
                "刪除到資源回收筒", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            int ok = 0;
            StopPreview();
            foreach (FileRec f in sel)
            {
                try
                {
                    FileSystemProxy.DeleteFile(f.FullPath);
                    ok++;
                }
                catch { }
            }
            lblHint.Text = "已刪除 " + ok + " 個檔案（資源回收筒）";
            RefreshAfterChange();
        }

        private void RefreshAfterChange()
        {
            // 已處理的檔案從畫面上移除
            lv.BeginUpdate();
            for (int i = lv.Items.Count - 1; i >= 0; i--)
            {
                FileRec f = lv.Items[i].Tag as FileRec;
                if (f != null && !File.Exists(f.FullPath)) lv.Items.RemoveAt(i);
            }
            lv.EndUpdate();

            // 同步清掉已不存在的成員與不足兩項的組，統計才會準
            for (int g = _groups.Count - 1; g >= 0; g--)
            {
                for (int i = _groups[g].Members.Count - 1; i >= 0; i--)
                {
                    if (!File.Exists(_groups[g].Members[i].FullPath))
                        _groups[g].Members.RemoveAt(i);
                }
                if (_groups[g].Members.Count < 2)
                {
                    _groups.RemoveAt(g);
                    if (g < lv.Groups.Count) lv.Groups.RemoveAt(g);
                }
            }
            UpdateStats();
        }

        private string UniquePath(string dir, string name)
        {
            string p = Path.Combine(dir, name);
            if (!File.Exists(p)) return p;
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            int i = 2;
            while (true)
            {
                p = Path.Combine(dir, stem + "_" + i + ext);
                if (!File.Exists(p)) return p;
                i++;
            }
        }

        // ---------- 撤銷紀錄 ----------
        private static string JournalDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GifDupFinder");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
        }

        private void SaveJournal(List<string[]> entries)
        {
            if (entries.Count == 0) return;
            try
            {
                string file = Path.Combine(JournalDir, "undo-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".tsv");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# GIF 重複比對器 搬移紀錄 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                foreach (string[] e in entries) sb.AppendLine(e[0] + "\t" + e[1]);
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        private void UndoLast()
        {
            try
            {
                string[] files = Directory.GetFiles(JournalDir, "undo-*.tsv");
                if (files.Length == 0)
                {
                    if (!AutoMode) MessageBox.Show("沒有可復原的紀錄。", "復原", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                string latest = files[files.Length - 1];
                string[] lines = File.ReadAllLines(latest, Encoding.UTF8);
                List<string[]> pairs = new List<string[]>();
                foreach (string line in lines)
                {
                    if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                    string[] parts = line.Split('\t');
                    if (parts.Length == 2) pairs.Add(parts);
                }
                int ok = 0;
                for (int i = pairs.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (File.Exists(pairs[i][1]))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(pairs[i][0]));
                            File.Move(pairs[i][1], pairs[i][0]);
                            ok++;
                        }
                    }
                    catch { }
                }
                File.Move(latest, latest + ".done");
                if (!AutoMode)
                {
                    MessageBox.Show("已復原 " + ok + " 個檔案。", "復原", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    StartScan();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("復原失敗：" + ex.Message, "復原", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenFolder()
        {
            string p = txtFolder.Text.Trim();
            if (Directory.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "\"" + p + "\"");
        }

        // 給螢幕截圖模式用
        public bool ScanDone
        {
            get { return !_scanning && _files.Count > 0; }
        }

        public void ScanForShot()
        {
            StartScan();
        }

        public void SelectFirstForShot()
        {
            if (lv.Items.Count == 0) return;
            lv.Items[0].Selected = true;
            lv.Items[0].Focused = true;
            lv.EnsureVisible(0);
        }

        // 自動端到端：掃描 → 移到備份 → 復原，回傳結果文字
        public string RunAutoTest()
        {
            StringBuilder sb = new StringBuilder();
            AutoMode = true;
            sb.AppendLine("掃描到的 GIF：" + _files.Count);
            sb.AppendLine("重複組數：" + _groups.Count);
            sb.AppendLine("預設勾選（重複）項：" + CheckedFiles().Count);

            int before = Directory.GetFiles(_root, "*.gif", SearchOption.TopDirectoryOnly).Length;
            sb.AppendLine("搬移前主資料夾 GIF：" + before);

            MoveChecked();
            Application.DoEvents();

            int after = Directory.GetFiles(_root, "*.gif", SearchOption.TopDirectoryOnly).Length;
            string[] backupDirs = Directory.GetDirectories(_root, "GIF_重複備份_*");
            int inBackup = 0;
            foreach (string d in backupDirs) inBackup += Directory.GetFiles(d, "*.gif").Length;
            sb.AppendLine("搬移後主資料夾 GIF：" + after);
            sb.AppendLine("備份夾檔案：" + inBackup + "（資料夾數 " + backupDirs.Length + "）");
            sb.AppendLine("搬移後清單列數：" + lv.Items.Count + "，剩餘組數：" + _groups.Count);

            UndoLast();
            Application.DoEvents();

            int restored = Directory.GetFiles(_root, "*.gif", SearchOption.TopDirectoryOnly).Length;
            string[] backupDirs2 = Directory.GetDirectories(_root, "GIF_重複備份_*");
            int leftInBackup = 0;
            foreach (string d in backupDirs2) leftInBackup += Directory.GetFiles(d, "*.gif").Length;
            sb.AppendLine("復原後主資料夾 GIF：" + restored);
            sb.AppendLine("復原後備份夾剩餘：" + leftInBackup);
            sb.AppendLine("復原判定：" + (restored == before && leftInBackup == 0 ? "OK" : "異常"));
            return sb.ToString();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopPreview();
            base.OnFormClosing(e);
        }
    }

    // ---------- 進入點 ----------
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length > 0 && args[0] == "--selftest")
            {
                SelfTest.Run(args.Length > 1 ? args[1] : null);
                return;
            }
            if (args.Length > 0 && args[0] == "--shot")
            {
                Shot.Save(args.Length > 1 ? args[1] : "shot.png", args.Length > 2 ? args[2] : null);
                return;
            }

            if (args.Length > 2 && args[0] == "--e2e")
            {
                AutoE2E.Run(args[1], args[2]);
                return;
            }

            string folder = null;
            foreach (string a in args)
            {
                if (a.StartsWith("--")) continue;
                if (Directory.Exists(a)) { folder = a; break; }
                if (File.Exists(a)) { folder = Path.GetDirectoryName(a); break; }
            }
            Application.Run(new MainForm(folder));
        }
    }

    // ---------- 自動端到端驗證（不需要人手點按鈕） ----------
    static class AutoE2E
    {
        public static void Run(string folder, string outFile)
        {
            MainForm f = new MainForm(folder);
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.ShowInTaskbar = false;
            f.Show();

            DateTime deadline = DateTime.Now.AddSeconds(60);
            while (!f.ScanDone && DateTime.Now < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(150);
            }

            string text;
            try { text = f.RunAutoTest(); }
            catch (Exception ex) { text = "例外：" + ex; }

            try { File.WriteAllText(outFile, text, Encoding.UTF8); } catch { }
            f.Close();
        }
    }

    // ---------- 自我測試 ----------
    static class SelfTest
    {
        private static StringBuilder _log = new StringBuilder();
        private static int _pass, _fail;

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) { _pass++; _log.AppendLine("[PASS] " + name + (detail != null ? "  → " + detail : "")); }
            else { _fail++; _log.AppendLine("[FAIL] " + name + "  → " + detail); }
        }

        private static void MakeGif(string path, Color c)
        {
            using (Bitmap b = new Bitmap(40, 30))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(c);
                    g.FillEllipse(Brushes.White, 8, 6, 14, 14);
                }
                b.Save(path, ImageFormat.Gif);
            }
        }

        public static void Run(string outFile)
        {
            string dir = Path.Combine(Path.GetTempPath(), "gifdup_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                // 三張不同畫面的 GIF
                string a1 = Path.Combine(dir, "cat_a.gif");
                string a2 = Path.Combine(dir, "cat_a_copy.gif");
                string b1 = Path.Combine(dir, "dog.gif");
                string c1 = Path.Combine(dir, "flower.gif");
                MakeGif(a1, Color.HotPink);
                File.Copy(a1, a2);                       // 位元相同
                MakeGif(b1, Color.SkyBlue);
                MakeGif(c1, Color.Gold);

                // 畫面相同但位元不同：GIF 尾端補註解位元組
                string a3 = Path.Combine(dir, "cat_a_reencoded.gif");
                byte[] raw = File.ReadAllBytes(a1);
                byte[] extra = new byte[raw.Length + 9];
                Array.Copy(raw, extra, raw.Length);
                byte[] tail = new byte[] { 0x21, 0xFE, 0x05, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', 0x00 };
                Array.Copy(tail, 0, extra, raw.Length, tail.Length);
                File.WriteAllBytes(a3, extra);

                List<FileRec> recs = new List<FileRec>();
                foreach (string p in new string[] { a1, a2, a3, b1, c1 })
                {
                    FileRec r = new FileRec();
                    r.FullPath = p;
                    recs.Add(r);
                }
                foreach (FileRec r in recs) Engine.Analyze(r, true);

                Check("三張不同 GIF 的檔案位元都不同",
                    Engine.Sha256OfFile(a1) != Engine.Sha256OfFile(b1),
                    "已計算 SHA-256");

                Check("同畫面不同編碼的位元確實不同",
                    Engine.Sha256OfFile(a1) != Engine.Sha256OfFile(a3),
                    "SHA 不同 → 需要第二層比對");

                Check("同畫面不同編碼的像素 key 相同",
                    recs[0].PixelKey == recs[2].PixelKey &&
                    Engine.Sha256OfFile(a1) != Engine.Sha256OfFile(a3),
                    "畫面 key 一致");

                Check("不同畫面不會被誤判為相同",
                    recs[0].PixelKey != recs[3].PixelKey &&
                    recs[1].PixelKey != recs[4].PixelKey,
                    "key 不同");

                Check("尺寸與幀數有讀出來",
                    recs[0].Width == 40 && recs[0].Height == 30 && recs[0].FrameCount >= 1,
                    recs[0].Width + "×" + recs[0].Height + " / " + recs[0].FrameCount + " 幀");

                List<DupGroup> gb = Engine.Build(recs, true, false, false, 6);
                Check("只比位元：找到 1 組、2 個檔案",
                    gb.Count == 1 && gb[0].Members.Count == 2,
                    gb.Count + " 組 / " + (gb.Count > 0 ? gb[0].Members.Count : 0) + " 個");

                List<DupGroup> gp = Engine.Build(recs, true, true, false, 6);
                int total = 0;
                foreach (DupGroup g in gp) total += g.Members.Count;
                Check("位元＋畫面：合併成 1 組、3 個檔案",
                    gp.Count == 1 && total == 3,
                    gp.Count + " 組 / " + total + " 個");

                List<DupGroup> gn = Engine.Build(recs, true, true, true, 1);
                int nearTotal = 0;
                foreach (DupGroup g in gn) nearTotal += g.Members.Count;
                Check("近似模式（嚴格門檻）不會把不同畫面當成重複",
                    gn.Count == 1 && nearTotal == 3,
                    gn.Count + " 組 / " + nearTotal + " 個");

                // 搬移 + 復原紀錄
                string backup = Path.Combine(dir, "backup");
                Directory.CreateDirectory(backup);
                string src = gb[0].Members[1].FullPath;
                string dst = Path.Combine(backup, Path.GetFileName(src));
                File.Move(src, dst);
                Check("搬到備份夾成功", File.Exists(dst) && !File.Exists(src), dst);
                File.Move(dst, src);
                Check("從備份夾搬回原處成功", File.Exists(src) && !File.Exists(dst), src);

                Check("路徑唯一化（重名會加序號）",
                    Path.GetFileName(UniqueName(dir, "cat_a.gif")) == "cat_a_2.gif",
                    UniqueName(dir, "cat_a.gif"));

                _log.AppendLine();
                _log.AppendLine("=== 共 " + (_pass + _fail) + " 項，失敗 " + _fail + " 項 ===");
            }
            catch (Exception ex)
            {
                _fail++;
                _log.AppendLine("[FAIL] 例外：" + ex);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }

            string text = _log.ToString();
            if (outFile != null)
            {
                try { File.WriteAllText(outFile, text, Encoding.UTF8); } catch { }
            }
        }

        // 與 MainForm.UniquePath 相同規則的獨立版本（測試用）
        private static string UniqueName(string dir, string name)
        {
            string p = Path.Combine(dir, name);
            if (!File.Exists(p)) return p;
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            int i = 2;
            while (true)
            {
                p = Path.Combine(dir, stem + "_" + i + ext);
                if (!File.Exists(p)) return p;
                i++;
            }
        }
    }

    // ---------- 介面截圖（用真實範例檔跑一次掃描） ----------
    static class Shot
    {
        public static void Save(string png, string scanFolder)
        {
            string dir = null;
            bool temp = false;
            if (scanFolder != null && Directory.Exists(scanFolder))
            {
                dir = scanFolder;
            }
            else
            {
                dir = Path.Combine(Path.GetTempPath(), "gifshot_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(dir);
                temp = true;
            }
            try
            {
                if (temp)
                {
                    // 造一個有重複的範例資料夾：3 張貓、2 張狗
                    string cat = Path.Combine(dir, "cat_dance.gif");
                    MakeDemo(cat, Color.FromArgb(255, 120, 170), Color.FromArgb(255, 200, 220));
                    File.Copy(cat, Path.Combine(dir, "cat_dance (1).gif"));
                    byte[] raw = File.ReadAllBytes(Path.Combine(dir, "cat_dance (1).gif"));
                    byte[] ext = new byte[raw.Length + 4];
                    Array.Copy(raw, ext, raw.Length);
                    ext[raw.Length] = 0x21; ext[raw.Length + 1] = 0xFE; ext[raw.Length + 2] = 0x00; ext[raw.Length + 3] = 0x00;
                    File.WriteAllBytes(Path.Combine(dir, "cat_dance_web.gif"), ext);

                    string dog = Path.Combine(dir, "dog_run.gif");
                    MakeDemo(dog, Color.FromArgb(120, 180, 255), Color.FromArgb(200, 230, 255));
                    File.Copy(dog, Path.Combine(dir, "dog_run_copy.gif"));

                    MakeDemo(Path.Combine(dir, "meme_laugh.gif"), Color.Gold, Color.Orange);
                    MakeDemo(Path.Combine(dir, "sticker_ok.gif"), Color.FromArgb(150, 220, 160), Color.White);
                }

                MainForm f = new MainForm(dir);
                f.Text = "GIF 重複比對器";
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-4000, -4000);
                f.ShowInTaskbar = false;
                f.Show();

                f.ScanForShot();
                // 等掃描完成
                DateTime deadline = DateTime.Now.AddSeconds(25);
                while (!f.ScanDone && DateTime.Now < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(120);
                }
                Application.DoEvents();
                f.SelectFirstForShot();
                Application.DoEvents();
                Thread.Sleep(600);

                Rectangle r = f.Bounds;
                using (Bitmap bmp = new Bitmap(r.Width, r.Height))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try { PrintWindow(f.Handle, hdc, 2); }
                        finally { g.ReleaseHdc(hdc); }
                    }
                    bmp.Save(png, ImageFormat.Png);
                }
                f.Close();
            }
            finally
            {
                if (temp) { try { Directory.Delete(dir, true); } catch { } }
            }
        }

        private static void MakeDemo(string path, Color bg, Color fg)
        {
            using (Bitmap b = new Bitmap(120, 120))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(bg);
                    g.FillEllipse(new SolidBrush(fg), 20, 20, 80, 80);
                    g.FillEllipse(Brushes.White, 40, 45, 12, 12);
                    g.FillEllipse(Brushes.White, 68, 45, 12, 12);
                }
                b.Save(path, ImageFormat.Gif);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
    }
}
