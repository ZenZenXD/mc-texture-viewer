using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("MC Texture Viewer")]
[assembly: AssemblyDescription("Lightweight native Windows viewer for Minecraft resource packs and animated .mcmeta textures")]
[assembly: AssemblyProduct("MC Texture Viewer")]
[assembly: AssemblyCompany("ZenZenXD")]
[assembly: AssemblyCopyright("Copyright (c) 2026 ZenZenXD")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace MCTextureViewer
{
    internal class AnimStep
    {
        public int FrameIndex;
        public int DurationMs;
    }

    internal class TextureEntry
    {
        public int Id;
        public string Name;
        public string RelPath;
        public string FullPath;
        public string Category; // items, blocks, entities, gui, other
        public int Width;
        public int Height;
        public long SizeBytes;
        public bool IsAnimated;
        public int FrameCount;
        public int FrameWidth;
        public int FrameHeight;
        public bool HasMcmeta;
        public string McmetaRaw;
        public List<AnimStep> Steps;
        public int TotalAnimMs;
        public int Frametime;
        public bool Interpolate;

        public string BuildEditedMcmeta(int newFrametime, bool newInterpolate)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"animation\": {\n");
            sb.AppendFormat("    \"frametime\": {0}", Math.Max(1, newFrametime));
            if (newInterpolate)
                sb.Append(",\n    \"interpolate\": true");

            // Preserve custom frames array if the original .mcmeta had one
            if (!string.IsNullOrEmpty(McmetaRaw))
            {
                try
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var obj = js.Deserialize<Dictionary<string, object>>(McmetaRaw);
                    if (obj != null && obj.ContainsKey("animation"))
                    {
                        var anim = obj["animation"] as Dictionary<string, object>;
                        if (anim != null && anim.ContainsKey("frames") && anim["frames"] is object[])
                        {
                            sb.Append(",\n    \"frames\": ");
                            sb.Append(js.Serialize(anim["frames"]));
                        }
                    }
                }
                catch { }
            }

            sb.Append("\n  }\n}\n");
            return sb.ToString();
        }

        public void ApplySpeedEdit(int newFrametime, bool newInterpolate)
        {
            Frametime = Math.Max(1, newFrametime);
            Interpolate = newInterpolate;
            McmetaRaw = BuildEditedMcmeta(Frametime, Interpolate);
            HasMcmeta = true;

            var newSteps = new List<AnimStep>();
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var obj = js.Deserialize<Dictionary<string, object>>(McmetaRaw);
                if (obj != null && obj.ContainsKey("animation"))
                {
                    var anim = obj["animation"] as Dictionary<string, object>;
                    if (anim != null && anim.ContainsKey("frames") && anim["frames"] is object[])
                    {
                        foreach (var fObj in (object[])anim["frames"])
                        {
                            if (fObj is int || fObj is long)
                                newSteps.Add(new AnimStep { FrameIndex = Math.Abs(Convert.ToInt32(fObj)) % FrameCount, DurationMs = Frametime * 50 });
                            else if (fObj is Dictionary<string, object>)
                            {
                                var fd = (Dictionary<string, object>)fObj;
                                int idx = fd.ContainsKey("index") ? Math.Abs(Convert.ToInt32(fd["index"])) % FrameCount : 0;
                                int t = fd.ContainsKey("time") ? Math.Max(1, Convert.ToInt32(fd["time"])) : Frametime;
                                newSteps.Add(new AnimStep { FrameIndex = idx, DurationMs = t * 50 });
                            }
                        }
                    }
                }
            }
            catch { }

            if (newSteps.Count == 0)
            {
                for (int i = 0; i < FrameCount; i++)
                    newSteps.Add(new AnimStep { FrameIndex = i, DurationMs = Frametime * 50 });
            }

            Steps = newSteps;
            int total = 0;
            foreach (var s in Steps) total += s.DurationMs;
            TotalAnimMs = total;
        }
    }

    internal class PackState
    {
        public string Mode = "";
        public string SourcePath = "";
        public string PackName = "";
        public string PackDescription = "";
        public int PackFormat = 0;
        public string Resolution = "—";
        public long TotalSizeBytes = 0;
        public Bitmap PackIcon = null;
        public List<TextureEntry> Textures = new List<TextureEntry>();
        public Dictionary<string, byte[]> ZipCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        public void DisposeIcon()
        {
            if (PackIcon != null) { PackIcon.Dispose(); PackIcon = null; }
        }
    }

    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(11, 12, 16);
        public static readonly Color Panel = Color.FromArgb(18, 20, 26);
        public static readonly Color Card = Color.FromArgb(23, 25, 34);
        public static readonly Color CardHover = Color.FromArgb(32, 36, 49);
        public static readonly Color Border = Color.FromArgb(37, 40, 54);
        public static readonly Color BorderStrong = Color.FromArgb(58, 63, 84);
        public static readonly Color Text = Color.FromArgb(243, 244, 248);
        public static readonly Color Muted = Color.FromArgb(139, 144, 165);
        public static readonly Color Accent = Color.FromArgb(166, 242, 26);
        public static readonly Color AccentText = Color.FromArgb(11, 12, 16);
        public static readonly Color AnimPurple = Color.FromArgb(168, 85, 247);
        public static readonly Color CheckerA = Color.FromArgb(21, 23, 32);
        public static readonly Color CheckerB = Color.FromArgb(30, 33, 45);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void EnableDarkTitleBar(Form form)
        {
            try
            {
                int useDark = 1;
                if (DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref useDark, sizeof(int));
            }
            catch { }
        }

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static TextureBrush _checker8;
        private static TextureBrush _checker12;

        private static TextureBrush GetCheckerBrush(int cell)
        {
            if (cell == 8 && _checker8 != null) return _checker8;
            if (cell == 12 && _checker12 != null) return _checker12;
            var bmp = new Bitmap(cell * 2, cell * 2, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var bA = new SolidBrush(CheckerA))
            using (var bB = new SolidBrush(CheckerB))
            {
                g.FillRectangle(bA, 0, 0, cell * 2, cell * 2);
                g.FillRectangle(bB, cell, 0, cell, cell);
                g.FillRectangle(bB, 0, cell, cell, cell);
            }
            var tb = new TextureBrush(bmp, WrapMode.Tile);
            if (cell == 8) _checker8 = tb;
            else if (cell == 12) _checker12 = tb;
            return tb;
        }

        public static void DrawCheckerboard(Graphics g, Rectangle rect, int cell = 8)
        {
            var tb = GetCheckerBrush(cell);
            tb.ResetTransform();
            tb.TranslateTransform(rect.Left, rect.Top);
            g.FillRectangle(tb, rect);
        }

        public static string StripMcCodes(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if ((s[i] == '§' || s[i] == '\u00a7') && i + 1 < s.Length) { i++; continue; }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        public static string FormatBytes(long b)
        {
            if (b <= 0) return "0 B";
            string[] u = { "B", "KB", "MB", "GB" };
            int i = 0;
            double v = b;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : "0.0") + " " + u[i];
        }

        public static void SampleTimeline(TextureEntry tex, long nowMs, out int stepIdx, out int frameIdx, out int nextFrameIdx, out float alpha)
        {
            if (!tex.IsAnimated || tex.Steps == null || tex.Steps.Count == 0 || tex.TotalAnimMs <= 0)
            {
                stepIdx = 0; frameIdx = 0; nextFrameIdx = 0; alpha = 0f;
                return;
            }
            long t = nowMs % tex.TotalAnimMs;
            if (t < 0) t += tex.TotalAnimMs;
            int acc = 0;
            for (int i = 0; i < tex.Steps.Count; i++)
            {
                var s = tex.Steps[i];
                if (t < acc + s.DurationMs)
                {
                    var next = tex.Steps[(i + 1) % tex.Steps.Count];
                    stepIdx = i;
                    frameIdx = s.FrameIndex;
                    nextFrameIdx = next.FrameIndex;
                    alpha = s.DurationMs > 0 ? (float)(t - acc) / s.DurationMs : 0f;
                    return;
                }
                acc += s.DurationMs;
            }
            stepIdx = 0; frameIdx = tex.Steps[0].FrameIndex; nextFrameIdx = frameIdx; alpha = 0f;
        }

        public static void DrawPixelFrame(Graphics g, Bitmap bmp, TextureEntry tex, Rectangle destBox, int frameIdx, int nextFrameIdx, float alpha, bool interpolate)
        {
            int fw = tex.IsAnimated ? tex.FrameWidth : bmp.Width;
            int fh = tex.IsAnimated ? tex.FrameHeight : bmp.Height;
            if (fw <= 0 || fh <= 0) return;

            float scale = Math.Min((float)destBox.Width / fw, (float)destBox.Height / fh);
            if (scale >= 1f) scale = (float)Math.Floor(scale); // Exact integer pixel scaling = razor-sharp squares
            int dw = Math.Max(1, (int)Math.Round(fw * scale));
            int dh = Math.Max(1, (int)Math.Round(fh * scale));
            int dx = destBox.X + (destBox.Width - dw) / 2;
            int dy = destBox.Y + (destBox.Height - dh) / 2;
            var dest = new Rectangle(dx, dy, dw, dh);

            var oldInterp = g.InterpolationMode;
            var oldOffset = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            int sy = tex.IsAnimated ? frameIdx * fh : 0;
            g.DrawImage(bmp, dest, 0, sy, fw, fh, GraphicsUnit.Pixel);

            if (tex.IsAnimated && interpolate && alpha > 0.01f && nextFrameIdx != frameIdx)
            {
                int sy2 = nextFrameIdx * fh;
                var cm = new ColorMatrix { Matrix33 = alpha };
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    g.DrawImage(bmp, dest, 0, sy2, fw, fh, GraphicsUnit.Pixel, ia);
                }
            }

            g.InterpolationMode = oldInterp;
            g.PixelOffsetMode = oldOffset;
        }
    }

    internal class FlatButton : Button
    {
        public Color NormalBg = Theme.Card;
        public Color HoverBg = Theme.CardHover;
        public Color NormalBorder = Theme.BorderStrong;
        public bool IsActive = false;
        public Color ActiveBg = Theme.Text;
        public Color ActiveFg = Theme.Bg;
        private bool _hover = false;

        public FlatButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);

            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            int rad = Math.Min(Height / 2, 16);
            Color bg = IsActive ? ActiveBg : (_hover ? HoverBg : NormalBg);
            Color fg = IsActive ? ActiveFg : ForeColor;
            Color bd = IsActive ? ActiveBg : NormalBorder;

            using (var path = Theme.RoundedRect(r, rad))
            using (var br = new SolidBrush(bg))
            using (var pen = new Pen(bd, 1f))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }

            TextRenderer.DrawText(g, Text, Font, new Rectangle(4, 0, Width - 8, Height), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal class BitmapCache
    {
        private readonly object _lock = new object();
        private readonly Dictionary<int, Bitmap> _cache = new Dictionary<int, Bitmap>();
        private readonly LinkedList<int> _lru = new LinkedList<int>();
        private readonly HashSet<int> _loading = new HashSet<int>();
        private const int MaxItems = 260;

        public Bitmap TryGet(int id, Func<byte[]> loader, Action onLoaded)
        {
            lock (_lock)
            {
                Bitmap bmp;
                if (_cache.TryGetValue(id, out bmp))
                {
                    return bmp;
                }
                if (_loading.Contains(id)) return null;
                _loading.Add(id);
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                Bitmap loaded = null;
                try
                {
                    byte[] bytes = loader();
                    if (bytes != null && bytes.Length > 0)
                    {
                        using (var ms = new MemoryStream(bytes))
                        using (var tmp = new Bitmap(ms))
                        {
                            loaded = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppArgb);
                            using (var g = Graphics.FromImage(loaded))
                                g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
                        }
                    }
                }
                catch { }

                lock (_lock)
                {
                    _loading.Remove(id);
                    if (loaded != null)
                    {
                        _cache[id] = loaded;
                        _lru.AddLast(id);
                        while (_lru.Count > MaxItems)
                        {
                            int evict = _lru.First.Value;
                            _lru.RemoveFirst();
                            Bitmap old;
                            if (_cache.TryGetValue(evict, out old))
                            {
                                _cache.Remove(evict);
                                try { old.Dispose(); } catch { }
                            }
                        }
                    }
                }
                if (loaded != null && onLoaded != null) onLoaded();
            });

            return null;
        }

        public void Clear()
        {
            lock (_lock)
            {
                foreach (var b in _cache.Values) { try { b.Dispose(); } catch { } }
                _cache.Clear();
                _lru.Clear();
                _loading.Clear();
            }
        }
    }

    internal class TextureGridControl : Control
    {
        public List<TextureEntry> Items = new List<TextureEntry>();
        public Func<TextureEntry, byte[]> BytesProvider;
        public Action<TextureEntry> OnTextureClicked;
        public Action OnSelectionChanged;
        public readonly HashSet<int> SelectedIds = new HashSet<int>();
        public readonly BitmapCache Cache = new BitmapCache();
        public bool Playing = true;
        public bool HasVisibleAnimated = false;
        private int _lastSelectedIdx = -1;

        private int _tileSize = 96;
        private int _scrollY = 0;
        private int _maxScroll = 0;
        private int _totalHeight = 0;
        private int _hoverIdx = -1;
        private bool _hoverThumb = false;
        private bool _draggingThumb = false;
        private int _dragStartY = 0;
        private int _dragStartScroll = 0;
        private const int ScrollBarWidth = 12;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Font _nameFont = new Font("Segoe UI", 8.2f);
        private readonly Font _badgeFont = new Font("Segoe UI", 7.2f, FontStyle.Bold);

        public int TileSize
        {
            get { return _tileSize; }
            set { _tileSize = value; UpdateScrollBounds(); Invalidate(); }
        }

        public TextureGridControl()
        {
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetItems(List<TextureEntry> items)
        {
            Items = items ?? new List<TextureEntry>();
            _scrollY = 0;
            _hoverIdx = -1;
            UpdateScrollBounds();
            Invalidate();
        }

        private void GetLayout(out int cols, out int cellW, out int cellH, out int gap, out int pad)
        {
            pad = 18;
            gap = 12;
            cellW = _tileSize;
            cellH = _tileSize + 24;
            int avail = Math.Max(cellW, Width - ScrollBarWidth - pad * 2);
            cols = Math.Max(1, (avail + gap) / (cellW + gap));
        }

        public void UpdateScrollBounds()
        {
            int cols, cellW, cellH, gap, pad;
            GetLayout(out cols, out cellW, out cellH, out gap, out pad);
            int rows = (Items.Count + cols - 1) / cols;
            _totalHeight = pad * 2 + rows * (cellH + gap);
            _maxScroll = Math.Max(0, _totalHeight - Height);
            if (_scrollY > _maxScroll) _scrollY = _maxScroll;
            if (_scrollY < 0) _scrollY = 0;
        }

        private Rectangle GetScrollThumbRect()
        {
            if (_maxScroll <= 0 || Height <= 0 || _totalHeight <= 0) return Rectangle.Empty;
            int trackH = Height - 12;
            int thumbH = Math.Max(36, (int)((double)Height / _totalHeight * trackH));
            if (thumbH > trackH) thumbH = trackH;
            int travel = Math.Max(1, trackH - thumbH);
            int thumbY = 6 + (int)((double)_scrollY / _maxScroll * travel);
            return new Rectangle(Width - ScrollBarWidth + 2, thumbY, ScrollBarWidth - 5, thumbH);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollBounds();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_maxScroll <= 0) return;
            int delta = -(e.Delta / 120) * 84;
            _scrollY = Math.Max(0, Math.Min(_maxScroll, _scrollY + delta));
            Invalidate();
        }

        private int HitTest(Point pt)
        {
            if (pt.X >= Width - ScrollBarWidth) return -1;
            int cols, cellW, cellH, gap, pad;
            GetLayout(out cols, out cellW, out cellH, out gap, out pad);
            int x = pt.X - pad;
            int y = pt.Y + _scrollY - pad;
            if (x < 0 || y < 0) return -1;
            int col = x / (cellW + gap);
            int row = y / (cellH + gap);
            if (col >= cols) return -1;
            if ((x % (cellW + gap)) > cellW || (y % (cellH + gap)) > cellH) return -1;
            int idx = row * cols + col;
            return (idx >= 0 && idx < Items.Count) ? idx : -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left && _maxScroll > 0 && e.X >= Width - ScrollBarWidth - 2)
            {
                var thumb = GetScrollThumbRect();
                if (thumb.Contains(e.Location))
                {
                    _draggingThumb = true;
                    _dragStartY = e.Y;
                    _dragStartScroll = _scrollY;
                }
                else
                {
                    // Jump scroll to clicked position on track
                    int trackH = Math.Max(1, Height - 12 - thumb.Height);
                    double ratio = Math.Max(0.0, Math.Min(1.0, (double)(e.Y - 6 - thumb.Height / 2) / trackH));
                    _scrollY = (int)Math.Round(ratio * _maxScroll);
                    _draggingThumb = true;
                    _dragStartY = e.Y;
                    _dragStartScroll = _scrollY;
                    Invalidate();
                }
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_draggingThumb)
            {
                _draggingThumb = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_draggingThumb && _maxScroll > 0)
            {
                var thumb = GetScrollThumbRect();
                int travel = Math.Max(1, (Height - 12) - thumb.Height);
                int dy = e.Y - _dragStartY;
                _scrollY = Math.Max(0, Math.Min(_maxScroll, _dragStartScroll + (int)Math.Round((double)dy / travel * _maxScroll)));
                Invalidate();
                return;
            }

            var tRect = GetScrollThumbRect();
            bool overThumb = !tRect.IsEmpty && e.X >= Width - ScrollBarWidth - 2;
            if (overThumb != _hoverThumb) { _hoverThumb = overThumb; Invalidate(); }

            int idx = HitTest(e.Location);
            if (idx != _hoverIdx)
            {
                _hoverIdx = idx;
                Cursor = (idx >= 0 || overThumb) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            else if (overThumb)
            {
                Cursor = Cursors.Hand;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIdx != -1 || _hoverThumb)
            {
                _hoverIdx = -1;
                _hoverThumb = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left && e.X < Width - ScrollBarWidth)
            {
                int idx = HitTest(e.Location);
                if (idx >= 0 && idx < Items.Count)
                {
                    bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
                    bool shift = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;

                    if (shift && _lastSelectedIdx >= 0 && _lastSelectedIdx < Items.Count)
                    {
                        int a = Math.Min(_lastSelectedIdx, idx);
                        int b = Math.Max(_lastSelectedIdx, idx);
                        for (int i = a; i <= b; i++) SelectedIds.Add(Items[i].Id);
                        _lastSelectedIdx = idx;
                        Invalidate();
                        if (OnSelectionChanged != null) OnSelectionChanged();
                    }
                    else if (ctrl)
                    {
                        int id = Items[idx].Id;
                        if (SelectedIds.Contains(id)) SelectedIds.Remove(id);
                        else SelectedIds.Add(id);
                        _lastSelectedIdx = idx;
                        Invalidate();
                        if (OnSelectionChanged != null) OnSelectionChanged();
                    }
                    else
                    {
                        if (OnTextureClicked != null) OnTextureClicked(Items[idx]);
                    }
                }
            }
            base.OnMouseClick(e);
        }

        public void SelectAllVisible()
        {
            foreach (var t in Items) SelectedIds.Add(t.Id);
            Invalidate();
            if (OnSelectionChanged != null) OnSelectionChanged();
        }

        public void ClearSelection()
        {
            SelectedIds.Clear();
            _lastSelectedIdx = -1;
            Invalidate();
            if (OnSelectionChanged != null) OnSelectionChanged();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);

            if (Items.Count == 0)
            {
                using (var f = new Font("Segoe UI", 13f, FontStyle.Bold))
                using (var f2 = new Font("Segoe UI", 9.5f))
                {
                    TextRenderer.DrawText(g, "Open a Minecraft Assets Folder or Resource Pack (.zip / .mcpack)", f,
                        new Rectangle(20, Height / 2 - 40, Width - 40, 32), Theme.Text, TextFormatFlags.HorizontalCenter);
                    TextRenderer.DrawText(g, "Click 'Open Folder' or 'Open .zip / .mcpack' on the left — or drag & drop straight onto this window.", f2,
                        new Rectangle(20, Height / 2 - 4, Width - 40, 28), Theme.Muted, TextFormatFlags.HorizontalCenter);
                }
                return;
            }

            int cols, cellW, cellH, gap, pad;
            GetLayout(out cols, out cellW, out cellH, out gap, out pad);

            int firstRow = Math.Max(0, (_scrollY - pad) / (cellH + gap));
            int lastRow = (_scrollY + Height - pad) / (cellH + gap) + 1;
            long nowMs = _clock.ElapsedMilliseconds;
            bool anyVisibleAnim = false;

            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    int idx = row * cols + col;
                    if (idx >= Items.Count) break;
                    var tex = Items[idx];
                    if (tex.IsAnimated) anyVisibleAnim = true;

                    int x = pad + col * (cellW + gap);
                    int y = pad + row * (cellH + gap) - _scrollY;
                    var box = new Rectangle(x, y, cellW, cellW);

                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var clipPath = Theme.RoundedRect(box, 10))
                    {
                        var oldClip = g.Clip;
                        g.SetClip(clipPath);
                        Theme.DrawCheckerboard(g, box, 8);

                        var bmp = Cache.TryGet(tex.Id, () => BytesProvider(tex), () =>
                        {
                            if (!IsDisposed && IsHandleCreated)
                                try { BeginInvoke((Action)Invalidate); } catch { }
                        });

                        if (bmp != null)
                        {
                            int padImg = Math.Max(6, cellW / 9);
                            var imgRect = new Rectangle(box.X + padImg, box.Y + padImg, box.Width - padImg * 2, box.Height - padImg * 2);
                            if (tex.IsAnimated && Playing)
                            {
                                int si, fi, nfi; float alpha;
                                Theme.SampleTimeline(tex, nowMs, out si, out fi, out nfi, out alpha);
                                Theme.DrawPixelFrame(g, bmp, tex, imgRect, fi, nfi, alpha, tex.Interpolate);
                            }
                            else
                            {
                                Theme.DrawPixelFrame(g, bmp, tex, imgRect, 0, 0, 0f, false);
                            }
                        }

                        g.Clip = oldClip;

                        bool isSel = SelectedIds.Contains(tex.Id);
                        Color borderColor = isSel ? Theme.Accent : (idx == _hoverIdx ? Color.FromArgb(110, 118, 150) : Theme.Border);
                        float borderWidth = isSel ? 2.2f : (idx == _hoverIdx ? 1.5f : 1f);
                        using (var pen = new Pen(borderColor, borderWidth))
                            g.DrawPath(pen, clipPath);
                    }

                    if (SelectedIds.Contains(tex.Id))
                    {
                        var cr = new Rectangle(box.X + 5, box.Y + 5, 16, 16);
                        using (var cp = Theme.RoundedRect(cr, 4))
                        using (var brush = new SolidBrush(Theme.Accent))
                            g.FillPath(brush, cp);
                        TextRenderer.DrawText(g, "✓", _badgeFont, cr, Theme.AccentText,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }

                    if (tex.IsAnimated)
                    {
                        string badge = tex.FrameCount + "f";
                        var sz = TextRenderer.MeasureText(badge, _badgeFont);
                        var br = new Rectangle(box.Right - sz.Width - 2, box.Y + 5, sz.Width - 2, 15);
                        using (var bp = Theme.RoundedRect(br, 4))
                        using (var brush = new SolidBrush(Theme.AnimPurple))
                            g.FillPath(brush, bp);
                        TextRenderer.DrawText(g, badge, _badgeFont, br, Color.White,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }

                    string shortName = tex.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        ? tex.Name.Substring(0, tex.Name.Length - 4) : tex.Name;
                    var textRect = new Rectangle(x, box.Bottom + 4, cellW, 18);
                    TextRenderer.DrawText(g, shortName, _nameFont, textRect, idx == _hoverIdx ? Theme.Text : Theme.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
            }
            HasVisibleAnimated = anyVisibleAnim;

            // Draw sleek dark custom scrollbar (no white Windows bar)
            if (_maxScroll > 0)
            {
                var trackRect = new Rectangle(Width - ScrollBarWidth, 0, ScrollBarWidth, Height);
                using (var tb = new SolidBrush(Theme.Bg))
                    g.FillRectangle(tb, trackRect);

                var thumb = GetScrollThumbRect();
                if (!thumb.IsEmpty)
                {
                    Color thumbColor = _draggingThumb ? Color.FromArgb(100, 108, 138)
                        : (_hoverThumb ? Color.FromArgb(74, 81, 110) : Color.FromArgb(47, 52, 71));
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var tp = Theme.RoundedRect(thumb, Math.Max(2, thumb.Width / 2)))
                    using (var br = new SolidBrush(thumbColor))
                        g.FillPath(br, tp);
                }
            }
        }
    }

    internal class TextureDetailForm : Form
    {
        private readonly TextureEntry _tex;
        private readonly Bitmap _bmp;
        private readonly byte[] _rawPng;
        private readonly Action _revealAction;
        private readonly Action _onEdited;
        private readonly bool _canSaveInPlace;
        private readonly Panel _previewPanel;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private bool _playing = true;
        private double _speed = 1.0;
        private int _manualStep = 0;
        private bool _showStrip = false;
        private Label _frameLabel;
        private TextBox _mcmetaBox;

        public TextureDetailForm(TextureEntry tex, byte[] rawPng, Action revealAction, bool canSaveInPlace, Action onEdited)
        {
            _tex = tex;
            _rawPng = rawPng;
            _revealAction = revealAction;
            _canSaveInPlace = canSaveInPlace;
            _onEdited = onEdited;

            using (var ms = new MemoryStream(rawPng))
            using (var tmp = new Bitmap(ms))
            {
                _bmp = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(_bmp))
                    g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
            }

            Text = tex.Name;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(456, tex.IsAnimated ? 625 : 420);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            int y = 20;

            _previewPanel = new DoubleBufferedPanel
            {
                Location = new Point((ClientSize.Width - 210) / 2, y),
                Size = new Size(210, 210)
            };
            _previewPanel.Paint += PreviewPanel_Paint;
            Controls.Add(_previewPanel);
            y += 224;

            var lblName = new Label
            {
                Text = tex.Name,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = Theme.Text,
                Location = new Point(22, y),
                Size = new Size(412, 26),
                AutoEllipsis = true
            };
            Controls.Add(lblName);
            y += 28;

            string cat = char.ToUpper(tex.Category[0]) + tex.Category.Substring(1);
            string animStr = tex.IsAnimated ? string.Format(" · {0} frames", tex.FrameCount) : "";
            var lblMeta = new Label
            {
                Text = string.Format("{0}\n{1} · {2} × {3}{4}", tex.RelPath, cat, tex.Width, tex.Height, animStr),
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Theme.Muted,
                Location = new Point(22, y),
                Size = new Size(412, 36)
            };
            Controls.Add(lblMeta);
            y += 44;

            if (tex.IsAnimated)
            {
                var ctrlPanel = new Panel
                {
                    Location = new Point(22, y),
                    Size = new Size(412, 38),
                    BackColor = Theme.Bg
                };

                var btnPlay = new FlatButton { Text = "Pause", Location = new Point(6, 5), Size = new Size(64, 28) };
                btnPlay.Click += (s, e) => { _playing = !_playing; btnPlay.Text = _playing ? "Pause" : "Play"; };

                var btnPrev = new FlatButton { Text = "<", Location = new Point(76, 5), Size = new Size(32, 28) };
                btnPrev.Click += (s, e) =>
                {
                    _playing = false; btnPlay.Text = "Play";
                    int cnt = Math.Max(1, _tex.Steps.Count);
                    _manualStep = (_manualStep - 1 + cnt) % cnt;
                    _previewPanel.Invalidate();
                };

                var btnNext = new FlatButton { Text = ">", Location = new Point(112, 5), Size = new Size(32, 28) };
                btnNext.Click += (s, e) =>
                {
                    _playing = false; btnPlay.Text = "Play";
                    int cnt = Math.Max(1, _tex.Steps.Count);
                    _manualStep = (_manualStep + 1) % cnt;
                    _previewPanel.Invalidate();
                };

                var btnSpeed = new FlatButton { Text = "1x", Location = new Point(150, 5), Size = new Size(44, 28) };
                btnSpeed.Click += (s, e) =>
                {
                    _speed = _speed == 1.0 ? 2.0 : (_speed == 2.0 ? 0.5 : 1.0);
                    btnSpeed.Text = _speed + "x";
                };

                var btnStrip = new FlatButton { Text = "Strip", Location = new Point(200, 5), Size = new Size(56, 28) };
                btnStrip.Click += (s, e) =>
                {
                    _showStrip = !_showStrip;
                    btnStrip.Text = _showStrip ? "Anim" : "Strip";
                    _previewPanel.Invalidate();
                };

                _frameLabel = new Label
                {
                    Text = "1 / " + tex.Steps.Count,
                    ForeColor = Theme.Muted,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleRight,
                    Location = new Point(260, 6),
                    Size = new Size(144, 26)
                };

                ctrlPanel.Controls.AddRange(new Control[] { btnPlay, btnPrev, btnNext, btnSpeed, btnStrip, _frameLabel });
                Controls.Add(ctrlPanel);
                y += 46;

                // Speed / Frametime Editor Row
                var editPanel = new Panel
                {
                    Location = new Point(22, y),
                    Size = new Size(412, 42),
                    BackColor = Theme.Bg
                };

                var lblFt = new Label
                {
                    Text = "Frametime:",
                    ForeColor = Theme.Muted,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(8, 12),
                    Size = new Size(74, 20)
                };

                var numFt = new NumericUpDown
                {
                    Minimum = 1,
                    Maximum = 200,
                    Value = Math.Max(1, Math.Min(200, tex.Frametime > 0 ? tex.Frametime : 2)),
                    Location = new Point(82, 9),
                    Size = new Size(56, 24),
                    BackColor = Theme.Card,
                    ForeColor = Theme.Text,
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold)
                };

                var lblFps = new Label
                {
                    Text = string.Format("{0:0.#} FPS", 20.0 / (double)numFt.Value),
                    ForeColor = Theme.Accent,
                    Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                    Location = new Point(144, 12),
                    Size = new Size(64, 20)
                };

                var chkInterp = new CheckBox
                {
                    Text = "Interpolate",
                    Checked = tex.Interpolate,
                    ForeColor = Theme.Text,
                    Font = new Font("Segoe UI", 8.5f),
                    Location = new Point(210, 10),
                    Size = new Size(92, 22),
                    FlatStyle = FlatStyle.Flat
                };

                FlatButton btnApplyDisk = null;
                if (_canSaveInPlace)
                {
                    btnApplyDisk = new FlatButton
                    {
                        Text = "Save .mcmeta",
                        Location = new Point(304, 7),
                        Size = new Size(102, 28),
                        NormalBg = Theme.AnimPurple,
                        HoverBg = Color.FromArgb(192, 118, 255),
                        NormalBorder = Theme.AnimPurple,
                        ForeColor = Color.White
                    };
                    btnApplyDisk.Click += (s, e) =>
                    {
                        try
                        {
                            string mcPath = _tex.FullPath + ".mcmeta";
                            string content = string.IsNullOrEmpty(_tex.McmetaRaw)
                                ? _tex.BuildEditedMcmeta((int)numFt.Value, chkInterp.Checked)
                                : _tex.McmetaRaw;
                            File.WriteAllText(mcPath, content, new UTF8Encoding(false));
                            btnApplyDisk.Text = "Saved!";
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(this, "Could not save .mcmeta:\n" + ex.Message, "MC Texture Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    };
                    editPanel.Controls.Add(btnApplyDisk);
                }

                Action applyLiveEdit = () =>
                {
                    int ft = (int)numFt.Value;
                    lblFps.Text = string.Format("{0:0.#} FPS", 20.0 / ft);
                    _tex.ApplySpeedEdit(ft, chkInterp.Checked);
                    if (_mcmetaBox != null) _mcmetaBox.Text = _tex.McmetaRaw.Trim();
                    if (btnApplyDisk != null) btnApplyDisk.Text = "Save .mcmeta";
                    _previewPanel.Invalidate();
                    if (_onEdited != null) _onEdited();
                };

                numFt.ValueChanged += (s, e) => applyLiveEdit();
                chkInterp.CheckedChanged += (s, e) => applyLiveEdit();

                editPanel.Controls.AddRange(new Control[] { lblFt, numFt, lblFps, chkInterp });
                Controls.Add(editPanel);
                y += 50;

                // Always show .mcmeta JSON preview for animated textures
                string initialJson = !string.IsNullOrWhiteSpace(tex.McmetaRaw)
                    ? tex.McmetaRaw.Trim()
                    : tex.BuildEditedMcmeta((int)numFt.Value, chkInterp.Checked).Trim();

                _mcmetaBox = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    BackColor = Theme.Bg,
                    ForeColor = Color.FromArgb(185, 194, 220),
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Consolas", 8.5f),
                    Text = initialJson,
                    Location = new Point(22, y),
                    Size = new Size(412, 74)
                };
                Controls.Add(_mcmetaBox);
                y += 84;
            }

            var btnCopy = new FlatButton { Text = "Copy path", Location = new Point(22, y), Size = new Size(200, 36) };
            btnCopy.Click += (s, e) =>
            {
                try { Clipboard.SetText(_tex.RelPath); btnCopy.Text = "Copied!"; } catch { }
            };

            var btnSave = new FlatButton
            {
                Text = tex.IsAnimated ? "Save .png + .mcmeta" : "Save .png",
                Location = new Point(234, y),
                Size = new Size(200, 36),
                NormalBg = Theme.Accent,
                HoverBg = Color.FromArgb(184, 255, 56),
                NormalBorder = Theme.Accent,
                ForeColor = Theme.AccentText
            };
            btnSave.Click += (s, e) =>
            {
                using (var dlg = new SaveFileDialog { FileName = _tex.Name, Filter = "PNG Image (*.png)|*.png" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        File.WriteAllBytes(dlg.FileName, _rawPng);
                        if (_tex.IsAnimated)
                        {
                            string mc = !string.IsNullOrEmpty(_tex.McmetaRaw)
                                ? _tex.McmetaRaw
                                : _tex.BuildEditedMcmeta(_tex.Frametime > 0 ? _tex.Frametime : 2, _tex.Interpolate);
                            File.WriteAllText(dlg.FileName + ".mcmeta", mc, new UTF8Encoding(false));
                        }
                    }
                }
            };
            y += 44;

            var btnReveal = new FlatButton { Text = "Reveal in Explorer", Location = new Point(22, y), Size = new Size(412, 34) };
            btnReveal.Click += (s, e) => { if (_revealAction != null) _revealAction(); };

            Controls.AddRange(new Control[] { btnCopy, btnSave, btnReveal });

            _timer = new System.Windows.Forms.Timer { Interval = 33 };
            _timer.Tick += (s, e) => { if (_tex.IsAnimated && _playing && !_showStrip) _previewPanel.Invalidate(); };
            _timer.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(this);
        }

        private void PreviewPanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var rect = new Rectangle(0, 0, _previewPanel.Width, _previewPanel.Height);
            Theme.DrawCheckerboard(g, rect, 12);

            var inner = new Rectangle(14, 14, rect.Width - 28, rect.Height - 28);
            if (_showStrip || !_tex.IsAnimated)
            {
                var fake = new TextureEntry { IsAnimated = false };
                Theme.DrawPixelFrame(g, _bmp, fake, inner, 0, 0, 0f, false);
            }
            else if (_playing)
            {
                int si, fi, nfi; float alpha;
                Theme.SampleTimeline(_tex, (long)(_clock.ElapsedMilliseconds * _speed), out si, out fi, out nfi, out alpha);
                _manualStep = si;
                Theme.DrawPixelFrame(g, _bmp, _tex, inner, fi, nfi, alpha, _tex.Interpolate);
                if (_frameLabel != null) _frameLabel.Text = (si + 1) + " / " + _tex.Steps.Count;
            }
            else
            {
                int idx = _manualStep % Math.Max(1, _tex.Steps.Count);
                int fi = _tex.Steps[idx].FrameIndex;
                Theme.DrawPixelFrame(g, _bmp, _tex, inner, fi, fi, 0f, false);
                if (_frameLabel != null) _frameLabel.Text = (idx + 1) + " / " + _tex.Steps.Count;
            }

            using (var pen = new Pen(Theme.BorderStrong))
                g.DrawRectangle(pen, 0, 0, rect.Width - 1, rect.Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null) { _timer.Stop(); _timer.Dispose(); }
                if (_bmp != null) _bmp.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() { DoubleBuffered = true; }
    }

    internal class BatchSpeedForm : Form
    {
        public int ChosenFrametime { get; private set; }
        public bool ChosenInterpolate { get; private set; }
        public bool SaveToDisk { get; private set; }

        public BatchSpeedForm(int animCount, bool canSaveToDisk)
        {
            ChosenFrametime = 2;
            ChosenInterpolate = false;
            SaveToDisk = canSaveToDisk;

            Text = "Batch Edit Animation Speed";
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(370, canSaveToDisk ? 210 : 178);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };

            var lblTitle = new Label
            {
                Text = string.Format("Apply speed to {0} selected animated texture{1}", animCount, animCount == 1 ? "" : "s"),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Theme.Text,
                Location = new Point(20, 18),
                Size = new Size(330, 24)
            };

            var lblFt = new Label
            {
                Text = "Frametime (ticks):",
                Font = new Font("Segoe UI", 9f),
                ForeColor = Theme.Muted,
                Location = new Point(20, 56),
                Size = new Size(118, 24)
            };

            var numFt = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 200,
                Value = 2,
                Location = new Point(142, 53),
                Size = new Size(70, 26),
                BackColor = Theme.Card,
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };

            var lblFps = new Label
            {
                Text = "10 FPS",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Theme.Accent,
                Location = new Point(222, 56),
                Size = new Size(120, 24)
            };
            numFt.ValueChanged += (s, e) =>
            {
                lblFps.Text = string.Format("{0:0.#} FPS", 20.0 / (double)numFt.Value);
            };

            var chkInterp = new CheckBox
            {
                Text = "Enable smooth interpolation (\"interpolate\": true)",
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI", 8.8f),
                Location = new Point(20, 92),
                Size = new Size(330, 24),
                FlatStyle = FlatStyle.Flat
            };

            CheckBox chkDisk = null;
            int btnY = 128;
            if (canSaveToDisk)
            {
                chkDisk = new CheckBox
                {
                    Text = "Also save updated .png.mcmeta files to folder",
                    Checked = true,
                    ForeColor = Color.FromArgb(195, 200, 218),
                    Font = new Font("Segoe UI", 8.8f),
                    Location = new Point(20, 122),
                    Size = new Size(330, 24),
                    FlatStyle = FlatStyle.Flat
                };
                Controls.Add(chkDisk);
                btnY = 158;
            }

            var btnCancel = new FlatButton { Text = "Cancel", Location = new Point(20, btnY), Size = new Size(110, 36) };
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            var btnApply = new FlatButton
            {
                Text = "Apply Speed",
                Location = new Point(142, btnY),
                Size = new Size(208, 36),
                NormalBg = Theme.AnimPurple,
                HoverBg = Color.FromArgb(192, 118, 255),
                NormalBorder = Theme.AnimPurple,
                ForeColor = Color.White
            };
            btnApply.Click += (s, e) =>
            {
                ChosenFrametime = (int)numFt.Value;
                ChosenInterpolate = chkInterp.Checked;
                SaveToDisk = chkDisk != null && chkDisk.Checked;
                DialogResult = DialogResult.OK;
                Close();
            };

            Controls.AddRange(new Control[] { lblTitle, lblFt, numFt, lblFps, chkInterp, btnCancel, btnApply });
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(this);
        }
    }

    internal class MainForm : Form
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private PackState _pack = new PackState();
        private string _activeCat = "all";
        private string _search = "";

        private PictureBox _picIcon;
        private Label _lblPackName, _lblPackSub, _lblPackDesc;
        private Label _valTextures, _valAnimated, _valRes, _valFormat, _valSize;
        private FlowLayoutPanel _pillsPanel;
        private TextBox _txtSearch;
        private FlatButton _btnPlayPause, _btnSizeS, _btnSizeM, _btnSizeL;
        private TextureGridControl _grid;
        private Panel _selectionBar;
        private Label _lblSelCount;
        private FlatButton _btnBatchSpeed;
        private System.Windows.Forms.Timer _animTimer;

        public MainForm(string initialPath)
        {
            Text = "MC Texture Viewer";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Size = new Size(1340, 840);
            MinimumSize = new Size(920, 600);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && _grid.SelectedIds.Count > 0)
                {
                    _grid.ClearSelection();
                }
                else if (e.Control && e.KeyCode == Keys.A && !_txtSearch.Focused)
                {
                    _grid.SelectAllVisible();
                    e.SuppressKeyPress = true;
                }
            };

            DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) LoadPathAsync(files[0]);
            };

            BuildLayout();

            _animTimer = new System.Windows.Forms.Timer { Interval = 50 };
            _animTimer.Tick += (s, e) => { if (_grid.Playing && _grid.HasVisibleAnimated) _grid.Invalidate(); };
            _animTimer.Start();

            if (!string.IsNullOrWhiteSpace(initialPath))
                Shown += (s, e) => LoadPathAsync(initialPath);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(this);
        }

        private void BuildLayout()
        {
            // Left Sidebar
            var sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 285,
                BackColor = Theme.Panel,
                Padding = new Padding(20)
            };
            sidebar.Paint += (s, e) =>
            {
                using (var p = new Pen(Theme.Border))
                    e.Graphics.DrawLine(p, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
            };

            _picIcon = new PictureBox
            {
                Location = new Point(20, 20),
                Size = new Size(84, 84),
                BackColor = Theme.Card,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            sidebar.Controls.Add(_picIcon);

            _lblPackName = new Label
            {
                Text = "MC Texture Viewer",
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = Theme.Text,
                Location = new Point(20, 116),
                Size = new Size(245, 44)
            };
            sidebar.Controls.Add(_lblPackName);

            _lblPackSub = new Label
            {
                Text = "No folder or pack loaded",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Theme.Muted,
                Location = new Point(20, 162),
                Size = new Size(245, 18),
                AutoEllipsis = true
            };
            sidebar.Controls.Add(_lblPackSub);

            _lblPackDesc = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(195, 200, 218),
                Location = new Point(20, 184),
                Size = new Size(245, 42)
            };
            sidebar.Controls.Add(_lblPackDesc);

            int sy = 236;
            _valTextures = AddStatRow(sidebar, "Textures", "0", ref sy);
            _valAnimated = AddStatRow(sidebar, "Animated", "0", ref sy);
            _valRes      = AddStatRow(sidebar, "Resolution", "—", ref sy);
            _valFormat   = AddStatRow(sidebar, "Pack format", "—", ref sy);
            _valSize     = AddStatRow(sidebar, "Size", "—", ref sy);

            var bottomBox = new Panel { Dock = DockStyle.Bottom, Height = 112, BackColor = Theme.Panel };
            var btnFolder = new FlatButton
            {
                Text = "Open Folder",
                Location = new Point(0, 6),
                Size = new Size(245, 38),
                NormalBg = Theme.Accent,
                HoverBg = Color.FromArgb(184, 255, 56),
                NormalBorder = Theme.Accent,
                ForeColor = Theme.AccentText
            };
            btnFolder.Click += (s, e) => PickFolder();

            var btnZip = new FlatButton
            {
                Text = "Open .zip / .mcpack",
                Location = new Point(0, 52),
                Size = new Size(245, 36)
            };
            btnZip.Click += (s, e) => PickZip();

            var lblNote = new Label
            {
                Text = "100% native & offline · Drag & drop supported",
                Font = new Font("Segoe UI", 7.8f),
                ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(0, 92),
                Size = new Size(245, 18)
            };
            bottomBox.Controls.AddRange(new Control[] { btnFolder, btnZip, lblNote });
            sidebar.Controls.Add(bottomBox);

            // Right Main Panel
            var mainPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };

            var topBar = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(0, 62), BackColor = Theme.Bg, Padding = new Padding(16, 12, 16, 12) };
            topBar.Paint += (s, e) =>
            {
                using (var p = new Pen(Theme.Border))
                    e.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };

            var rightControls = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(12, 0, 0, 0),
                BackColor = Theme.Bg,
                WrapContents = false
            };

            _btnSizeL = new FlatButton { Text = "L", Size = new Size(38, 34), Margin = new Padding(4, 0, 0, 0) };
            _btnSizeM = new FlatButton { Text = "M", Size = new Size(38, 34), IsActive = true, Margin = new Padding(4, 0, 0, 0) };
            _btnSizeS = new FlatButton { Text = "S", Size = new Size(38, 34), Margin = new Padding(10, 0, 0, 0) };
            _btnSizeS.Click += (s, e) => SetTileSize(72, _btnSizeS);
            _btnSizeM.Click += (s, e) => SetTileSize(96, _btnSizeM);
            _btnSizeL.Click += (s, e) => SetTileSize(136, _btnSizeL);

            _txtSearch = new TextBox
            {
                Width = 190,
                Height = 32,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f),
                Margin = new Padding(10, 4, 4, 0)
            };
            _txtSearch.TextChanged += (s, e) => { _search = _txtSearch.Text.Trim(); ApplyFilter(); };

            _btnPlayPause = new FlatButton { Text = "Pause", Size = new Size(76, 34), Margin = new Padding(4, 0, 0, 0) };
            _btnPlayPause.Click += (s, e) =>
            {
                _grid.Playing = !_grid.Playing;
                _btnPlayPause.Text = _grid.Playing ? "Pause" : "Play";
                _grid.Invalidate();
            };

            rightControls.Controls.AddRange(new Control[] { _btnSizeL, _btnSizeM, _btnSizeS, _txtSearch, _btnPlayPause });

            _pillsPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Bg,
                WrapContents = true
            };

            topBar.Controls.Add(_pillsPanel);
            topBar.Controls.Add(rightControls);

            _grid = new TextureGridControl
            {
                Dock = DockStyle.Fill,
                BytesProvider = GetTextureBytes,
                OnTextureClicked = OpenDetailModal,
                OnSelectionChanged = UpdateSelectionBar
            };

            // Bottom Multi-Selection Action Bar (hidden until Ctrl+Click / Shift+Click)
            _selectionBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 58,
                BackColor = Theme.Panel,
                Visible = false,
                Padding = new Padding(16, 10, 16, 10)
            };
            _selectionBar.Paint += (s, e) =>
            {
                using (var p = new Pen(Theme.BorderStrong))
                    e.Graphics.DrawLine(p, 0, 0, _selectionBar.Width, 0);
            };

            _lblSelCount = new Label
            {
                Text = "0 selected",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Theme.Text,
                Dock = DockStyle.Left,
                Width = 340,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var selButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = Theme.Panel,
                WrapContents = false
            };

            var btnExportSel = new FlatButton
            {
                Text = "Export Selected",
                Size = new Size(146, 36),
                NormalBg = Theme.Accent,
                HoverBg = Color.FromArgb(184, 255, 56),
                NormalBorder = Theme.Accent,
                ForeColor = Theme.AccentText,
                Margin = new Padding(8, 0, 0, 0)
            };
            btnExportSel.Click += (s, e) => ExportSelectedTextures();

            _btnBatchSpeed = new FlatButton
            {
                Text = "Batch Speed",
                Size = new Size(120, 36),
                NormalBg = Theme.AnimPurple,
                HoverBg = Color.FromArgb(192, 118, 255),
                NormalBorder = Theme.AnimPurple,
                ForeColor = Color.White,
                Margin = new Padding(8, 0, 0, 0)
            };
            _btnBatchSpeed.Click += (s, e) => BatchEditSelectedSpeed();

            var btnSelectAll = new FlatButton { Text = "Select All", Size = new Size(92, 36), Margin = new Padding(8, 0, 0, 0) };
            btnSelectAll.Click += (s, e) => _grid.SelectAllVisible();

            var btnClearSel = new FlatButton { Text = "Clear", Size = new Size(72, 36), Margin = new Padding(8, 0, 0, 0) };
            btnClearSel.Click += (s, e) => _grid.ClearSelection();

            selButtons.Controls.AddRange(new Control[] { btnExportSel, _btnBatchSpeed, btnSelectAll, btnClearSel });
            _selectionBar.Controls.Add(_lblSelCount);
            _selectionBar.Controls.Add(selButtons);

            mainPanel.Controls.Add(_grid);
            mainPanel.Controls.Add(_selectionBar);
            mainPanel.Controls.Add(topBar);

            Controls.Add(mainPanel);
            Controls.Add(sidebar);
            RenderPills();
        }

        private Label AddStatRow(Control parent, string label, string val, ref int y)
        {
            var l = new Label { Text = label, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 9f), Location = new Point(20, y), Size = new Size(120, 26) };
            var v = new Label { Text = val, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9f, FontStyle.Bold), TextAlign = ContentAlignment.TopRight, Location = new Point(140, y), Size = new Size(125, 26) };
            var line = new Panel { BackColor = Theme.Border, Location = new Point(20, y + 28), Size = new Size(245, 1) };
            parent.Controls.AddRange(new Control[] { l, v, line });
            y += 35;
            return v;
        }

        private void SetTileSize(int size, FlatButton activeBtn)
        {
            _btnSizeS.IsActive = _btnSizeM.IsActive = _btnSizeL.IsActive = false;
            activeBtn.IsActive = true;
            _btnSizeS.Invalidate(); _btnSizeM.Invalidate(); _btnSizeL.Invalidate();
            _grid.TileSize = size;
        }

        private void PickFolder()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Select a Minecraft resource pack or assets/textures folder", ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    LoadPathAsync(dlg.SelectedPath);
            }
        }

        private void PickZip()
        {
            using (var dlg = new OpenFileDialog { Title = "Open Minecraft Resource Pack", Filter = "Minecraft Resource Packs (*.zip;*.mcpack)|*.zip;*.mcpack|All Files (*.*)|*.*" })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    LoadPathAsync(dlg.FileName);
            }
        }

        private void LoadPathAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            path = path.Trim().Trim('"');
            _lblPackSub.Text = "Loading...";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    PackState next = null;
                    if (Directory.Exists(path)) next = ScanFolder(path);
                    else if (File.Exists(path) && (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mcpack", StringComparison.OrdinalIgnoreCase)))
                        next = ScanZip(path);

                    if (next != null && !IsDisposed)
                    {
                        BeginInvoke((Action)(() => ApplyPack(next)));
                    }
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                        BeginInvoke((Action)(() => MessageBox.Show(this, "Failed to load:\n" + ex.Message, "MC Texture Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error)));
                }
            });
        }

        private void ApplyPack(PackState next)
        {
            _grid.ClearSelection();
            _grid.Cache.Clear();
            _pack.DisposeIcon();
            _pack = next;

            _picIcon.Image = _pack.PackIcon;
            _lblPackName.Text = Theme.StripMcCodes(string.IsNullOrEmpty(_pack.PackName) ? "Resource Pack" : _pack.PackName);
            _lblPackSub.Text = _pack.SourcePath;
            _lblPackDesc.Text = Theme.StripMcCodes(_pack.PackDescription);

            int animCount = 0;
            foreach (var t in _pack.Textures) if (t.IsAnimated) animCount++;

            _valTextures.Text = _pack.Textures.Count.ToString("N0");
            _valAnimated.Text = animCount.ToString("N0");
            _valRes.Text = _pack.Resolution;
            _valFormat.Text = _pack.PackFormat > 0 ? _pack.PackFormat.ToString() : "—";
            _valSize.Text = Theme.FormatBytes(_pack.TotalSizeBytes);

            _activeCat = "all";
            RenderPills();
            ApplyFilter();
        }

        private void RenderPills()
        {
            var counts = new Dictionary<string, int>
            {
                {"all", _pack.Textures.Count}, {"animated", 0}, {"items", 0}, {"blocks", 0}, {"entities", 0}, {"gui", 0}, {"other", 0}
            };
            foreach (var t in _pack.Textures)
            {
                if (t.IsAnimated) counts["animated"]++;
                if (counts.ContainsKey(t.Category)) counts[t.Category]++;
            }

            string[][] defs = {
                new[]{"all","All"}, new[]{"animated","Animated"}, new[]{"items","Items"},
                new[]{"blocks","Blocks"}, new[]{"entities","Entities"}, new[]{"gui","GUI"}, new[]{"other","Other"}
            };

            _pillsPanel.SuspendLayout();
            _pillsPanel.Controls.Clear();
            foreach (var d in defs)
            {
                string key = d[0], label = d[1];
                var btn = new FlatButton
                {
                    Text = string.Format("{0}  {1}", label, counts[key].ToString("N0")),
                    IsActive = (_activeCat == key),
                    ActiveBg = key == "animated" ? Theme.AnimPurple : Theme.Text,
                    ActiveFg = key == "animated" ? Color.White : Theme.Bg,
                    Margin = new Padding(0, 0, 6, 4),
                    Height = 34
                };
                var sz = TextRenderer.MeasureText(btn.Text, btn.Font);
                btn.Width = sz.Width + 24;
                btn.Click += (s, e) => { _activeCat = key; RenderPills(); ApplyFilter(); };
                _pillsPanel.Controls.Add(btn);
            }
            _pillsPanel.ResumeLayout();
        }

        private void ApplyFilter()
        {
            string q = _search.ToLowerInvariant();
            var list = new List<TextureEntry>();
            foreach (var t in _pack.Textures)
            {
                if (_activeCat == "animated" && !t.IsAnimated) continue;
                if (_activeCat != "all" && _activeCat != "animated" && t.Category != _activeCat) continue;
                if (q.Length > 0 && t.Name.ToLowerInvariant().IndexOf(q) < 0 && t.RelPath.ToLowerInvariant().IndexOf(q) < 0) continue;
                list.Add(t);
            }
            _grid.SetItems(list);
        }

        private List<TextureEntry> GetSelectedTextures()
        {
            var result = new List<TextureEntry>();
            foreach (var t in _pack.Textures)
                if (_grid.SelectedIds.Contains(t.Id)) result.Add(t);
            return result;
        }

        private void UpdateSelectionBar()
        {
            var sel = GetSelectedTextures();
            int count = sel.Count;
            int animCount = 0;
            foreach (var t in sel) if (t.IsAnimated) animCount++;

            _selectionBar.Visible = count > 0;
            _lblSelCount.Text = string.Format("{0} selected ({1} animated)  ·  Ctrl+Click / Shift+Click", count, animCount);
            _btnBatchSpeed.Visible = animCount > 0;
        }

        private void BatchEditSelectedSpeed()
        {
            var sel = GetSelectedTextures();
            var anims = new List<TextureEntry>();
            foreach (var t in sel) if (t.IsAnimated) anims.Add(t);
            if (anims.Count == 0) return;

            bool canSaveDisk = (_pack.Mode == "folder");
            using (var dlg = new BatchSpeedForm(anims.Count, canSaveDisk))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                int savedDisk = 0;
                foreach (var t in anims)
                {
                    t.ApplySpeedEdit(dlg.ChosenFrametime, dlg.ChosenInterpolate);
                    if (dlg.SaveToDisk && canSaveDisk && !string.IsNullOrEmpty(t.FullPath) && File.Exists(t.FullPath))
                    {
                        try
                        {
                            File.WriteAllText(t.FullPath + ".mcmeta", t.McmetaRaw, new UTF8Encoding(false));
                            savedDisk++;
                        }
                        catch { }
                    }
                }
                _grid.Invalidate();

                string msg = string.Format("Updated speed ({0} ticks / {1:0.#} FPS) on {2} animated textures.",
                    dlg.ChosenFrametime, 20.0 / dlg.ChosenFrametime, anims.Count);
                if (savedDisk > 0) msg += string.Format("\nSaved {0} .png.mcmeta files to disk.", savedDisk);
                MessageBox.Show(this, msg, "Batch Speed Updated", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void ExportSelectedTextures()
        {
            var sel = GetSelectedTextures();
            if (sel.Count == 0) return;

            using (var dlg = new FolderBrowserDialog { Description = string.Format("Choose destination folder to export {0} selected textures", sel.Count) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string outDir = dlg.SelectedPath;

                int exported = 0, mcmetaCount = 0;
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var t in sel)
                {
                    byte[] png = GetTextureBytes(t);
                    if (png == null) continue;

                    string baseName = Path.GetFileNameWithoutExtension(t.Name);
                    string ext = Path.GetExtension(t.Name);
                    string candidate = t.Name;
                    int suffix = 2;
                    while (usedNames.Contains(candidate))
                        candidate = string.Format("{0}_{1}{2}", baseName, suffix++, ext);
                    usedNames.Add(candidate);

                    string destPng = Path.Combine(outDir, candidate);
                    File.WriteAllBytes(destPng, png);
                    exported++;

                    if (t.IsAnimated)
                    {
                        string mc = !string.IsNullOrEmpty(t.McmetaRaw)
                            ? t.McmetaRaw
                            : t.BuildEditedMcmeta(t.Frametime > 0 ? t.Frametime : 2, t.Interpolate);
                        File.WriteAllText(destPng + ".mcmeta", mc, new UTF8Encoding(false));
                        mcmetaCount++;
                    }
                }

                MessageBox.Show(this,
                    string.Format("Exported {0} textures ({1} with .png.mcmeta) to:\n{2}", exported, mcmetaCount, outDir),
                    "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private byte[] GetTextureBytes(TextureEntry tex)
        {
            if (_pack.Mode == "folder")
                return File.Exists(tex.FullPath) ? File.ReadAllBytes(tex.FullPath) : null;
            byte[] b;
            return _pack.ZipCache.TryGetValue(tex.RelPath, out b) ? b : null;
        }

        private void OpenDetailModal(TextureEntry tex)
        {
            byte[] png = GetTextureBytes(tex);
            if (png == null) return;
            Action reveal = () =>
            {
                if (_pack.Mode == "folder" && File.Exists(tex.FullPath))
                    Process.Start("explorer.exe", "/select,\"" + tex.FullPath + "\"");
                else if (_pack.Mode == "zip" && File.Exists(_pack.SourcePath))
                    Process.Start("explorer.exe", "/select,\"" + _pack.SourcePath + "\"");
            };
            bool canSaveInPlace = (_pack.Mode == "folder" && !string.IsNullOrEmpty(tex.FullPath) && File.Exists(tex.FullPath));
            using (var dlg = new TextureDetailForm(tex, png, reveal, canSaveInPlace, () => _grid.Invalidate()))
                dlg.ShowDialog(this);
        }

        // --- Scanning Logic ---
        private static PackState ScanFolder(string folderPath)
        {
            var state = new PackState
            {
                Mode = "folder",
                SourcePath = folderPath,
                PackName = Path.GetFileName(folderPath.TrimEnd('\\', '/'))
            };

            string pm = Path.Combine(folderPath, "pack.mcmeta");
            if (File.Exists(pm)) ParsePackMcmeta(File.ReadAllText(pm, Encoding.UTF8), state);

            string pi = Path.Combine(folderPath, "pack.png");
            if (File.Exists(pi)) state.PackIcon = LoadBitmapSafe(File.ReadAllBytes(pi));

            string[] files = Directory.GetFiles(folderPath, "*.png", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            var resCounts = new Dictionary<int, int>();
            int id = 0;
            foreach (string file in files)
            {
                string rel = GetRelativePath(folderPath, file).Replace('\\', '/');
                if (rel.Equals("pack.png", StringComparison.OrdinalIgnoreCase)) continue;
                var fi = new FileInfo(file);
                state.TotalSizeBytes += fi.Length;

                int w, h;
                if (!ReadPngDimsFile(file, out w, out h)) continue;

                string mp = file + ".mcmeta";
                bool hasMc = File.Exists(mp);
                string mcRaw = hasMc ? File.ReadAllText(mp, Encoding.UTF8) : null;
                var te = BuildEntry(id++, Path.GetFileName(file), rel, file, w, h, fi.Length, hasMc, mcRaw);
                state.Textures.Add(te);
                if (te.FrameWidth > 0 && te.FrameWidth == te.FrameHeight)
                    resCounts[te.FrameWidth] = (resCounts.ContainsKey(te.FrameWidth) ? resCounts[te.FrameWidth] : 0) + 1;
            }
            state.Resolution = DominantRes(resCounts);
            return state;
        }

        private static PackState ScanZip(string zipPath)
        {
            byte[] zipBytes = File.ReadAllBytes(zipPath);
            var state = new PackState
            {
                Mode = "zip",
                SourcePath = zipPath,
                PackName = Path.GetFileNameWithoutExtension(zipPath),
                TotalSizeBytes = zipBytes.Length
            };

            var mcMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pngs = new List<Tuple<string, byte[]>>();

            using (var ms = new MemoryStream(zipBytes))
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                string prefix = DetectCommonRoot(archive);
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string rel = entry.FullName.Replace('\\', '/');
                    if (!string.IsNullOrEmpty(prefix) && rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        rel = rel.Substring(prefix.Length);

                    if (rel.Equals("pack.mcmeta", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var sr = new StreamReader(entry.Open(), Encoding.UTF8))
                            ParsePackMcmeta(sr.ReadToEnd(), state);
                    }
                    else if (rel.Equals("pack.png", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var s = entry.Open())
                        using (var buf = new MemoryStream()) { s.CopyTo(buf); state.PackIcon = LoadBitmapSafe(buf.ToArray()); }
                    }
                    else if (rel.EndsWith(".png.mcmeta", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var sr = new StreamReader(entry.Open(), Encoding.UTF8))
                            mcMap[rel] = sr.ReadToEnd();
                    }
                    else if (rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var s = entry.Open())
                        using (var buf = new MemoryStream()) { s.CopyTo(buf); pngs.Add(Tuple.Create(rel, buf.ToArray())); }
                    }
                }
            }

            pngs.Sort((a, b) => string.Compare(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase));
            var resCounts = new Dictionary<int, int>();
            int id = 0;

            foreach (var item in pngs)
            {
                int w, h;
                if (!ReadPngDimsBytes(item.Item2, out w, out h)) continue;
                state.ZipCache[item.Item1] = item.Item2;
                string mcRaw;
                bool hasMc = mcMap.TryGetValue(item.Item1 + ".mcmeta", out mcRaw);
                string fn = item.Item1.Contains("/") ? item.Item1.Substring(item.Item1.LastIndexOf('/') + 1) : item.Item1;
                var te = BuildEntry(id++, fn, item.Item1, null, w, h, item.Item2.Length, hasMc, mcRaw);
                state.Textures.Add(te);
                if (te.FrameWidth > 0 && te.FrameWidth == te.FrameHeight)
                    resCounts[te.FrameWidth] = (resCounts.ContainsKey(te.FrameWidth) ? resCounts[te.FrameWidth] : 0) + 1;
            }
            state.Resolution = DominantRes(resCounts);
            return state;
        }

        private static TextureEntry BuildEntry(int id, string name, string rel, string full, int w, int h, long size, bool hasMc, string mcRaw)
        {
            string cat = Categorize(rel);
            int fw = w, fh = h, count = 1;
            bool isAnim = false, interp = false;
            int frametime = hasMc ? 1 : 2;
            var steps = new List<AnimStep>();

            if (hasMc && !string.IsNullOrEmpty(mcRaw))
            {
                try
                {
                    var obj = Json.Deserialize<Dictionary<string, object>>(mcRaw);
                    if (obj != null && obj.ContainsKey("animation"))
                    {
                        var anim = obj["animation"] as Dictionary<string, object>;
                        int cw = (anim != null && anim.ContainsKey("width")) ? Convert.ToInt32(anim["width"]) : 0;
                        int ch = (anim != null && anim.ContainsKey("height")) ? Convert.ToInt32(anim["height"]) : 0;
                        if (cw > 0 && ch > 0) { fw = cw; fh = ch; }
                        else if (cw > 0) { fw = cw; fh = cw; }
                        else if (ch > 0) { fw = w; fh = ch; }
                        else if (h > w && w > 0 && (h % w == 0)) { fw = w; fh = w; }

                        if (fh > 0 && h > fh) { count = h / fh; if (count > 1) isAnim = true; }
                        if (anim != null && anim.ContainsKey("frametime")) frametime = Math.Max(1, Convert.ToInt32(anim["frametime"]));
                        if (anim != null && anim.ContainsKey("interpolate")) interp = Convert.ToBoolean(anim["interpolate"]);

                        if (isAnim && anim != null && anim.ContainsKey("frames") && anim["frames"] is object[])
                        {
                            foreach (var fObj in (object[])anim["frames"])
                            {
                                if (fObj is int || fObj is long)
                                    steps.Add(new AnimStep { FrameIndex = Math.Abs(Convert.ToInt32(fObj)) % count, DurationMs = frametime * 50 });
                                else if (fObj is Dictionary<string, object>)
                                {
                                    var fd = (Dictionary<string, object>)fObj;
                                    int idx = fd.ContainsKey("index") ? Math.Abs(Convert.ToInt32(fd["index"])) % count : 0;
                                    int t = fd.ContainsKey("time") ? Math.Max(1, Convert.ToInt32(fd["time"])) : frametime;
                                    steps.Add(new AnimStep { FrameIndex = idx, DurationMs = t * 50 });
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (!isAnim && w > 0 && h >= w * 2 && (h % w == 0) && cat != "gui" && cat != "entities")
            {
                int c = h / w;
                if (c >= 2 && c <= 256) { isAnim = true; fw = w; fh = w; count = c; }
            }

            if (isAnim && steps.Count == 0)
            {
                for (int i = 0; i < count; i++)
                    steps.Add(new AnimStep { FrameIndex = i, DurationMs = frametime * 50 });
            }

            int totalMs = 0;
            foreach (var s in steps) totalMs += s.DurationMs;

            return new TextureEntry
            {
                Id = id, Name = name, RelPath = rel, FullPath = full, Category = cat,
                Width = w, Height = h, SizeBytes = size, IsAnimated = isAnim,
                FrameCount = count, FrameWidth = fw, FrameHeight = fh,
                HasMcmeta = hasMc, McmetaRaw = mcRaw, Steps = steps, TotalAnimMs = totalMs, Frametime = frametime, Interpolate = interp
            };
        }

        private static string Categorize(string p)
        {
            p = p.ToLowerInvariant();
            if (p.Contains("/item/") || p.Contains("/items/") || p.Contains("/cit/")) return "items";
            if (p.Contains("/block/") || p.Contains("/blocks/")) return "blocks";
            if (p.Contains("/entity/") || p.Contains("/entities/") || p.Contains("/mob/") || p.Contains("/models/armor/")) return "entities";
            if (p.Contains("/gui/") || p.Contains("/hud/") || p.Contains("/font/")) return "gui";
            return "other";
        }

        private static void ParsePackMcmeta(string text, PackState state)
        {
            try
            {
                var root = Json.Deserialize<Dictionary<string, object>>(text);
                if (root != null && root.ContainsKey("pack"))
                {
                    var pack = root["pack"] as Dictionary<string, object>;
                    if (pack != null)
                    {
                        if (pack.ContainsKey("pack_format")) state.PackFormat = Convert.ToInt32(pack["pack_format"]);
                        if (pack.ContainsKey("description")) state.PackDescription = FlattenDesc(pack["description"]);
                    }
                }
            }
            catch { }
        }

        private static string FlattenDesc(object obj)
        {
            if (obj == null) return "";
            if (obj is string) return (string)obj;
            var d = obj as Dictionary<string, object>;
            if (d != null)
            {
                var sb = new StringBuilder();
                if (d.ContainsKey("text")) sb.Append(Convert.ToString(d["text"]));
                if (d.ContainsKey("extra") && d["extra"] is object[])
                    foreach (var x in (object[])d["extra"]) sb.Append(FlattenDesc(x));
                return sb.ToString();
            }
            var arr = obj as object[];
            if (arr != null)
            {
                var sb = new StringBuilder();
                foreach (var x in arr) sb.Append(FlattenDesc(x));
                return sb.ToString();
            }
            return Convert.ToString(obj);
        }

        private static Bitmap LoadBitmapSafe(byte[] bytes)
        {
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var tmp = new Bitmap(ms))
                    return new Bitmap(tmp);
            }
            catch { return null; }
        }

        private static string DetectCommonRoot(ZipArchive archive)
        {
            string root = null;
            foreach (var e in archive.Entries)
            {
                string p = e.FullName.Replace('\\', '/');
                int s = p.IndexOf('/');
                if (s < 0) return "";
                string first = p.Substring(0, s + 1);
                if (root == null) root = first;
                else if (!root.Equals(first, StringComparison.OrdinalIgnoreCase)) return "";
            }
            return (root != null && !root.Equals("assets/", StringComparison.OrdinalIgnoreCase)) ? root : "";
        }

        private static bool ReadPngDimsFile(string path, out int w, out int h)
        {
            w = 0; h = 0;
            try
            {
                byte[] buf = new byte[24];
                using (var fs = File.OpenRead(path)) { if (fs.Read(buf, 0, 24) < 24) return false; }
                return ReadPngDimsBytes(buf, out w, out h);
            }
            catch { return false; }
        }

        private static bool ReadPngDimsBytes(byte[] d, out int w, out int h)
        {
            w = 0; h = 0;
            if (d == null || d.Length < 24 || d[0] != 0x89 || d[1] != 0x50 || d[2] != 0x4E || d[3] != 0x47) return false;
            w = (d[16] << 24) | (d[17] << 16) | (d[18] << 8) | d[19];
            h = (d[20] << 24) | (d[21] << 16) | (d[22] << 8) | d[23];
            return w > 0 && h > 0;
        }

        private static string DominantRes(Dictionary<int, int> counts)
        {
            int best = 0, bestC = 0;
            foreach (var kv in counts) if (kv.Value > bestC) { bestC = kv.Value; best = kv.Key; }
            return best > 0 ? (best + " × " + best) : "Mixed";
        }

        private static string GetRelativePath(string root, string full)
        {
            if (!root.EndsWith("\\") && !root.EndsWith("/")) root += "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : full;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string initial = (args != null && args.Length > 0) ? args[0] : null;
            Application.Run(new MainForm(initial));
        }
    }
}
