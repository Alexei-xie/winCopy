using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace WinCopy {
    // Paint a single scrollable row rather than clipping an overflowing FlowLayoutPanel.
    public class GroupStrip : Control {
        public event Action<string> Selected;
        readonly List<string> items = new List<string>();
        string active = "";
        int offset;
        public GroupStrip() { DoubleBuffered = true; TabStop = true; Cursor = Cursors.Hand; AccessibleName = "历史分类"; }
        public void SetItems(IEnumerable<string> values, string selected) {
            var incoming = values.ToList();
            if (!items.SequenceEqual(incoming)) { items.Clear(); items.AddRange(incoming); }
            active = selected; ClampOffset(); Invalidate();
        }
        int ItemWidth(string text) { return Math.Min(180, Math.Max(46, TextRenderer.MeasureText(text, Font).Width + 20)); }
        int TotalWidth { get { return items.Sum(x => ItemWidth(x) + 4); } }
        int ViewWidth { get { return Math.Max(1, Width - (TotalWidth > Width ? 42 : 0)); } }
        void ClampOffset() { offset = Math.Max(0, Math.Min(offset, Math.Max(0, TotalWidth - ViewWidth))); }
        int Hit(int x) { int left = -offset; for (int i = 0; i < items.Count; i++) { int w = ItemWidth(items[i]); if (x >= left && x < left + w) return i; left += w + 4; } return -1; }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e); var state = e.Graphics.Save(); e.Graphics.SetClip(new Rectangle(0, 0, ViewWidth, Height)); int left = -offset;
            for (int i = 0; i < items.Count; i++) {
                int width = ItemWidth(items[i]); var rect = new Rectangle(left, 1, width, Math.Max(1, Height-3)); bool selected = items[i] == active;
                Design.Surface(e.Graphics, new Rectangle(rect.X+1,rect.Y+1,rect.Width-2,rect.Height-2), selected ? Design.Accent : BackColor, 10, Color.Empty);
                TextRenderer.DrawText(e.Graphics, items[i], Font, rect, selected ? Color.White : ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
                left += width + 4;
            }
            e.Graphics.Restore(state);
            if (TotalWidth > Width) { using(var cover = new SolidBrush(BackColor)) e.Graphics.FillRectangle(cover, new Rectangle(Width-42,0,42,Height)); TextRenderer.DrawText(e.Graphics, "‹", Font, new Rectangle(Width-40,0,20,Height), ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); TextRenderer.DrawText(e.Graphics, "›", Font, new Rectangle(Width-20,0,20,Height), ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; Focus();
            if (e.X >= ViewWidth && TotalWidth > Width) { offset += e.X < Width-20 ? -90 : 90; ClampOffset(); Invalidate(); return; }
            int i = Hit(e.X);
            if (i >= 0 && Selected != null) Selected(items[i]);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { offset -= Math.Sign(e.Delta)*85; ClampOffset(); Invalidate(); base.OnMouseWheel(e); }
        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); int i = items.IndexOf(active); if ((e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) && items.Count > 0) { i = Math.Max(0, Math.Min(items.Count-1, i + (e.KeyCode == Keys.Left ? -1 : 1))); if (Selected != null) Selected(items[i]); offset = Math.Max(0, items.Take(i).Sum(x => ItemWidth(x)+4) - ViewWidth/2); ClampOffset(); Invalidate(); e.Handled = true; } }
    }
}
