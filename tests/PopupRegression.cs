using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using WinCopy;

class PopupRegression {
    static BindingFlags F = BindingFlags.Instance|BindingFlags.NonPublic;
    static object Field(object o,string name) { return o.GetType().GetField(name,F).GetValue(o); }
    static void Set(object o,string name,object value) { o.GetType().GetField(name,F).SetValue(o,value); }
    static void Invoke(object o,string name,params object[] args) { o.GetType().GetMethod(name,F).Invoke(o,args); }
    static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    static void Shot(Form form,string name) { using(var b=new Bitmap(form.Width,form.Height)) {form.DrawToBitmap(b,new Rectangle(Point.Empty,form.Size)); b.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name));} }
    static System.Collections.Generic.IEnumerable<Control> Desc(Control root) { foreach(Control c in root.Controls) {yield return c; foreach(var child in Desc(c)) yield return child;} }
    static void CheckButtons(Form f) {
        foreach(var input in Desc(f).Where(x => x.Visible && (x is NumericUpDown || x is ComboBox))) Check(input.Parent.Height >= input.Bottom, "Settings input clipped");
        var buttons=Desc(f).OfType<Button>().Where(x=>x.Text=="取消"||x.Text=="保存设置").ToList(); Check(buttons.Count==2,"Missing footer actions");
        foreach(var b in buttons) {var r=f.RectangleToClient(b.RectangleToScreen(b.ClientRectangle)); Check(f.ClientRectangle.Contains(r),"Button outside settings: "+b.Text); Check(b.Height>=32,"Button height too small"); var p=b.Parent; while(p!=null&&p!=f) {Check(p.ClientRectangle.Contains(p.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))),"Button clipped by parent: "+b.Text);p=p.Parent;} }
    }
    [STAThread] static int Main() {
        Application.EnableVisualStyles(); MainWindow main=null; SettingsDialog settings=null; Point cursor=Cursor.Position;
        var results=new System.Collections.Generic.List<string>();
        try {
            main=new MainWindow(false); Set(main,"storageBlocked",true);
            var db=new Database {Hotkey="J"}; foreach(var group in new[]{"邮箱","工作","常用回复","链接收藏","代码片段","其他"}) db.Items.Add(new Clip{Snippet=true,Title=group+"示例",Group=group,Text="这是用于界面验证的示例内容。"});
            db.GroupOrder.AddRange(new[]{"邮箱","工作","常用回复","链接收藏","代码片段","其他"}); Set(main,"db",db); Set(main,"view","常用片段"); Invoke(main,"RefreshItems"); main.Show(); Application.DoEvents();
            for(int i=1;i<=60;i++)db.Items.Add(new Clip{Snippet=true,Group="项目 "+i,Title="项目 "+i,Text="Testing"});
            Invoke(main,"RefreshItems");
            var list=(ListBox)Field(main,"list");
            Application.DoEvents();
            var painted=new System.Collections.Generic.HashSet<int>();
            list.DrawItem+=(sender,e)=>painted.Add(e.Index);
            Invoke(list,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,10,70,0));
            list.Update();
            painted.Clear();
            Invoke(list,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,10,130,0));
            list.Update();
            Check(painted.SetEquals(new[]{1,2}),"Hover redraw: "+String.Join(",",painted));
            painted.Clear();
            Invoke(list,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,50,131,0));
            list.Update();
            Check(painted.Count==0,"In-row movement repainted list");
            results.Add("PASS: hover paints only previous/current rows, no repaint inside row");
            Invoke(main,"ToggleGroups");
            Application.DoEvents();
            var rows=(ListBox)Field(main,"groupRows");
            var query=(TextBox)Field(main,"groupSearch");
            Check(rows.Visible && rows.Items.Count==67,"Large group list");
            var button=(Button)Field(main,"groupButton");
            Check(button.Height<=38 && button.Visible && !list.Visible,"Group selector layout");
            Shot(main,"chooser.png");
            Invoke(rows,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,30,90,0));
            Invoke(rows,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,30,54,0));
            Invoke(rows,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,30,54,0));
            Check(db.GroupOrder[0]=="工作","Group drag did not reorder");
            query.Text="项目 59";
            Check(rows.Items.Count==1,"Find distant group");
            Invoke(main,"HandleKeys",main,new KeyEventArgs(Keys.Enter));
            Check(list.Items.Count==1 && ((Clip)list.Items[0]).Group=="项目 59","Filtered group selection");
            Invoke(main,"ToggleGroups");
            query.Text="unknown";
            Invoke(main,"HandleKeys",main,new KeyEventArgs(Keys.Escape));
            Check(!rows.Visible && list.Items.Count==1,"Escape preserves selection");
            Invoke(main,"ToggleGroups");
            rows.TopIndex=0;
            Invoke(rows,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,30,54,0));
            Invoke(rows,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,30,54,0));
            Check(list.Items.Count==1&&((Clip)list.Items[0]).Group=="工作","Group click failed");
            results.Add("PASS: 66 groups, sorting, search, Escape, keyboard and mouse selection");
            var label=Desc(main).OfType<Label>().First(x=>x.Text=="winCopy");
            Invoke(label,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,10,10,0)); Cursor.Position=new Point(cursor.X+25,cursor.Y+20); Invoke(label,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,35,30,0)); Invoke(label,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,35,30,0));
            Check(db.PopupPositionSet,"Popup drag position not saved"); Point saved=main.Location; Invoke(main,"PositionPopup"); Check(main.Location==saved,"Popup position reset on reopen"); results.Add("PASS: title drag and retained popup position");
            string path=Path.Combine(Path.GetTempPath(),"winCopy-layout-"+Guid.NewGuid().ToString("N")); try {var store=new Store(path);store.Save(db);var restored=store.Load();Check(restored.GroupOrder.SequenceEqual(db.GroupOrder)&&restored.PopupPositionSet&&restored.PopupX==db.PopupX,"Layout persistence failed");} finally {if(Directory.Exists(path))Directory.Delete(path,true);} results.Add("PASS: encrypted roundtrip preserves group order and position");
            Shot(main,"groups-preview.png"); settings=new SettingsDialog(db); settings.Show(main);Application.DoEvents();CheckButtons(settings);Shot(settings,"settings-preview.png");
            settings.ClientSize=new Size(480,420);Application.DoEvents();CheckButtons(settings);Shot(settings,"settings-small-preview.png");
            settings.Scale(new SizeF(1.5f,1.5f));Application.DoEvents();CheckButtons(settings);results.Add("PASS: both footer actions visible at normal, small and 150% scaled layouts");
            return 0;
        }catch(Exception ex){results.Add("FAIL: "+ex);return 1;}
        finally{Cursor.Position=cursor;if(settings!=null)settings.Dispose();if(main!=null){Set(main,"quitting",true);main.Close();main.Dispose();}File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"popup-regression.txt"),results);}
    }
}
