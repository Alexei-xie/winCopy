using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinCopy {
    // Native ListBox paints through WM_DRAWITEM. Compose each row before presenting it.
    sealed class BufferedRows : ListBox {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool InvalidateRect(IntPtr window, ref NativeRect bounds, bool erase);
        struct NativeRect { public int Left, Top, Right, Bottom; }
        public int HoverIndex { get; private set; }
        public BufferedRows() {
            HoverIndex = -1;
            DrawMode = DrawMode.OwnerDrawFixed;
            IntegralHeight = false;
            BorderStyle = BorderStyle.None;
            BackColor = Color.White;
        }
        void RedrawRow(int index) {
            if (index < 0 || index >= Items.Count || !IsHandleCreated) return;
            var r = Rectangle.Intersect(ClientRectangle, GetItemRectangle(index));
            if (r.Width <= 0 || r.Height <= 0) return;
            var bounds = new NativeRect { Left=r.Left, Top=r.Top, Right=r.Right, Bottom=r.Bottom };
            InvalidateRect(Handle, ref bounds, false);
        }
        public void SetHover(int index) {
            if (HoverIndex == index) return;
            int previous = HoverIndex;
            HoverIndex = index;
            RedrawRow(previous);
            RedrawRow(index);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            SetHover(IndexFromPoint(e.Location));
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) {
            SetHover(-1);
            base.OnMouseLeave(e);
        }
        protected override void OnDrawItem(DrawItemEventArgs e) {
            if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            using (var frame = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds)) {
                frame.Graphics.ResetTransform();
                var bounds = new Rectangle(Point.Empty, e.Bounds.Size);
                frame.Graphics.FillRectangle(Brushes.White, bounds);
                base.OnDrawItem(new DrawItemEventArgs(frame.Graphics, Font, bounds, e.Index, e.State, ForeColor, BackColor));
                frame.Render();
            }
        }
    }

    public partial class MainWindow {
        readonly Label activityLabel=new Label();
        readonly ToolTip tips=new ToolTip();
        void BuildBrand(TableLayoutPanel header) {
            var brand=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            var title=new Label {Text="winCopy",Font=new Font(Font.FontFamily,14,FontStyle.Bold),ForeColor=Ink,AutoSize=true,Location=new Point(40,2)};
            activityLabel.Text="";activityLabel.ForeColor=Muted;activityLabel.Font=new Font(Font.FontFamily,9);activityLabel.AutoEllipsis=true;activityLabel.Size=new Size(190,24);activityLabel.Location=new Point(142,9);
            {var mark=new PictureBox {Image=Brand.LoadLogo(),SizeMode=PictureBoxSizeMode.Zoom,Size=new Size(31,31),Location=new Point(0,2)}; brand.Controls.Add(mark); mark.Disposed+=delegate{if(mark.Image!=null)mark.Image.Dispose();}; EnableWindowDrag(mark);}brand.Controls.Add(title);brand.Controls.Add(activityLabel);header.Controls.Add(brand,0,0);EnableWindowDrag(brand);EnableWindowDrag(title);EnableWindowDrag(activityLabel);
        }
        Button primaryAction, copyAction;
        bool resetSelection;
        void SetupListMouse() {
            list.MouseMove += delegate(object sender, MouseEventArgs e) {
                int index = list.IndexFromPoint(e.Location);
                list.Cursor = index >= 0 && e.X >= list.ClientSize.Width - 54 ? Cursors.Hand : Cursors.Default;
            };
            list.MouseClick += delegate(object sender, MouseEventArgs e) {
                int index = list.IndexFromPoint(e.Location);
                if (e.Button == MouseButtons.Left && e.X >= list.ClientSize.Width - 54 && index >= 0)
                    UseClip((Clip)list.Items[index], false, true);
            };
            list.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left && e.X < list.ClientSize.Width - 54 && list.IndexFromPoint(e.Location) >= 0)
                    UseSelected(false, false);
            };
        }
        void DrawModernItem(object sender,DrawItemEventArgs e) {
            if(e.Index<0)return;var c=(Clip)list.Items[e.Index];bool selected=(e.State&DrawItemState.Selected)!=0;var r=e.Bounds;
            var card=new Rectangle(r.X+2,r.Y+3,r.Width-5,r.Height-6);
            Design.Surface(e.Graphics,card,selected?Color.FromArgb(237,235,255):e.Index==list.HoverIndex?Design.Canvas:Color.White,11,selected?Color.FromArgb(215,212,248):Color.Empty);
            Design.Surface(e.Graphics,new Rectangle(r.X+12,r.Y+11,34,34),c.Pinned?Color.FromArgb(255,242,207):c.Snippet?Color.FromArgb(215,248,237):c.Files!=null?Color.FromArgb(223,239,255):Color.FromArgb(237,235,255),9,Color.Empty);
            string icon=c.Pinned?"★":c.Kind=="图片"?"▧":c.Snippet?"片":"T";
            var thumb=c.Image==null?null:thumbnails.Get(c);
            if(thumb!=null){e.Graphics.DrawImage(thumb,new Rectangle(r.X+10,r.Y+8,40,40));if(c.Pinned)TextRenderer.DrawText(e.Graphics,"★",Font,new Rectangle(r.X+35,r.Y+8,18,20),Accent);}
            else if(c.Files!=null && !c.Pinned) {
                int x=r.X+21, y=r.Y+18;
                using(var pen=new Pen(Color.RoyalBlue,1.5f)) {
                    e.Graphics.DrawPolygon(pen,new[]{new Point(x,y),new Point(x+10,y),new Point(x+16,y+6),new Point(x+16,y+20),new Point(x,y+20)});
                    e.Graphics.DrawLines(pen,new[]{new Point(x+10,y),new Point(x+10,y+6),new Point(x+16,y+6)});
                    e.Graphics.DrawLine(pen,x+4,y+11,x+12,y+11);
                    e.Graphics.DrawLine(pen,x+4,y+15,x+10,y+15);
                }
            }
            else TextRenderer.DrawText(e.Graphics,icon,Font,new Rectangle(r.X+12,r.Y+11,34,34),c.Pinned?Color.DarkGoldenrod:c.Snippet?Color.Teal:Accent,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            var query=search.Text.Trim();var titleText=c.Preview;
            if(query.Length>0&&titleText.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0&&(c.Text??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)titleText=c.Text;
            SearchPresentation.Draw(e.Graphics,SearchPresentation.Excerpt(titleText,query),query,Font,new Rectangle(r.X+58,r.Y+5,r.Width-116,24),Ink);
            using(var small=new Font(Font.FontFamily,8.5f))SearchPresentation.Draw(e.Graphics,SearchPresentation.Excerpt((c.Snippet?c.Group+(c.IsTemplate?" · 模板":"")+(String.IsNullOrEmpty(c.ShortcutKey)?"":" · 快捷键 "+c.ShortcutKey):c.Kind)+"  ·  "+c.Created.ToString(c.Created.Date==DateTime.Today?"HH:mm":"MM/dd HH:mm")+(String.IsNullOrEmpty(c.Source)?"":"  ·  "+c.Source),query),query,small,new Rectangle(r.X+58,r.Y+29,r.Width-116,20),Muted);
            if(selected || e.Index==list.HoverIndex)
                TextRenderer.DrawText(e.Graphics,"复制",status.Font,new Rectangle(r.Right-54,r.Y,50,r.Height),Accent,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
        }
        void BuildActions(TableLayoutPanel layout) {
            var footer=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=5,Margin=new Padding(0,6,0,0)};
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,86));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,68));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,76));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));
            var add=CompactButton("＋ 新建",delegate{EditSnippet(null);},80);var pin=CompactButton("收藏",TogglePin,62);var copy=CompactButton("复制",delegate{UseSelected(false,true);},70);var paste=CompactButton("粘贴  ↵",delegate{UseSelected(false,false);},112);
            pinAction=pin;primaryAction=paste;copyAction=copy;
            paste.BackColor=Accent;paste.ForeColor=Color.White;
            footer.Controls.Add(add,0,0);footer.Controls.Add(pin,1,0);footer.Controls.Add(copy,3,0);footer.Controls.Add(paste,4,0);
            tips.SetToolTip(add,"把常用文字保存为片段");tips.SetToolTip(pin,"收藏或取消收藏当前记录");tips.SetToolTip(copy,"只复制，不切换窗口 · Ctrl + Enter");tips.SetToolTip(paste,"粘贴到之前的应用 · Enter");layout.Controls.Add(footer,0,6);
        }
    }
}
