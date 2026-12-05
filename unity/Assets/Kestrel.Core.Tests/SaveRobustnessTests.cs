// Truncated and malformed saves must recover, and a failed rename must not lose both copies.
using System;
using System.IO;
using System.Text;
using Kestrel.Core.Economy;
using Kestrel.Core.Json;
using Kestrel.Core.Save;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class SaveRobustnessTests
    {
        const string Key = NativeStore.ProgressKey;
        // Every construct the reader handles: nesting, empties, literals, numbers, escapes, and non-ASCII text.
        const string Sample = "{\"kind\":\"progress\",\"data\":{\"a\":[1,-2.5e+3,true,false,null,[],{}],\"s\":\"q\\\"\\\\\\n\\u00e9 é\"}}";

        [Test]
        public void Parse_EveryByteTruncation_ThrowsOnlyFormatException()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutProgress(MiniJson.ParseObject(Sample));
                foreach (byte[] bytes in new[] { Encoding.UTF8.GetBytes(Sample), File.ReadAllBytes(MainPath(dir)) })
                {
                    Assert.IsNotNull(MiniJson.ParseObject(Encoding.UTF8.GetString(bytes)));
                    for (int n = 0; n < bytes.Length; n++) AssertFormatError(Encoding.UTF8.GetString(bytes, 0, n));
                }
            }
            finally { Directory.Delete(dir, true); }
        }

        [TestCase(null)]
        [TestCase("{")]
        [TestCase("[")]
        [TestCase("\"abc")]
        [TestCase("\"abc\\")]
        [TestCase("\"\\u00")]
        [TestCase("\"\\uZZZZ\"")]
        [TestCase("\"\\u-123\"")]
        [TestCase("{\"a\"")]
        [TestCase("-")]
        public void Parse_Malformed_ThrowsFormatException(string json) => AssertFormatError(json);

        [TestCase("{")]
        [TestCase("{\"kind\":\"progress\",\"data\":{\"n\":\"\\u00")]
        public void TruncatedMain_RecoversFromTemp_AndIsBackedUp(string truncated)
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutProgress(Progress(3));
                File.Copy(MainPath(dir), MainPath(dir) + ".tmp");
                File.WriteAllText(MainPath(dir), truncated);

                Assert.IsTrue(store.BackupCorruptMain(Key));
                Assert.AreEqual(truncated, File.ReadAllText(MainPath(dir) + ".bak"));
                Assert.AreEqual(3d, store.GetProgress().Num("n"));
                Assert.IsFalse(File.Exists(MainPath(dir) + ".tmp"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void TruncatedMain_WithoutTemp_ReadsNull()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                File.WriteAllText(MainPath(dir), "{\"kind\":");
                Assert.IsNull(store.Read(Key));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void Overwrite_KeepsExistingBackup_AndLeavesNoSideFiles()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutProgress(Progress(1));
                File.WriteAllText(MainPath(dir) + ".bak", "kept");
                store.PutProgress(Progress(2));
                Assert.AreEqual(2d, store.GetProgress().Num("n"));
                Assert.AreEqual("kept", File.ReadAllText(MainPath(dir) + ".bak"));
                Assert.AreEqual(2, Directory.GetFiles(dir).Length);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void FailedRename_RestoresTheOldCopy()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutProgress(Progress(1));
                store.Move = (from, to) =>
                {
                    if (from.EndsWith(".tmp", StringComparison.Ordinal)) throw new IOException("rename failed");
                    File.Move(from, to);
                };
                Assert.Throws<SaveException>(() => store.PutProgress(Progress(2)));
                Assert.IsTrue(File.Exists(MainPath(dir)));
                Assert.AreEqual(1d, store.GetProgress().Num("n"));
                Assert.AreEqual(1, Directory.GetFiles(dir).Length);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void FailedRenameAndRestore_KeepsAReadableTemp()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutProgress(Progress(1));
                store.Move = (from, to) =>
                {
                    if (to == MainPath(dir)) throw new IOException("rename failed");
                    File.Move(from, to);
                };
                Assert.Throws<SaveException>(() => store.PutProgress(Progress(2)));
                // Main was restored from .old, or .tmp/.old remains; a readable copy of either version must load.
                Assert.IsNotNull(store.GetProgress());
                Assert.IsTrue(File.Exists(MainPath(dir)) || File.Exists(MainPath(dir) + ".tmp") || File.Exists(MainPath(dir) + ".old"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [TestCase("{\"kind\":\"credits\",\"data\":{\"bal")]
        [TestCase("{\"kind\":\"other\"}")]
        public void UnreadableWallet_IsBackedUp_AndNeverOverwritten(string unreadable)
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                string main = Path.Combine(dir, NativeStore.CreditsKey + ".json");
                File.WriteAllText(main, unreadable);

                var wallet = CreditsWallet.Load(store, Table());
                Assert.IsTrue(wallet.RecordUnreadable);
                Assert.IsFalse(wallet.HasRecord);
                wallet.GiftBaseline(10);
                wallet.Save();

                Assert.AreEqual(unreadable, File.ReadAllText(main));
                Assert.AreEqual(unreadable, File.ReadAllText(main + ".bak"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void TruncatedWallet_RecoveredFromTemp_KeepsTheCorruptBytes()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                string main = Path.Combine(dir, NativeStore.CreditsKey + ".json");
                CreditsWallet.Load(store, Table()).Save();
                File.Copy(main, main + ".tmp");
                File.WriteAllText(main, "{");

                var wallet = CreditsWallet.Load(store, Table());
                Assert.IsTrue(wallet.HasRecord);
                Assert.IsFalse(wallet.RecordUnreadable);
                Assert.AreEqual("{", File.ReadAllText(main + ".bak"));
            }
            finally { Directory.Delete(dir, true); }
        }

        /// <summary>SaveHooks.Bind on the fallback wallet: gift on the first open, CatchUp on every later one.</summary>
        [Test]
        public void StorelessWallet_ReopeningTheSameRocket_KeepsThePaidParts()
        {
            var table = Table();
            var wallet = CreditsWallet.Load(null, table);
            wallet.GiftBaseline(0);
            wallet.Save();
            Assert.IsTrue(wallet.HasRecord, "the session wallet is initialized without a disk record");
            wallet.Balance = 100;
            Assert.IsTrue(wallet.TryApply(table.Legs));
            long afterBuy = wallet.Balance;

            if (!wallet.HasRecord) wallet.GiftBaseline(table.Legs);
            else wallet.CatchUp(table.Legs);
            wallet.Save();

            Assert.IsTrue(wallet.TryApply(0));
            Assert.AreEqual(afterBuy + table.Legs, wallet.Balance, "the paid part still refunds");
        }

        [TestCase(".tmp")]
        [TestCase(".old")]
        public void DesignLeftOnlyInASideFile_IsListedBeforeAnyDirectRead(string suffix)
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutDesign(new JsonObject(), "d1", "Kept");
                string main = Path.Combine(dir, NativeStore.DesignPrefix + "d1.json");
                File.Move(main, main + suffix);
                Assert.IsTrue(store.HasBytes(NativeStore.DesignPrefix + "d1"));

                var rows = store.ListDesigns();
                Assert.AreEqual(1, rows.Count);
                Assert.AreEqual("Kept", rows[0].Str("name"));
                Assert.IsTrue(File.Exists(main));
                Assert.IsFalse(File.Exists(main + suffix));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void DoubleRenameFailure_ListsTheDesignOnce_AndFallsBackToOld()
        {
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutDesign(new JsonObject(), "d1", "First");
                string main = Path.Combine(dir, NativeStore.DesignPrefix + "d1.json");
                store.Move = (from, to) =>
                {
                    if (to == main) throw new IOException("rename failed");
                    File.Move(from, to);
                };
                Assert.Throws<SaveException>(() => store.PutDesign(new JsonObject(), "d1", "Second"));
                File.WriteAllText(main + ".tmp", "{");

                var rows = store.ListDesigns();
                Assert.AreEqual(1, rows.Count);
                Assert.AreEqual("First", rows[0].Str("name"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void FailedRecoveryThenFailedWrite_KeepsAReadableCopy()
        {
            // Recovery left a truncated main and a readable .old. A later write used to delete .old
            // before the rename, then delete the verified .tmp because main still existed.
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                store.PutProgress(Progress(1));
                string main = MainPath(dir);
                File.Copy(main, main + ".old");
                File.WriteAllText(main, "{");
                store.Move = (from, to) =>
                {
                    if (from.EndsWith(".tmp", StringComparison.Ordinal) && to == main)
                        throw new IOException("rename failed");
                    File.Move(from, to);
                };
                Assert.Throws<SaveException>(() => store.PutProgress(Progress(2)));
                Assert.AreEqual(1d, store.GetProgress().Num("n"), "the readable .old (or restored main) must still load");
            }
            finally { Directory.Delete(dir, true); }
        }

        [TestCase("{\"kind\":\"other\"}")]
        [TestCase("{\"kind\":\"other\",\"data\":{}}")]
        [TestCase("{\"kind\":\"progress\"}")]
        public void FailedRename_UnusableMain_KeepsTheVerifiedTemp(string mainJson)
        {
            // A main that parses but has the wrong kind (even with a data object), or no data,
            // must not count as a surviving progress copy: cleanup would otherwise delete the
            // verified .tmp and GetProgress would return null without recovering it.
            string dir = TempDir();
            try
            {
                var store = new NativeStore(dir, () => 5, () => 0.5);
                string main = MainPath(dir);
                File.WriteAllText(main, mainJson);
                store.Move = (from, to) =>
                {
                    if (from.EndsWith(".tmp", StringComparison.Ordinal)) throw new IOException("rename failed");
                    File.Move(from, to);
                };
                Assert.Throws<SaveException>(() => store.PutProgress(Progress(2)));
                Assert.IsTrue(File.Exists(main + ".tmp"), "the verified progress temp must stay");
                Assert.AreEqual(2d, store.GetProgress().Num("n"));
            }
            finally { Directory.Delete(dir, true); }
        }

        static CreditsTable Table()

            => CreditsTable.Parse(File.ReadAllText(Path.Combine(Golden.Root, "data", "credits.json")));

        static void AssertFormatError(string json)
        {
            try { MiniJson.Parse(json); }
            catch (FormatException) { return; }
            catch (Exception e) { Assert.Fail(e.GetType().Name + " for: " + json); }
            Assert.Fail("parsed: " + json);
        }

        static JsonObject Progress(double n)
        {
            var o = new JsonObject();
            o.Add("n", n);
            return o;
        }

        static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "kh-robust-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string MainPath(string dir) => Path.Combine(dir, Key + ".json");
    }
}
