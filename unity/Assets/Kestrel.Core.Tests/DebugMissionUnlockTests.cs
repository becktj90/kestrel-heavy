// QA-only -khStartMission / -khUnlockAll: parsing, and clearing a career up to the target like real passes.
using System;
using System.Collections.Generic;
using System.IO;
using Kestrel.Core.Economy;
using Kestrel.Core.Flight;
using Kestrel.Core.Save;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class DebugMissionUnlockTests
    {
        const int Count = 20;

        static int Parse(params string[] args) => DebugMissionUnlock.ParseTarget(args, Count);

        [Test]
        public void Parse_SpaceAndEqualsForms_AnyCase()
        {
            Assert.AreEqual(17, Parse("app", "-khStartMission", "KH-17"));
            Assert.AreEqual(17, Parse("app", "-khStartMission=KH-17"));
            Assert.AreEqual(17, Parse("app", "-KHSTARTMISSION=kh-17"));
            Assert.AreEqual(17, Parse("app", "-khstartmission", "kh17"));
        }

        [Test]
        public void Parse_BareIndex_CampaignId_AndLastMission()
        {
            Assert.AreEqual(17, Parse("-khStartMission", "17"));
            Assert.AreEqual(17, Parse("-khStartMission=17"));
            Assert.AreEqual(18, Parse("-khStartMission=m18"));
            Assert.AreEqual(20, Parse("-khStartMission", "KH-20"));
            Assert.AreEqual(1, Parse("-khStartMission=KH-1"));
        }

        [Test]
        public void Environment_FallbackAddsTokens()
        {
            var env = new System.Collections.Generic.Dictionary<string, string> { { "KH_START_MISSION", " KH-19 " } };
            var args = DebugMissionUnlock.WithEnvironment(new[] { "app" }, k => env.TryGetValue(k, out var v) ? v : null);
            Assert.IsTrue(DebugMissionUnlock.Asked(args));
            Assert.AreEqual(19, DebugMissionUnlock.ParseTarget(args, Count));
            env.Clear(); env["KH_UNLOCK_ALL"] = "1";
            Assert.AreEqual(20, DebugMissionUnlock.ParseTarget(DebugMissionUnlock.WithEnvironment(new[] { "app" }, k => env.TryGetValue(k, out var v) ? v : null), Count));
            env["KH_UNLOCK_ALL"] = "0";
            var none = DebugMissionUnlock.WithEnvironment(new[] { "app" }, k => env.TryGetValue(k, out var v) ? v : null);
            Assert.IsFalse(DebugMissionUnlock.Asked(none));
            Assert.AreEqual(0, DebugMissionUnlock.ParseTarget(none, Count));
            Assert.IsFalse(DebugMissionUnlock.Asked(DebugMissionUnlock.WithEnvironment(null, null)));
        }

        [Test]
        public void Parse_UnknownOrOutOfRange_IsIgnored()
        {
            Assert.AreEqual(0, Parse());
            Assert.AreEqual(0, DebugMissionUnlock.ParseTarget(null, Count));
            Assert.AreEqual(0, Parse("app", "-khTimeOfDay=night"));
            Assert.AreEqual(0, Parse("-khStartMission=KH-21"));
            Assert.AreEqual(0, Parse("-khStartMission=KH-0"));
            Assert.AreEqual(0, Parse("-khStartMission=0"));
            Assert.AreEqual(0, Parse("-khStartMission=-3"));
            Assert.AreEqual(0, Parse("-khStartMission=KH--3"));
            Assert.AreEqual(0, Parse("-khStartMission=banana"));
            Assert.AreEqual(0, Parse("-khStartMission="));
            Assert.AreEqual(0, Parse("-khStartMission"));
            Assert.AreEqual(0, Parse("-khStartMissionX=17"));
            Assert.AreEqual(0, DebugMissionUnlock.ParseTarget(new[] { "-khUnlockAll" }, 0));
        }

        [Test]
        public void Parse_UnlockAll_OpensLastMission_AndHighestWins()
        {
            Assert.AreEqual(20, Parse("-khUnlockAll"));
            Assert.AreEqual(20, Parse("-khunlockall"));
            Assert.AreEqual(20, Parse("-khStartMission=KH-5", "-khUnlockAll"));
            Assert.AreEqual(20, Parse("-khUnlockAll", "-khStartMission", "KH-5"));
            Assert.AreEqual(17, Parse("-khStartMission=KH-5", "-khStartMission=KH-17"));
        }

        [Test]
        public void Plan_NeverLowersProgress()
        {
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, DebugMissionUnlock.Plan(0, 4, Count));
            CollectionAssert.AreEqual(new[] { 3 }, DebugMissionUnlock.Plan(2, 4, Count));
            CollectionAssert.IsEmpty(DebugMissionUnlock.Plan(3, 4, Count));
            CollectionAssert.IsEmpty(DebugMissionUnlock.Plan(10, 4, Count));
            CollectionAssert.IsEmpty(DebugMissionUnlock.Plan(0, 1, Count));
            CollectionAssert.IsEmpty(DebugMissionUnlock.Plan(0, 21, Count));
            CollectionAssert.IsEmpty(DebugMissionUnlock.Plan(0, 0, Count));
        }

        static Campaign RealCampaign() => Campaign.Load(Golden.Root);
        const long MinorPerKc = 100000;

        /// <summary>The same career built by settling each mission one by one, as the debrief does.</summary>
        static Career ByHand(Campaign campaign, int upTo)
        {
            var c = Career.Start(campaign, MinorPerKc);
            for (int i = 1; i <= upTo; i++)
                Assert.IsTrue(c.Settle(i, true, 0, 0, null).accepted);
            return c;
        }

        [Test]
        public void Apply_FreshCareerToKh17_ClearsSixteen_WithTheirUnlocksAndBank()
        {
            var campaign = RealCampaign();
            Assert.AreEqual(Count, campaign.Missions.Count);
            var career = Career.Start(campaign, MinorPerKc);
            var done = DebugMissionUnlock.Apply(career, 17);

            Assert.AreEqual(16, done.Count);
            Assert.AreEqual(16, career.Cleared);
            Assert.IsTrue(career.MissionOpen(17));
            Assert.IsFalse(career.MissionOpen(18));
            var expected = new HashSet<string>(campaign.StarterUnlocks);
            for (int i = 1; i <= 16; i++)
                foreach (var id in campaign.Mission(i).Unlocks) expected.Add(id);
            CollectionAssert.AreEquivalent(expected, career.Unlocks);
            Assert.IsTrue(career.HasUnlock("hydrolox-upper"));
            var reference = ByHand(campaign, 16);
            Assert.AreEqual(reference.BankMinor, career.BankMinor);
            Assert.Greater(career.BankMinor, Career.Start(campaign, MinorPerKc).BankMinor);
        }

        [Test]
        public void Apply_UnlockAll_OpensKh20()
        {
            var campaign = RealCampaign();
            var career = Career.Start(campaign, MinorPerKc);
            DebugMissionUnlock.Apply(career, DebugMissionUnlock.ParseTarget(new[] { "-khUnlockAll" }, campaign.Missions.Count));
            Assert.AreEqual(19, career.Cleared);
            Assert.IsTrue(career.MissionOpen(20));
        }

        [Test]
        public void Apply_NeverLowersProgress()
        {
            var campaign = RealCampaign();
            var career = ByHand(campaign, 18);
            long bank = career.BankMinor;
            var unlocks = new HashSet<string>(career.Unlocks);
            CollectionAssert.IsEmpty(DebugMissionUnlock.Apply(career, 17));
            CollectionAssert.IsEmpty(DebugMissionUnlock.Apply(career, 5));
            Assert.AreEqual(18, career.Cleared);
            Assert.AreEqual(bank, career.BankMinor);
            CollectionAssert.AreEquivalent(unlocks, career.Unlocks);
        }

        [Test]
        public void Apply_FromPartialCareer_OnlyClearsTheGap()
        {
            var campaign = RealCampaign();
            var career = ByHand(campaign, 5);
            CollectionAssert.AreEqual(new[] { 6, 7, 8 }, DebugMissionUnlock.Apply(career, 9));
            Assert.AreEqual(ByHand(campaign, 8).BankMinor, career.BankMinor);
        }

        [Test]
        public void Apply_IsIdempotent()
        {
            var campaign = RealCampaign();
            var career = Career.Start(campaign, MinorPerKc);
            DebugMissionUnlock.Apply(career, 17);
            long bank = career.BankMinor;
            int unlocks = career.Unlocks.Count;
            CollectionAssert.IsEmpty(DebugMissionUnlock.Apply(career, 17));
            Assert.AreEqual(16, career.Cleared);
            Assert.AreEqual(bank, career.BankMinor);
            Assert.AreEqual(unlocks, career.Unlocks.Count);
        }

        [Test]
        public void Apply_ThroughCareerStore_SurvivesSaveAndReload()
        {
            var campaign = RealCampaign();
            string dir = Path.Combine(Path.GetTempPath(), "kh-debug-unlock-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new NativeStore(dir, () => 1_700_000_000_000, () => 0.25);
                var career = CareerStore.Load(store, campaign, MinorPerKc);
                DebugMissionUnlock.Apply(career.Career, 17);
                career.Save();
                long bank = career.Career.BankMinor;

                var again = CareerStore.Load(new NativeStore(dir, () => 1_700_000_000_001, () => 0.25), campaign, MinorPerKc);
                Assert.AreEqual(16, again.Career.Cleared);
                Assert.AreEqual(bank, again.Career.BankMinor);
                CollectionAssert.IsEmpty(DebugMissionUnlock.Apply(again.Career, 17));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
