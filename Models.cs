using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace WinCopy {
    public class Clip {
        public string Id = Guid.NewGuid().ToString("N");
        public string Kind = "文本";
        public string Text = "";
        public string Html = "";
        public string Rtf = "";
        public byte[] Image;
        public string[] Files;
        public DateTime Created = DateTime.Now;
        public string Source = "";
        public bool Pinned;
        public bool Snippet; public bool IsTemplate; public string ShortcutKey="";
        public string Title = "";
        public string Group = "常用";
        public string Preview { get { return Snippet ? Title : Kind == "图片" ? "图片 · " + Text : Text; } }
        // Captured image buffers are immutable. Replacing a buffer or a text field invalidates the cache.
        string hash, lastKind, lastText, lastHtml, lastRtf;
        byte[] lastImage;
        string[] lastFiles;
        long payloadBytes;
        bool Unchanged {
            get { return ReferenceEquals(lastFiles, Files) && ReferenceEquals(lastImage, Image) && ReferenceEquals(lastKind, Kind) &&
                ReferenceEquals(lastText, Text) && ReferenceEquals(lastHtml, Html) && ReferenceEquals(lastRtf, Rtf); }
        }
        internal Clip Snapshot() { return (Clip)MemberwiseClone(); }
        internal long PayloadBytes {
            get {
                if (!Unchanged) RefreshPayload();
                return payloadBytes;
            }
        }
        void RefreshPayload() {
            hash = null;
            lastFiles = Files; lastImage = Image; lastKind = Kind; lastText = Text; lastHtml = Html; lastRtf = Rtf;
            payloadBytes = (Image == null ? 0L : Image.LongLength) + Encoding.UTF8.GetByteCount(Text ?? "") +
                Encoding.UTF8.GetByteCount(Html ?? "") + Encoding.UTF8.GetByteCount(Rtf ?? "");
            if (Files != null) foreach (var path in Files) payloadBytes += Encoding.UTF8.GetByteCount(path ?? "");
        }
        public string Fingerprint() {
            if (hash != null && Unchanged) return hash;
            if (!Unchanged) RefreshPayload();
            using (var sha = SHA256.Create()) {
                var data = Image ?? Encoding.UTF8.GetBytes(Kind + "\0" + Text + "\0" + Html + "\0" + Rtf);
                return hash = Convert.ToBase64String(sha.ComputeHash(data));
            }
        }
    }
    public class Database {
        public List<Clip> Items = new List<Clip>();
        public List<string> SnippetOrder = new List<string>();
        public List<string> GroupOrder = new List<string>(); public bool PopupPositionSet; public int PopupX, PopupY;
        public int Limit = 200;
        public int RetentionDays = 30;
        public bool AutoPaste = true;
        public bool CaptureImages = true;
        public string Hotkey = "V";
        public string ExcludedApps = "KeePass,KeePassXC,1Password,Bitwarden";
        public bool RememberHistory = true;
        internal Database Snapshot(bool forStorage) {
            var copy = (Database)MemberwiseClone();
            copy.Items = Items.Where(x => !forStorage || RememberHistory || x.Pinned || x.Snippet)
                .Select(x => x.Snapshot()).ToList();
            copy.GroupOrder = new List<string>(GroupOrder);
            copy.SnippetOrder = new List<string>(SnippetOrder);
            return copy;
        }
        public void Add(Clip clip) {
            var hash = clip.Fingerprint();
            var old = Items.FirstOrDefault(x => !x.Snippet && (x.Image == null) == (clip.Image == null) && x.Fingerprint() == hash);
            if (old != null) { clip.Pinned = old.Pinned; Items.Remove(old); }
            Items.Insert(0, clip); Prune();
        }
        public int ClearHistory() { return Items.RemoveAll(x => !x.Snippet && !x.Pinned); }
        public string[] GetGroups() {
            var available=new HashSet<string>(Items.Where(x=>x.Snippet).Select(x=>x.Group));
            var ordered=GroupOrder.Where(available.Remove).ToList();
            return ordered.Concat(available.OrderBy(x=>x)).ToArray();
        }
        public List<Clip> OrderedSnippets() {
            var order=SnippetOrder.Select((id,index)=>new {id,index}).GroupBy(x=>x.id).ToDictionary(g=>g.Key,g=>g.First().index);
            var byGroup=Items.Where(x=>x.Snippet).ToLookup(x=>x.Group);
            return GetGroups().SelectMany(group=>byGroup[group].OrderBy(x=>order.ContainsKey(x.Id)?order[x.Id]:Int32.MaxValue).ThenByDescending(x=>x.Created)).ToList();
        }
        public void RemoveEmptyGroups() {
            var ids=new HashSet<string>(Items.Where(x=>x.Snippet).Select(x=>x.Id));SnippetOrder=SnippetOrder.Where(ids.Contains).Distinct().ToList();
            var available=Items.Where(x=>x.Snippet).Select(x=>x.Group).Distinct().ToList();
            GroupOrder=GroupOrder.Where(available.Contains).Distinct().ToList();
        }
        public void Prune() {
            Limit=Math.Max(20,Math.Min(2000,Limit)); RetentionDays=Math.Max(1,Math.Min(365,RetentionDays));
            RemoveEmptyGroups();
            var cutoff = DateTime.Now.AddDays(-RetentionDays);
            int count = 0;
            long remaining = 64L * 1024 * 1024;
            Items.RemoveAll(x => {
                if (x.Snippet || x.Pinned) return false;
                if (x.Created < cutoff || count >= Limit || x.PayloadBytes > remaining) return true;
                remaining -= x.PayloadBytes;
                count++;
                return false;
            });
        }
    }
    public class Store {
        public readonly string DirectoryPath;
        public string FilePath { get { return Path.Combine(DirectoryPath, "history.dat"); } }
        public Store(string path) { DirectoryPath = path; }
        static readonly XmlSerializer Serializer = new XmlSerializer(typeof(Database));
        public Database Load() {
            if (!File.Exists(FilePath)) return new Database();
            var clear = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            using (var ms = new MemoryStream(clear)) {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    // Earlier XmlSerializer versions emitted numeric references such as &#xB;.
                    // Only allow these inside the authenticated local store, never in imported XML.
                    CheckCharacters = false, MaxCharactersInDocument = clear.LongLength };
                using (var reader = XmlReader.Create(ms, settings)) {
                    var db = (Database)Serializer.Deserialize(reader); db.Prune(); return db;
                }
            }
        }
        public void Save(Database db) {
            SaveSnapshot(db.Snapshot(true));
        }
        internal void SaveSnapshot(Database snapshot) {
            Directory.CreateDirectory(DirectoryPath);
            var clear = DataManagement.Serialize(snapshot);
            var temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null); else File.Move(temp, FilePath);
        }
    }
}
