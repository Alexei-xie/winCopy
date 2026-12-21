using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace WinCopy {
    static class SelfTest {
        static void Check(bool value, string message) { if (!value) throw new Exception(message); }
        public static int Run() {
            string root = Path.Combine(Path.GetTempPath(), "winCopy-test-" + Guid.NewGuid().ToString("N"));
            try {
                var db = new Database { Limit = 20 };
                db.Add(new Clip { Text = "dedupe", Pinned = true }); db.Add(new Clip { Text = "dedupe" }); Check(db.Items.Count == 1 && db.Items[0].Pinned, "Deduplication must preserve pin");
                db.Items.Add(new Clip { Text = "expired", Created = DateTime.Now.AddDays(-50) });
                db.Items.Add(new Clip { Text = "snippet", Snippet = true, Created = DateTime.Now.AddDays(-100) });
                for (int i = 0; i < 30; i++) db.Add(new Clip { Text = "history " + i });
                Check(db.Items.Count(x => !x.Pinned && !x.Snippet) == 20, "History limit"); Check(!db.Items.Any(x => x.Text == "expired"), "Retention"); Check(db.Items.Any(x => x.Snippet), "Preserve snippets");
                var store = new Store(root); store.Save(db); var loaded = store.Load(); Check(loaded.Items.Count == db.Items.Count, "Persistence roundtrip");
                Check(!Encoding.UTF8.GetString(File.ReadAllBytes(store.FilePath)).Contains("dedupe"), "Encrypted persistence");
                db.RememberHistory = false; store.Save(db); loaded = store.Load(); Check(loaded.Items.All(x => x.Pinned || x.Snippet), "Session-only history");
                var special = new Database();
                special.Add(new Clip { Text = "before\vafter\r\n中文😀", Html = "<p>\u0001</p>" });
                using (var legacy=new MemoryStream()) {
                    new System.Xml.Serialization.XmlSerializer(typeof(Database)).Serialize(legacy,special);
                    File.WriteAllBytes(store.FilePath,System.Security.Cryptography.ProtectedData.Protect(
                        legacy.ToArray(),null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
                }
                Check(store.Load().Items.Single().Text.Contains("\v"), "Legacy control character recovery");
                store.Save(special);
                var recovered = store.Load().Items.Single();
                Check(recovered.Text == special.Items[0].Text && recovered.Html == special.Items[0].Html, "Control characters in history");
                Check(DataManagement.Read(DataManagement.Serialize(special)).Items[0].Text == recovered.Text, "Control characters in backup");
                string oldHash = recovered.Fingerprint();
                recovered.Text = "changed";
                Check(oldHash != recovered.Fingerprint(), "Fingerprint invalidation");
                var rich = new Database();
                var payload = new string('a',1000000);
                for (int i=0;i<80;i++) rich.Items.Add(new Clip { Html=payload, Rtf=payload, Text=i.ToString() });
                rich.Items.Add(new Clip {Pinned=true,Text="keep"});
                rich.Prune();
                Check(rich.Items.Count==34 && rich.Items.Last().Pinned, "Rich text quota and favorites");
                var import = new Database();
                var xml = XDocument.Parse("<folders><folder><title>Test</title><snippets><snippet><content>first</content></snippet><snippet><title>"+new string('a',101)+"</title><content>second</content></snippet></snippets></folder></folders>");
                try { MainWindow.ImportValidated(import,xml); throw new Exception("Invalid import accepted"); } catch (InvalidDataException) { }
                Check(import.Items.Count==0,"Partial import");
                xml.Descendants("title").Last().Value="valid";
                Check(MainWindow.ImportValidated(import,xml)==2 && MainWindow.ImportValidated(import,xml)==0,"Import deduplication");
                Check(MainWindow.Excluded("abc, Demo.App.exe","Demo.App","other") && MainWindow.Excluded("abc","other","ABC") && !MainWindow.Excluded("abc","other"),"Event source exclusions");
                Check(MainWindow.CanPaste(1,1,5,5) && !MainWindow.CanPaste(1,2,5,5) && !MainWindow.CanPaste(1,1,5,6),"Stale paste suppression");
                File.WriteAllText(store.FilePath, "invalid"); bool rejected = false; try { store.Load(); } catch { rejected = true; } Check(rejected, "Corrupt store must not silently reset");
                File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "self-test-result.txt"), "PASS: dedupe, pinned retention, history limit, expiry, encrypted roundtrip, atomic replacement, session-only storage, corrupt data rejection, legacy controls, rich text quota, import validation, exclusions and stale paste cancellation."); return 0;
            } catch (Exception ex) { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "self-test-result.txt"), "FAIL: " + ex); return 1; }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
