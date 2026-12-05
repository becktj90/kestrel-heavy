// On-disk save store. This is the durable copy; it retires the WKWebView SAVE_BRIDGE mirror.
// Keys and the 1 MB cap follow docs/SAVE_BRIDGE.md. localStorage does not enforce them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Kestrel.Core.Designer;
using Kestrel.Core.Json;

namespace Kestrel.Core.Save
{
    public sealed class SaveException : Exception
    {
        public readonly string Code;
        public SaveException(string code, string message) : base(message) { Code = code; }
    }

    public sealed class NativeStore
    {
        public const int Schema = 1;
        public const string Prefix = "kh.save.v1.";
        public const string DesignPrefix = Prefix + "design.";
        public const string ProgressKey = Prefix + "progress";
        /// <summary>Career bank, unlocks, and contract counters. Schema stays <see cref="Schema"/>.</summary>
        public const string CareerKey = Prefix + "career";
        /// <summary>Per-mission bests. Schema stays <see cref="Schema"/>.</summary>
        public const string MissionsKey = Prefix + "missions";
        /// <summary>Mid-design autosave. Not a design slot: the key does not use <see cref="DesignPrefix"/>.</summary>
        public const string DraftKey = Prefix + "draft";
        /// <summary>Test Flight's last rocket (DECISIONS #102). Separate from the draft and the slots, so a test never moves
        /// the campaign's Continue record.</summary>
        public const string TestFlightKey = Prefix + "testflight";
        /// <summary>Fictional credits wallet. Separate from the career Kc bank.</summary>
        public const string CreditsKey = Prefix + "credits";
        /// <summary>File copy of the PlayerPrefs toggles.</summary>
        public const string SettingsKey = Prefix + "settings";
        /// <summary>Raised after a record lands on disk. Listeners that throw are ignored.</summary>
        public static event Action Wrote;
        public const int MaxKeyLength = 200;
        public const int MaxValueBytes = 1_000_000;

        readonly string dir;
        readonly Func<long> now;
        readonly Func<double> random;
        public int? QuotaEntries;
        /// <summary>The rename used by writes. Tests replace it to make a rename fail.</summary>
        public Action<string, string> Move = File.Move;

        public NativeStore(string directory, Func<long> now, Func<double> random)
        {
            dir = directory;
            this.now = now;
            this.random = random;
            Directory.CreateDirectory(dir);
        }

        public static bool CheckKey(string key)
            => key != null && key.StartsWith("kh.save.", StringComparison.Ordinal) && key.Length <= MaxKeyLength && KeyChars(key);

        static bool KeyChars(string key)
        {
            foreach (char c in key)
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-')) return false;
            return true;
        }

        public JsonObject GetDesign(string id)
        {
            var env = LoadDesignEnv(id);
            return env == null ? null : env.Obj("data");
        }

        public JsonObject GetMeta(string id)
        {
            var env = LoadDesignEnv(id);
            if (env == null) return null;
            var m = new JsonObject();
            m.Add("id", env["id"]); m.Add("name", env["name"]); m.Add("createdAt", env["createdAt"]); m.Add("updatedAt", env["updatedAt"]);
            return m;
        }

        public List<JsonObject> ListDesigns()
        {
            var rows = new List<JsonObject>();
            foreach (var key in Keys())
            {
                if (!key.StartsWith(DesignPrefix, StringComparison.Ordinal)) continue;
                var env = Read(key, "design");
                if (env != null && env.Str("kind") == "design")
                {
                    var m = new JsonObject();
                    m.Add("id", env["id"]); m.Add("name", env["name"]); m.Add("createdAt", env["createdAt"]); m.Add("updatedAt", env["updatedAt"]);
                    rows.Add(m);
                }
            }
            rows.Sort((a, b) => b.Num("updatedAt").CompareTo(a.Num("updatedAt")));
            return rows;
        }

        public (string id, JsonObject envelope) PutDesign(JsonObject design, string id = null, string name = null)
        {
            var data = DesignMigration.Migrate(design);
            string sid = id;
            if (string.IsNullOrEmpty(sid)) sid = data.Str("id");
            if (string.IsNullOrEmpty(sid)) sid = JsRadix.NewId(now(), random());
            var prev = Read(DesignPrefix + sid, "design");
            string nm = name;
            if (string.IsNullOrEmpty(nm)) nm = prev?.Str("name");
            if (string.IsNullOrEmpty(nm)) nm = data.Str("name");
            if (string.IsNullOrEmpty(nm)) nm = "Untitled";
            object created = prev != null && prev.ContainsKey("createdAt") ? prev["createdAt"] : (object)(double)now();
            var env = Envelope("design", sid, nm, data, created);
            Write(DesignPrefix + sid, env);
            return (sid, env);
        }

        public bool DeleteDesign(string id)
        {
            bool had = Read(DesignPrefix + id, "design") != null;
            Remove(DesignPrefix + id);
            return had;
        }

        public (string id, JsonObject envelope) DuplicateDesign(string id, string name = null)
        {
            var e = LoadDesignEnv(id);
            if (e == null) throw new SaveException("missing", "no design " + id);
            string nid = JsRadix.NewId(now(), random());
            string nm = string.IsNullOrEmpty(name) ? e.Str("name") + " copy" : name;
            return PutDesign(e.Obj("data"), nid, nm);
        }

        public JsonObject RenameDesign(string id, string name)
        {
            var e = Read(DesignPrefix + id, "design");
            if (e == null) throw new SaveException("missing", "no design " + id);
            var next = JsonMut.CloneObject(e);
            JsonMut.Set(next, "name", name ?? "");
            JsonMut.Set(next, "updatedAt", (double)now());
            Write(DesignPrefix + id, next);
            return next;
        }

        public JsonObject GetProgress()
        {
            var e = Read(ProgressKey, "progress");
            return e != null && e.Str("kind") == "progress" ? e.Obj("data") : null;
        }

        public JsonObject PutProgress(JsonObject data)
        {
            var prev = Read(ProgressKey, "progress");
            object created = prev != null && prev.ContainsKey("createdAt") ? prev["createdAt"] : (object)(double)now();
            var env = Envelope("progress", "progress", "progress", data, created);
            Write(ProgressKey, env);
            return env;
        }

        public void DeleteProgress() => Remove(ProgressKey);

        /// <summary>
        /// Write one non-design record with the same envelope as progress (schema 1).
        /// A previous envelope keeps its createdAt. The kind is also the id and the name.
        /// </summary>
        public JsonObject PutRecord(string key, string kind, JsonObject data)
        {
            if (string.IsNullOrEmpty(kind) || !KeyChars(kind)) throw new SaveException("invalid-key", "invalid kind");
            var prev = Read(key);
            object created = prev != null && prev.ContainsKey("createdAt") ? prev["createdAt"] : (object)(double)now();
            var env = Envelope(kind, kind, kind, data ?? new JsonObject(), created);
            Write(key, env);
            return env;
        }

        /// <summary>Data payload of a record from <see cref="PutRecord"/>. Null when the key is absent.</summary>
        public JsonObject GetRecord(string key)
        {
            var e = Read(key);
            return e != null ? e.Obj("data") : null;
        }

        /// <summary>True when the main file, or a temp or old file left by an interrupted write, exists.</summary>
        public bool HasBytes(string key)
        {
            if (!CheckKey(key)) throw new SaveException("invalid-key", "invalid key");
            return FirstFile(PathFor(key)) != null;
        }

        /// <summary>
        /// Copy a record to <c>key.json.bak</c> once. A backup that already exists is left as it is.
        /// Returns true when the backup is on disk after the call.
        /// </summary>
        public bool KeepBackup(string key)
        {
            if (!CheckKey(key)) throw new SaveException("invalid-key", "invalid key");
            string main = PathFor(key);
            string source = FirstFile(main);
            if (source == null) return false;
            string bak = main + ".bak";
            if (File.Exists(bak)) return true;
            try { File.Copy(source, bak); return true; }
            catch (Exception e) { throw new SaveException("write", e.Message); }
        }

        /// <summary>
        /// If the main file exists and does not parse as a JSON object, copy it to
        /// <c>key.json.bak</c> before any temp-file recovery replaces it.
        /// A file larger than <see cref="MaxValueBytes"/> is not copied.
        /// </summary>
        public bool BackupCorruptMain(string key)
        {
            if (!CheckKey(key)) throw new SaveException("invalid-key", "invalid key");
            string main = PathFor(key);
            if (!File.Exists(main)) return false;
            string raw;
            try { raw = File.ReadAllText(main); }
            catch (Exception e) { throw new SaveException("write", e.Message); }
            if (TryParse(raw) != null) return false;
            if (new FileInfo(main).Length > MaxValueBytes) return false;
            return KeepBackup(key);
        }

        public Dictionary<string, JsonObject> Snapshot()
        {
            var o = new Dictionary<string, JsonObject>();
            foreach (var k in Keys()) o[k] = Read(k);
            return o;
        }

        JsonObject LoadDesignEnv(string id)
        {
            var env = Read(DesignPrefix + id, "design");
            if (env == null || env.Str("kind") != "design") return null;
            try
            {
                var data = DesignMigration.Migrate(env.Obj("data"));
                var copy = JsonMut.CloneObject(env);
                JsonMut.Set(copy, "data", data);
                return copy;
            }
            catch (InvalidOperationException) { return null; }
        }

        JsonObject Envelope(string kind, string id, string name, object data, object createdAt)
        {
            var o = new JsonObject();
            o.Add("schema", (double)Schema);
            o.Add("kind", kind);
            o.Add("id", id);
            o.Add("name", name);
            o.Add("createdAt", createdAt);
            o.Add("updatedAt", (double)now());
            o.Add("data", data);
            return o;
        }

        void Write(string key, JsonObject env)
        {
            if (!CheckKey(key)) throw new SaveException("invalid-key", "invalid key");
            if (QuotaEntries.HasValue && !HasBytes(key) && Keys().Count >= QuotaEntries.Value)
                throw new SaveException("quota", "quota");
            string json = JsonWriter.Stringify(env);
            if (Encoding.UTF8.GetByteCount(json) > MaxValueBytes) throw new SaveException("quota", "value exceeds 1000000 bytes");
            string main = PathFor(key), tmp = main + ".tmp";
            try
            {
                File.WriteAllText(tmp, json);
                if (File.ReadAllText(tmp) != json) throw new SaveException("write", "temp verify failed");
                Swap(tmp, main);
            }
            // Drop the temp file only when another copy of the same kind (with data) already exists.
            catch (SaveException) { if (HasReadableCopyBesides(tmp, main, env)) TryDelete(tmp); throw; }
            catch (Exception e) { if (HasReadableCopyBesides(tmp, main, env)) TryDelete(tmp); throw new SaveException("write", e.Message); }
            try { Wrote?.Invoke(); }
            catch (Exception) { }
        }

        // Move the current main aside instead of deleting it, and put it back if the new one cannot take its place.
        // It is not named .bak: that is the write-once copy from KeepBackup.
        // A leftover .old (for example after recovery left a truncated main) is kept until the new main is in place.
        void Swap(string tmp, string main)
        {
            if (!File.Exists(main)) { Move(tmp, main); return; }
            string old = main + ".old";
            string prev = main + ".prev";
            // If a previous .old already exists, park it as .prev so a failed swap can still recover it.
            if (File.Exists(old))
            {
                if (File.Exists(prev)) File.Delete(prev);
                Move(old, prev);
            }
            Move(main, old);
            try { Move(tmp, main); }
            catch (Exception)
            {
                try { Move(old, main); }
                catch (Exception) { /* keep old, prev and tmp */ }
                throw;
            }
            TryDelete(old);
            TryDelete(prev);
        }

        public JsonObject Read(string key, string expectedKind = null)
        {
            if (!CheckKey(key)) throw new SaveException("invalid-key", "invalid key");
            string main = PathFor(key);
            var parsed = TryParseFile(main);
            if (IsUsableRecord(parsed, expectedKind)) return parsed;
            // The temp file is the newer write; the old file is the previous copy that Swap moved aside.
            // A broken envelope (kind but no data) is not usable; a bare blob with no kind still is
            // (legacy career files). Try the side files when the main is missing, broken, or the
            // wrong kind (when the caller named one), so a retained .tmp of the expected kind can load.
            foreach (var side in new[] { main + ".tmp", main + ".old", main + ".prev" })
            {
                var recovered = TryParseFile(side);
                if (!IsUsableRecord(recovered, expectedKind)) continue;
                try
                {
                    File.WriteAllText(main, JsonWriter.Stringify(recovered));
                    TryDelete(side);
                }
                catch (IOException) { /* keep the side file */ }
                return recovered;
            }
            return null;
        }

        void Remove(string key)
        {
            if (!CheckKey(key)) throw new SaveException("invalid-key", "invalid key");
            TryDelete(PathFor(key));
            TryDelete(PathFor(key) + ".tmp");
            TryDelete(PathFor(key) + ".old");
            TryDelete(PathFor(key) + ".prev");
        }

        List<string> Keys()
        {
            var o = new SortedSet<string>(StringComparer.Ordinal);
            if (!Directory.Exists(dir)) return new List<string>();
            foreach (var f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f);
                foreach (var suffix in KeySuffixes)
                    if (name.EndsWith(suffix, StringComparison.Ordinal)) o.Add(name.Substring(0, name.Length - suffix.Length));
            }
            return new List<string>(o);
        }

        // Side files count: after a failed swap they can be the only copies of a record.
        static readonly string[] KeySuffixes = { ".json", ".json.tmp", ".json.old", ".json.prev" };

        static string FirstFile(string main)
        {
            foreach (var path in new[] { main, main + ".tmp", main + ".old", main + ".prev" })
                if (File.Exists(path)) return path;
            return null;
        }

        // True when a path other than skip is a usable envelope of the expected kind.
        // A JSON object with the wrong kind or no data is not enough; keep the verified temp.
        bool HasReadableCopyBesides(string skip, string main, JsonObject expected)
        {
            string kind = expected != null ? expected.Str("kind") : null;
            foreach (var path in new[] { main, main + ".tmp", main + ".old", main + ".prev" })
            {
                if (path == skip) continue;
                if (TryReadEnvelope(path, kind) != null) return true;
            }
            return false;
        }

        string PathFor(string key) => Path.Combine(dir, key + ".json");

        // A complete envelope (kind + data) or a bare legacy blob (no kind). A kind without data is broken.
        // When expectedKind is set, only that kind with data counts, so a wrong-kind main with a data
        // object cannot hide a retained side file. Bare blobs stay accepted when no kind is requested
        // (legacy career migration).
        static bool IsUsableRecord(JsonObject env, string expectedKind = null)
        {
            if (env == null) return false;
            if (expectedKind != null)
                return env.Str("kind") == expectedKind && env.Obj("data") != null;
            return string.IsNullOrEmpty(env.Str("kind")) || env.Obj("data") != null;
        }

        // A usable copy of this write must be an envelope of the expected kind, with data.
        static JsonObject TryReadEnvelope(string path, string kind = null)
        {
            var env = TryParseFile(path);
            if (env == null || string.IsNullOrEmpty(env.Str("kind")) || env.Obj("data") == null) return null;
            if (kind != null && env.Str("kind") != kind) return null;
            return env;
        }

        // Read failures (I/O, access) are treated as "not confirmed readable" so a failed write keeps the temp file.
        static JsonObject TryParseFile(string path)
        {
            try
            {
                return TryParse(File.Exists(path) ? File.ReadAllText(path) : null);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static JsonObject TryParse(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            try { return MiniJson.Parse(raw) as JsonObject; }
            catch (FormatException) { return null; }
        }

        static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } }
    }
}
