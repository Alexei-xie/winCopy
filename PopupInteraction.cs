using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace WinCopy {
    public partial class MainWindow {
        readonly GroupStrip groupStrip = new GroupStrip();
        Button sectionSwitch, clear, groupButton;
        readonly Label sectionLabel = new Label();
        bool movingPopup;
        Point moveStart, windowStart;
        void BuildGroupStrip(TableLayoutPanel layout) {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            groupStrip.Dock = DockStyle.Fill; groupStrip.Margin = new Padding(0,0,6,0); groupStrip.Font = new Font(Font.FontFamily, 9); groupStrip.BackColor = BackColor; groupStrip.ForeColor = Ink;
            groupStrip.Selected += delegate(string name) { view = name; resetSelection = true; RefreshItems(); };
            row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var host = new Panel { Height=36, Dock=DockStyle.Fill, Margin=new Padding(0,0,6,0) };
            groupButton = CompactButton("所有分组", ToggleGroups, 200);
            groupButton.Dock = DockStyle.Fill;
            groupButton.ForeColor = Accent;
            tips.SetToolTip(groupButton, "查找、切换或排序分组 · Ctrl + G");
            host.Controls.Add(groupStrip);
            host.Controls.Add(groupButton);
            sectionSwitch = CompactButton("常用片段", delegate { CloseGroups(); view = view == "常用片段" ? "全部历史" : "常用片段"; resetSelection = true; RefreshItems(); search.Focus(); }, 82);
            row.Controls.Add(host,0,0); row.Controls.Add(sectionSwitch,1,0); layout.Controls.Add(row,0,2);
            sectionLabel.AutoEllipsis = true; sectionLabel.Dock = DockStyle.Fill; sectionLabel.ForeColor = Muted; sectionLabel.TextAlign = ContentAlignment.MiddleLeft; var section=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding.Empty}; section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); section.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,88)); section.Controls.Add(sectionLabel,0,0); clear=CompactButton("清空历史",ClearHistory,84); clear.Height=28; clear.ForeColor=Design.Muted; tips.SetToolTip(clear,"清空全部普通历史，保留收藏和片段"); section.Controls.Add(clear,1,0); layout.Controls.Add(section,0,3);
        }
        void SyncGroupStrip() {
            bool snippets = view == "常用片段";
            if (!snippets) CloseGroups();
            sectionSwitch.Text = snippets ? "返回历史" : "常用片段";
            groupStrip.Visible = !snippets;
            groupButton.Visible = snippets;
            clear.Visible = view == "全部历史" && search.TextLength == 0 && db.Items.Any(x => !x.Pinned && !x.Snippet);
            sectionLabel.Text = snippets ? "常用片段" : view == "全部历史" ? "最近复制" : view;
            if (snippets) {
                UpdateGroupButton();
                if (groupPanel.Visible) LoadGroups();
            } else groupStrip.SetItems(new[] { "全部历史", "收藏", "文本", "图片", "文件" }, view);
        }
        readonly RoundedPanel groupPanel = new RoundedPanel { Dock=DockStyle.Fill, Visible=false, Radius=8 };
        readonly TextBox groupSearch = new TextBox { AccessibleName="搜索分组" };
        readonly BufferedRows groupRows = new BufferedRows { Dock=DockStyle.Fill, ItemHeight=36, Cursor=Cursors.Hand, AccessibleName="片段分组" };
        readonly Label groupHint = new Label { Dock=DockStyle.Bottom, Height=26, ForeColor=Design.Muted, TextAlign=ContentAlignment.MiddleLeft };
        System.Collections.Generic.Dictionary<string,int> groupCounts;
        string[] orderedGroups;
        int totalSnippets;
        int dragIndex = -1;
        Point dragStart;
        bool sorting;

        void BuildGroupPanel(Panel host) {
            groupPanel.BackColor = Color.White;
            groupPanel.BorderColor = Color.White;
            var box = Design.Input(groupSearch);
            box.Dock = DockStyle.Top;
            box.Height = 40;
            groupSearch.HandleCreated += delegate { SendMessage(groupSearch.Handle, 0x1501, (IntPtr)1, "输入分组名称…"); };
            groupSearch.TextChanged += delegate { if (groupPanel.Visible) FilterGroups(); };
            groupRows.DrawItem += DrawGroup;
            groupRows.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Left) return;
                dragIndex = groupRows.IndexFromPoint(e.Location);
                dragStart = e.Location;
                sorting = false;
            };
            groupRows.MouseMove += MoveGroup;
            groupRows.MouseUp += EndGroup;
            groupHint.Font = new Font(Font.FontFamily, 9);
            groupPanel.Controls.Add(groupRows);
            groupPanel.Controls.Add(box);
            groupPanel.Controls.Add(groupHint);
            host.Controls.Add(groupPanel);
            VisibleChanged += delegate { if (!Visible) CloseGroups(); };
            search.Enter += delegate { CloseGroups(); };
        }
        void UpdateGroupButton() {
            string name = activeGroup ?? "所有分组";
            groupButton.Text = groupPanel.Visible ? "收起分组  ∧" : "分组   /   " + name + "    ∨";
            groupButton.AccessibleName = "切换分组，当前为" + name;
        }
        void ToggleGroups() {
            if (groupPanel.Visible) { CloseGroups(); search.Focus(); return; }
            groupSearch.Clear();
            groupPanel.BringToFront();
            list.Visible = emptyState.Visible = false;
            groupPanel.Show();
            primaryAction.Enabled = copyAction.Enabled = pinAction.Enabled = false;
            SetStatus(DefaultStatus);
            LoadGroups();
            UpdateGroupButton();
            groupSearch.Focus();
        }
        void CloseGroups() {
            if (groupPanel.IsDisposed || Disposing || IsDisposed) return;
            bool wasOpen = groupPanel.Visible;
            groupPanel.Hide();
            if (wasOpen) {
                primaryAction.Enabled = copyAction.Enabled = pinAction.Enabled = Selected != null;
                SetStatus(DefaultStatus);
            }
            list.Visible = true;
            emptyState.Visible = list.Items.Count == 0;
            if (emptyState.Visible) emptyState.BringToFront();
            if (groupButton != null) UpdateGroupButton();
            dragIndex = -1;
            sorting = false;
        }
        void LoadGroups() {
            groupCounts = db.Items.Where(x=>x.Snippet).GroupBy(x=>x.Group).ToDictionary(g=>g.Key,g=>g.Count());
            totalSnippets = groupCounts.Values.Sum();
            orderedGroups = db.GetGroups();
            FilterGroups();
        }
        void FilterGroups() {
            string query = groupSearch.Text.Trim();
            dragIndex = -1;
            sorting = false;
            var names = orderedGroups.Where(x=>Matches(x,query)).ToArray();
            groupRows.BeginUpdate();
            groupRows.SetHover(-1);
            groupRows.Items.Clear();
            if (query.Length == 0) groupRows.Items.Add("所有分组");
            groupRows.Items.AddRange(names);
            int index = Array.IndexOf(names, activeGroup);
            if (groupRows.Items.Count > 0) groupRows.SelectedIndex = index < 0 || query.Length > 0 ? 0 : index + 1;
            groupRows.EndUpdate();
            groupHint.Text = names.Length == 0 ? (query.Length == 0 ? "新建片段后会在这里显示分组" : "没有匹配的分组") :
                names.Length + " 个分组    " + (query.Length == 0 ? "上下拖动调整顺序" : "清空分组搜索后可调整顺序");
        }
        void DrawGroup(object sender, DrawItemEventArgs e) {
            bool all = e.Index == 0 && groupSearch.Text.Trim().Length == 0;
            string name = (string)groupRows.Items[e.Index];
            bool current = all ? activeGroup == null : name == activeGroup;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            int width = e.Bounds.Width;
            if (selected || e.Index == groupRows.HoverIndex)
                Design.Surface(e.Graphics,new Rectangle(1,2,width-3,32),selected?Color.FromArgb(237,235,255):Design.Canvas,9,Color.Empty);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics,current ? "✓" : all ? "" : "≡",Font,new Rectangle(6,0,26,36),current?Accent:Muted,flags|TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics,name,Font,new Rectangle(36,0,width-104,36),current?Accent:Ink,flags|TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics,(all ? totalSnippets : groupCounts[name]).ToString(),groupHint.Font,new Rectangle(width-64,0,54,36),Muted,flags|TextFormatFlags.Right);
        }
        void MoveGroup(object sender, MouseEventArgs e) {
            if (dragIndex <= 0 || e.Button != MouseButtons.Left || groupSearch.Text.Trim().Length != 0) return;
            if (Math.Abs(e.Y-dragStart.Y) >= SystemInformation.DragSize.Height) sorting = true;
            if (!sorting) return;
            if (e.Y < 12 && groupRows.TopIndex > 0) groupRows.TopIndex--;
            if (e.Y > groupRows.Height-12 && groupRows.TopIndex < groupRows.Items.Count-1) groupRows.TopIndex++;
        }
        void EndGroup(object sender, MouseEventArgs e) {
            int from = dragIndex;
            dragIndex = -1;
            int to = groupRows.IndexFromPoint(e.Location);
            if (e.Button != MouseButtons.Left || from < 0 || to < 0 || !groupRows.ClientRectangle.Contains(e.Location)) return;
            if (!sorting) { if (from == to) ChooseGroup(to); return; }
            sorting = false;
            if (from == to || from == 0 || groupSearch.Text.Trim().Length != 0) return;
            var names = groupRows.Items.Cast<string>().Skip(1).ToList();
            string name = names[from-1];
            names.RemoveAt(from-1);
            names.Insert(Math.Max(0,to-1), name);
            db.GroupOrder = names;
            save.Stop();
            save.Start();
            RefreshItems();
            groupRows.SelectedIndex = Math.Max(1,to);
        }
        void ChooseGroup(int index) {
            if (index < 0) return;
            activeGroup = index == 0 && groupSearch.Text.Trim().Length == 0 ? null : (string)groupRows.Items[index];
            CloseGroups();
            resetSelection = true;
            RefreshItems();
            search.Focus();
        }
        bool HandleGroupKey(KeyEventArgs e) {
            if (e.KeyCode == Keys.Escape) { CloseGroups(); search.Focus(); }
            else if (e.KeyCode == Keys.Enter) ChooseGroup(groupRows.SelectedIndex);
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) {
                if (groupRows.Items.Count > 0)
                    groupRows.SelectedIndex = Math.Max(0, Math.Min(groupRows.Items.Count-1, groupRows.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1)));
            } else if (e.KeyData == (Keys.Control | Keys.F)) { groupSearch.Focus(); groupSearch.SelectAll(); }
            else return false;
            e.SuppressKeyPress = true;
            return true;
        }
        void EnableWindowDrag(Control control) {
            control.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button != MouseButtons.Left) return; movingPopup = true; moveStart = Cursor.Position; windowStart = Location; control.Capture = true; };
            control.MouseMove += delegate { if (movingPopup && control.Capture) { var p = Cursor.Position; Location = new Point(windowStart.X + p.X-moveStart.X, windowStart.Y + p.Y-moveStart.Y); } };
            control.MouseUp += delegate(object s, MouseEventArgs e) { if (!movingPopup || e.Button != MouseButtons.Left) return; movingPopup = false; control.Capture = false; var area = Screen.FromRectangle(Bounds).WorkingArea; Location = ClampPosition(Location,area); db.PopupPositionSet = true; db.PopupX = Left; db.PopupY = Top; save.Stop(); save.Start(); };
            control.MouseCaptureChanged += delegate { if (!control.Capture) movingPopup = false; };
        }
        Point ClampPosition(Point point, Rectangle area) { return new Point(Math.Max(area.Left, Math.Min(point.X, area.Right-Width)), Math.Max(area.Top, Math.Min(point.Y,area.Bottom-Height))); }
    }
}
