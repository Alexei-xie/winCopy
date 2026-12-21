using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace WinCopy {
    static class Program {
        [STAThread] static void Main(string[] args) {
            if (args.Contains("--self-test")) { Environment.Exit(SelfTest.Run()); return; }
            bool created;
            using (var mutex = new Mutex(true, "Local\\winCopy.Desktop", out created)) {
                if (!created) { MessageBox.Show("winCopy 已在运行。请点击系统托盘图标打开。", "winCopy"); return; }
                Native.SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainWindow(args.Contains("--background")));
            }
        }
    }
    public partial class MainWindow : Form {
        readonly Color Ink = Design.Ink, Muted = Design.Muted, Accent = Design.Accent;
        Database db;
        Store store = new Store(StorageLocation.DefaultDirectory);
        readonly TextBox search = new TextBox();
        readonly BufferedRows list = new BufferedRows();
        readonly Label status = new Label(), detailTitle = new Label(), detailMeta = new Label();
        readonly TextBox preview = new TextBox();
        readonly PictureBox picture = new PictureBox();
        string activeGroup;
        readonly System.Windows.Forms.Timer capture = new System.Windows.Forms.Timer(), foreground = new System.Windows.Forms.Timer(), save = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly List<Button> nav = new List<Button>();
        string view = "全部历史";
        bool paused, quitting, loading, startupHidden, storageBlocked;
        uint ownSequence, pendingSequence;
        string pendingSource, pendingForeground;
        int pasteRequest;
        internal static bool Excluded(string settings, params string[] sources) {
            foreach (var entry in (settings ?? "").Split(',')) {
                string name = entry.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0,name.Length-4);
                if (name.Length > 0 && sources.Any(x=>String.Equals(x,name,StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }
        internal static bool CanPaste(int request, int latest, uint expected, uint actual) {
            return request == latest && expected != 0 && actual == expected;
        }
        int attempts;
        IntPtr target;
        public MainWindow(bool background) {
            startupHidden = background;
            try { store = new StorageLocation(StorageLocation.DefaultDirectory).Resolve(); db = store.Load(); } catch (Exception ex) {
                db = new Database(); storageBlocked = true;
                MessageBox.Show("无法读取本地数据，原文件已保留。本次运行不会覆盖它。\n" + ex.Message, "winCopy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Text = "winCopy · 剪贴板工作台"; Size = new Size(1120, 730); MinimumSize = new Size(960, 600);
            StartPosition = FormStartPosition.CenterScreen; Font = new Font("Microsoft YaHei UI", 10); BackColor = Color.FromArgb(246, 248, 252); ForeColor = Ink; Icon = MakeIcon();
            KeyPreview = true; SetupPopup(); BuildUi();
            capture.Interval = 90; capture.Tick += CaptureTick;
            foreground.Interval = 250; foreground.Tick += delegate { var h = Native.GetForegroundWindow(); if (h != IntPtr.Zero && Native.ProcessName(h) != System.Diagnostics.Process.GetCurrentProcess().ProcessName) target = h; }; foreground.Start();
            save.Interval = 650; save.Tick += delegate { save.Stop(); QueueSave(); };
            tray.Icon = Icon; tray.Text = "winCopy · Ctrl + Alt + " + db.Hotkey; tray.Visible = true;
            var menu = new ContextMenuStrip(); menu.Items.Add("打开 winCopy", null, delegate { OpenPanel(); });
            var pause = new ToolStripMenuItem("暂停记录") { CheckOnClick = true }; menu.Opening += delegate { pause.Checked = paused; }; pause.Click += delegate { paused = pause.Checked; if (paused) capture.Stop(); RefreshItems(); }; menu.Items.Add(pause);
            menu.Items.Add("设置", null, delegate { OpenPanel(); Settings(); }); menu.Items.Add("检查更新", null, delegate { ShowUpdate(); }); menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出 winCopy", null, delegate { quitting = true; Close(); }); tray.ContextMenuStrip = menu; tray.DoubleClick += delegate { OpenPanel(); };
            Shown += delegate { if (startupHidden) Hide(); else search.Focus(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } else { SaveNow(); tray.Visible = false; tray.Dispose(); capture.Dispose(); foreground.Dispose(); save.Dispose(); } };
            KeyDown += HandleKeys;
            RefreshItems();
        }
        Icon MakeIcon() { return Brand.LoadIcon(); }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wparam, string text);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        Button Button(string text, Action action, bool primary = false) {
            var b = new RoundedButton { Text = text, AutoSize = true, Height = 36, MinimumSize = new Size(80, 36), FlatStyle = FlatStyle.Flat, BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 8, 8), Padding = new Padding(8, 0, 8, 0) };
            b.FlatAppearance.BorderColor = Color.FromArgb(224, 229, 239); b.Click += delegate { action(); }; return b;
        }
        Clip Selected { get { return list.SelectedItem as Clip; } }
        void RefreshItems() {
            if (loading) return; loading = true;
            var selectedId = resetSelection || Selected == null ? "" : Selected.Id;
            resetSelection = false;
            list.SetHover(-1);
            if (activeGroup != null && !db.Items.Any(x => x.Snippet && x.Group == activeGroup)) activeGroup = null;
            SyncGroupStrip();
            thumbnails.Retain(db.Items);
            var q = search.Text.Trim();
            var items = view == "全部历史" && q.Length > 0 ? db.Items.AsEnumerable() : db.Items.Where(x => view == "常用片段" ? x.Snippet : view == "收藏" ? x.Pinned : !x.Snippet && (view == "全部历史" || x.Kind == view));
            if (view == "常用片段" && activeGroup != null) items = items.Where(x => x.Group == activeGroup);
            if (q.Length > 0) items = items.Where(x => Matches(x.Text,q) || (x.Image != null && Matches(x.Preview,q)) || Matches(x.Source,q) ||
                (x.Snippet && (Matches(x.Title,q) || Matches(x.Group,q))));
            list.BeginUpdate(); list.Items.Clear(); foreach (var c in view=="常用片段"?db.OrderedSnippets().Where(new HashSet<Clip>(items).Contains):items.OrderByDescending(x => x.Created)) list.Items.Add(c); list.EndUpdate();
            foreach (var b in nav) { b.BackColor = b.Text == view ? Accent : Color.FromArgb(247, 248, 250); b.ForeColor = b.Text == view ? Color.White : Ink; }
            emptyState.Visible = !groupPanel.Visible && list.Items.Count == 0;
            emptyState.Text = q.Length > 0 ? "没有匹配的内容\n\n试试其他关键词，或清除搜索" :
                view == "收藏" ? "还没有收藏 · 选中记录后点击收藏" :
                view == "常用片段" ? "点击下方「新建」保存第一条片段" :
                paused ? "记录已暂停，可在更多菜单中恢复" : "复制文字、图片或文件后在这里查看";
            if (emptyState.Visible && !groupPanel.Visible) emptyState.BringToFront();
            int index = list.Items.Cast<Clip>().ToList().FindIndex(x => x.Id == selectedId);
            list.SelectedIndex = index >= 0 ? index : list.Items.Count > 0 ? 0 : -1;
            loading = false;
            ShowDetail();
            if (q.Length > 0) sectionLabel.Text = view == "全部历史" ? "历史与片段" : "搜索结果";
            sectionLabel.Text += "  ·  " + list.Items.Count;
            SetStatus(DefaultStatus);
        }
        static bool Matches(string value, string query) {
            return value != null && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        string DefaultStatus {
            get { if (groupPanel.Visible) return "↑ ↓ 选择分组     Enter 确认     Esc 返回";
                return "↑ ↓ 选择     Enter " + (db.AutoPaste ? "粘贴     Ctrl + Enter 复制" : "复制") + "     Esc " + (search.TextLength > 0 ? "清除搜索" : "收起"); }
        }
        void ShowDetail() {
            if (loading) return; var c = Selected;
            primaryAction.Text = db.AutoPaste ? "粘贴  ↵" : "复制  ↵";
            tips.SetToolTip(primaryAction, db.AutoPaste ? "粘贴到之前的应用 · Enter" : "复制到剪贴板 · Enter");
            copyAction.Visible = db.AutoPaste;
            primaryAction.Enabled = pinAction.Enabled = copyAction.Enabled = c != null && !groupPanel.Visible;
            pinAction.Text = c != null && c.Pinned ? "已收藏" : "收藏";
            pinAction.AccessibleName = c != null && c.Pinned ? "取消收藏当前记录" : "收藏当前记录";
            if (picture.Image != null) { var old = picture.Image; picture.Image = null; old.Dispose(); }
            picture.Visible = c != null && c.Image != null; preview.Visible = !picture.Visible;
            detailTitle.Text = c == null ? "预览" : c.Snippet ? c.Title : c.Kind + "预览";
            detailMeta.Text = c == null ? "复制文字、图片或文件\n它们会自动出现在这里" : c.Created.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + (c.Snippet ? "分组：" + c.Group : c.Source);
            preview.Text = c == null ? "选中一条记录即可预览" : c.Text;
            if (picture.Visible) { try { using (var ms = new MemoryStream(c.Image)) using (var image = Image.FromStream(ms)) picture.Image = new Bitmap(image); } catch { picture.Visible = false; preview.Visible = true; preview.Text = "图片数据无法预览"; } }
        }
        void SetStatus(string message) {
            status.Text = message;
            if (!feedbackTimer.Enabled) UpdateActivity();
        }
        void UpdateActivity() { activityLabel.Text = paused ? "已暂停 · 更多中恢复" : "●  记录中    Ctrl + Alt + " + db.Hotkey; }
        void Changed() { db.Prune(); SyncSnippetHotkeys(); RefreshItems(); save.Stop(); save.Start(); }
        System.Threading.Tasks.Task backgroundWrite;
        int writeGeneration;
        void QueueSave() {
            if (storageBlocked || quitting || IsDisposed) return;
            // Only the UI thread schedules work. Coalesce edits while a previous write is running.
            if (backgroundWrite != null && !backgroundWrite.IsCompleted) { save.Start(); return; }
            var snapshot = db.Snapshot(true);
            var destination = store;
            int generation = ++writeGeneration;
            backgroundWrite = System.Threading.Tasks.Task.Run(delegate {
                try { destination.SaveSnapshot(snapshot); }
                catch (Exception ex) {
                    string error = ex.Message;
                    try {
                        BeginInvoke((Action)delegate {
                            if (generation != writeGeneration || quitting || IsDisposed) return;
                            SetStatus("保存失败：" + error);
                            tray.ShowBalloonTip(3000, "winCopy", "历史未能保存，请检查存储目录和可用空间。", ToolTipIcon.Warning);
                        });
                    } catch (InvalidOperationException) { }
                }
            });
        }
        void FinishWrites() {
            ++writeGeneration;
            if (backgroundWrite != null) backgroundWrite.Wait();
            backgroundWrite = null;
        }
        void SaveNow() {
            save.Stop();
            FinishWrites();
            if (storageBlocked) return;
            try { store.Save(db); } catch (Exception ex) { SetStatus("保存失败：" + ex.Message); }
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e); SyncSnippetHotkeys(); if (!Native.AddClipboardFormatListener(Handle)) SetStatus("无法注册剪贴板监听");
            if (!RegisterShortcut(db.Hotkey)) BeginInvoke((Action)delegate { MessageBox.Show("Ctrl + Alt + " + db.Hotkey + " 已被其他应用占用，请在设置中更改。", "winCopy"); });
        }
        protected override void OnHandleDestroyed(EventArgs e) { Native.RemoveClipboardFormatListener(Handle); Native.UnregisterHotKey(Handle, 1); foreach(var id in snippetHotkeys.Keys)Native.UnregisterHotKey(Handle,id);snippetHotkeys.Clear();shortcutSignature=null; base.OnHandleDestroyed(e); }
        bool RegisterShortcut(string key) { return Native.RegisterHotKey(Handle, 1, 0x4003, (uint)key.ToUpperInvariant()[0]); }
        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x0312) { if(m.WParam.ToInt32()==1)OpenPanel();else UseSnippetShortcut(m.WParam.ToInt32()); }
            if (m.Msg == 0x031D && !paused && !quitting) {
                capture.Stop();
                pendingSequence = Native.GetClipboardSequenceNumber();
                if (pendingSequence != ownSequence) {
                    pendingForeground = Native.ProcessName(Native.GetForegroundWindow());
                    pendingSource = Native.ProcessName(Native.GetClipboardOwner());
                    attempts = 0;
                    if (!Excluded(db.ExcludedApps, pendingSource, pendingForeground)) capture.Start();
                }
            }
            base.WndProc(ref m);
        }
        void CaptureTick(object sender, EventArgs e) {
            capture.Stop();
            uint sequence = pendingSequence;
            if (paused || sequence == ownSequence || sequence != Native.GetClipboardSequenceNumber()) return;
            try {
                string source = String.IsNullOrEmpty(pendingSource) ? pendingForeground : pendingSource;
                if (Excluded(db.ExcludedApps, pendingSource, pendingForeground, Native.ProcessName(Native.GetClipboardOwner()))) return;
                var data = Clipboard.GetDataObject(); if (data == null) return;
                if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return;
                var clip = new Clip { Source = source };
                if (data.GetDataPresent(DataFormats.FileDrop)) { clip.Kind = "文件"; clip.Files = (string[])data.GetData(DataFormats.FileDrop); clip.Text = String.Join(Environment.NewLine, clip.Files); }
                else if (db.CaptureImages && data.GetDataPresent(DataFormats.Bitmap)) {
                    using (var image = Clipboard.GetImage()) { if (image == null || (long)image.Width * image.Height > 25000000) return; using (var ms = new MemoryStream()) { image.Save(ms, ImageFormat.Png); if (ms.Length > 8 * 1024 * 1024) { SetStatus("图片超过 8 MB，已跳过"); return; } clip.Image = ms.ToArray(); clip.Text = image.Width + " × " + image.Height; clip.Kind = "图片"; } }
                } else if (data.GetDataPresent(DataFormats.UnicodeText)) {
                    clip.Text = data.GetData(DataFormats.UnicodeText) as string ?? ""; if (String.IsNullOrEmpty(clip.Text) || clip.Text.Length > 1000000) return;
                    clip.Html = data.GetDataPresent(DataFormats.Html) ? data.GetData(DataFormats.Html) as string ?? "" : "";
                    clip.Rtf = data.GetDataPresent(DataFormats.Rtf) ? data.GetData(DataFormats.Rtf) as string ?? "" : "";
                    if (clip.Html.Length + clip.Rtf.Length > 2000000) { clip.Html = ""; clip.Rtf = ""; }
                } else return;
                if (paused || sequence != pendingSequence || Native.GetClipboardSequenceNumber() != sequence) return;
                db.Add(clip);
                if (Visible) RefreshItems();
                else if (list.Items.Count > 0) {
                    list.Items.Clear();
                    thumbnails.Retain(db.Items);
                }
                save.Stop();
                save.Start();
            } catch (System.Runtime.InteropServices.ExternalException) { if (++attempts < 8) capture.Start(); else SetStatus("剪贴板忙，本次读取已跳过"); }
            catch (Exception ex) { SetStatus("无法读取该内容：" + ex.Message); }
        }
        void OpenPanel() {
            var h = Native.GetForegroundWindow();
            if (h != Handle && Native.ProcessName(h) != System.Diagnostics.Process.GetCurrentProcess().ProcessName) target = h;
            if (!Visible) {
                loading = true;
                search.Clear();
                view = "全部历史";
                activeGroup = null;
                resetSelection = true;
                loading = false;
            }
            db.Prune();
            RefreshItems();
            PositionPopup();
            Show();
            WindowState = FormWindowState.Normal;
            Native.SetForegroundWindow(Handle);
            Activate();
            search.Focus();
            search.SelectAll();
        }
        void UseSelected(bool plain, bool copyOnly) {UseClip(Selected,plain,copyOnly);}
        void UseClip(Clip c,bool plain,bool copyOnly) {
            if(c==null)return;
            if(plain && c.Image!=null){NotifyAction("图片不支持纯文本粘贴");return;}
            try {
                int request = ++pasteRequest;
                var intendedTarget=target;c=ExpandSnippet(c);if(c==null)return;target=intendedTarget;
                if (request != pasteRequest) return;
                var data = new DataObject();
                if (c.Image != null && !plain) { using (var ms = new MemoryStream(c.Image)) using (var image = Image.FromStream(ms)) using (var bitmap = new Bitmap(image)) { data.SetData(DataFormats.Bitmap, bitmap); Clipboard.SetDataObject(data, true, 5, 50); } }
                else {
                    if (c.Files != null && !plain) { if (c.Files.Any(x => !File.Exists(x) && !Directory.Exists(x))) { MessageBox.Show("部分文件已移动或删除，请检查文件路径。", "winCopy"); return; } var files = new StringCollection(); files.AddRange(c.Files); data.SetFileDropList(files); }
                    else { data.SetText(c.Text, TextDataFormat.UnicodeText); if (!plain) { if (c.Html.Length > 0) data.SetData(DataFormats.Html, c.Html); if (c.Rtf.Length > 0) data.SetData(DataFormats.Rtf, c.Rtf); } }
                    Clipboard.SetDataObject(data, true, 5, 50);
                }
                uint writtenSequence = Native.GetClipboardSequenceNumber();
                ownSequence = writtenSequence;
                if (request != pasteRequest) return;
                if (copyOnly || !db.AutoPaste) { NotifyAction("已复制到剪贴板"); return; }
                var destination = target;
                if (destination == IntPtr.Zero || !Native.IsWindow(destination)) { SetStatus("已复制，请切换到目标应用并按 Ctrl + V"); return; }
                Hide(); if (Native.IsIconic(destination)) Native.ShowWindow(destination, 9); Native.SetForegroundWindow(destination);
                var timer = new System.Windows.Forms.Timer { Interval = 60 }; int ticks = 0;
                timer.Tick += delegate {
                    if (++ticks < 25 && Native.ModifiersDown()) return;
                    timer.Stop(); timer.Dispose();
                    if (request != pasteRequest || quitting || IsDisposed) return;
                    if (!CanPaste(request, pasteRequest, writtenSequence, Native.GetClipboardSequenceNumber())) {
                        tray.ShowBalloonTip(2500, "winCopy", "剪贴板已更改，已取消本次自动粘贴。", ToolTipIcon.Info);
                        return;
                    }
                    if (Native.ModifiersDown() || Native.GetForegroundWindow() != destination || !Native.Paste()) tray.ShowBalloonTip(2500, "winCopy", "内容已复制。请在目标应用中按 Ctrl + V。", ToolTipIcon.Info);
                }; timer.Start();
            } catch (Exception ex) { MessageBox.Show("复制失败，请稍后重试。\n" + ex.Message, "winCopy"); }
        }
        void HandleKeys(object sender, KeyEventArgs e) {
            if (groupPanel.Visible && HandleGroupKey(e)) return;
            if (view == "常用片段" && e.KeyData == (Keys.Control | Keys.G)) {
                ToggleGroups();
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Escape) {
                if (search.TextLength > 0) { search.Clear(); search.Focus(); }
                else Hide();
                e.SuppressKeyPress = true;
            }
            else if(e.Control && e.KeyCode==Keys.Z && !search.Focused && !preview.Focused && deletion.Available(DateTime.UtcNow)){UndoDeletion();e.SuppressKeyPress=true;}
            else if (e.Control && e.KeyCode == Keys.F) { search.Focus(); search.SelectAll(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter && (search.Focused || list.Focused || groupStrip.Focused)) { UseSelected(e.Shift, e.Control); e.SuppressKeyPress = true; }
            else if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && search.Focused && list.Items.Count > 0) {
                list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1)));
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Delete && list.Focused) { DeleteSelected(); e.SuppressKeyPress = true; }
        }
        void DeleteSelected() { var c = Selected; if (c == null) return; if ((c.Pinned || c.Snippet) && MessageBox.Show("删除此收藏或片段？", "winCopy", MessageBoxButtons.YesNo) != DialogResult.Yes) return; ClearUndo(); if(!c.Pinned&&!c.Snippet){deletion.Remember(c,DateTime.UtcNow);undoLink.Visible=true;undoTimer.Start();} db.Items.Remove(c); Changed(); NotifyAction(undoLink.Visible?"已删除 · 10 秒内可撤销":"已删除"); }
        void ClearHistory() {
            int count=db.Items.Count(x=>!x.Snippet&&!x.Pinned);
            if(count==0){SetStatus("没有可清空的普通历史");return;}
            if(MessageBox.Show(this,"清空全部 "+count+" 条普通历史？\n收藏、常用片段和系统剪贴板不受影响。此操作不可撤销。","清空历史",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var previous=db.Items.ToList();db.ClearHistory();
            try{if(storageBlocked)throw new IOException("当前数据存储不可用。");FinishWrites();store.Save(db);save.Stop();ClearUndo();RefreshItems();SetStatus("已清空 "+count+" 条普通历史，收藏和片段已保留");}
            catch(Exception ex){db.Items=previous;RefreshItems();MessageBox.Show(this,"清空未完成，历史已保留。\n"+ex.Message,"winCopy",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void EditSnippet(Clip original) {
            if (original != null && original.Kind != "文本") { SetStatus("只有文本可以保存为片段"); return; }
            using (var editor = new SnippetEditor(original, db.GetGroups())) if (editor.ShowDialog(this) == DialogResult.OK) {
                var c = original != null && original.Snippet ? original : new Clip(); c.Snippet = true; c.Title = editor.TitleValue; c.Group = editor.GroupValue; c.Text = editor.BodyValue; c.Html = ""; c.Rtf = ""; c.Created = DateTime.Now;
                if (!db.Items.Contains(c)) db.Items.Insert(0, c); view = "常用片段"; search.Clear(); Changed(); activeGroup = c.Group; RefreshItems(); list.SelectedItem = c;
            }
        }
        void Settings() {
            using (var f = new SettingsDialog(db)) {
                f.BackupAction=delegate{BackupData(f);};f.RestoreAction=delegate{RestoreData(f);};f.CleanupAction=delegate{CleanupData(f);};f.ManageAction=delegate{ManageSnippets(f);};
                f.StorageDirectory = store.DirectoryPath; f.UpdateAction = delegate { ShowUpdate(f); }; f.ExportAction = ExportSnippets; f.ImportAction = ImportSnippets;
                if (f.ShowDialog(this) != DialogResult.OK) return;
                if (f.Shortcut != db.Hotkey) { Native.UnregisterHotKey(Handle, 1); if (!RegisterShortcut(f.Shortcut)) { RegisterShortcut(db.Hotkey); MessageBox.Show("快捷键被占用，设置未保存。", "winCopy"); return; } }
                try {
                    if(!StorageLocation.Same(f.StorageDirectory,store.DirectoryPath)) {
                        if(storageBlocked)throw new IOException("当前数据读取失败，不能迁移。请先恢复原数据目录再重试。");
                        FinishWrites(); db.Prune();
                        store=new StorageLocation(StorageLocation.DefaultDirectory).Migrate(store,f.StorageDirectory,db);
                    }
                } catch(Exception ex) {
                    if(f.Shortcut!=db.Hotkey){Native.UnregisterHotKey(Handle,1);RegisterShortcut(db.Hotkey);}
                    MessageBox.Show(this,"存储位置未更改，设置未保存。\n"+ex.Message,"winCopy",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;
                }
                db.Hotkey = f.Shortcut; db.Limit = f.HistoryLimit; db.RetentionDays = f.Days; db.AutoPaste = f.AutoPaste; db.CaptureImages = f.Images; db.RememberHistory = f.Remember; db.ExcludedApps = f.Excluded;
                try { using (var key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", true)) { if (f.Startup) key.SetValue("winCopy", "\"" + Application.ExecutablePath + "\" --background"); else key.DeleteValue("winCopy", false); } } catch (Exception ex) { MessageBox.Show("无法修改开机启动：" + ex.Message, "winCopy"); }
                tray.Text = "winCopy · Ctrl + Alt + " + db.Hotkey; Changed(); SaveNow();
            }
        }
        void ExportSnippets() {
            using (var dialog = new SaveFileDialog { Filter = "片段 XML|*.xml", FileName = "winCopy-snippets.xml" }) if (dialog.ShowDialog(this) == DialogResult.OK) {
                try { var root = new XElement("folders", db.OrderedSnippets().GroupBy(x => x.Group).Select(g => new XElement("folder", new XElement("title", g.Key), new XElement("snippets", g.Select(c => new XElement("snippet", new XElement("title", c.Title), new XElement("content", c.Text))))))); new XDocument(root).Save(dialog.FileName); MessageBox.Show("片段已导出为明文 XML，请妥善保管。", "winCopy"); } catch (Exception ex) { MessageBox.Show(ex.Message, "导出失败"); }
            }
        }
        internal static int ImportValidated(Database target, XDocument document) {
            var incoming = new List<Clip>();
            var seen = new HashSet<Tuple<string,string,string>>(target.Items.Where(x=>x.Snippet && !x.IsTemplate)
                .Select(x=>Tuple.Create(x.Group,x.Title,x.Text)));
            foreach (var folder in document.Descendants("folder")) {
                var group = ((string)folder.Element("title") ?? "导入").Trim();
                foreach (var node in folder.Elements("snippets").Elements("snippet")) {
                    var body = (string)node.Element("content") ?? "";
                    var title = ((string)node.Element("title") ?? "未命名").Trim();
                    if (group.Length == 0 || group.Length > 80 || title.Length == 0 || title.Length > 100 ||
                        String.IsNullOrWhiteSpace(body) || body.Length > 1000000)
                        throw new InvalidDataException("分组、标题和内容不能为空，长度上限分别为 80、100 和 1000000 个字符。未导入任何片段。");
                    if (!seen.Add(Tuple.Create(group,title,body))) continue;
                    if (target.Items.Count + incoming.Count >= 10000)
                        throw new InvalidDataException("导入后记录总数将超过 10000 条。未导入任何片段。");
                    incoming.Add(new Clip { Snippet=true, Group=group, Title=title, Text=body });
                }
            }
            target.Items.AddRange(incoming);
            return incoming.Count;
        }
        void ImportSnippets() {
            using (var dialog = new OpenFileDialog { Filter = "Clipy / winCopy 片段 XML|*.xml" }) if (dialog.ShowDialog(this) == DialogResult.OK) {
                try {
                    var next = db.Snapshot(false);
                    int added;
                    using (var reader = XmlReader.Create(dialog.FileName, new XmlReaderSettings {
                        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 10000000
                    })) added = ImportValidated(next, XDocument.Load(reader));
                    if (added > 0) CommitManagedData(next);
                    MessageBox.Show("已导入 " + added + " 个片段。", "winCopy");
                } catch (Exception ex) { MessageBox.Show("无法导入：" + ex.Message, "winCopy"); }
            }
        }
    }
}
