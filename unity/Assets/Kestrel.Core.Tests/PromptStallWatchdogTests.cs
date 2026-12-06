// Playtest KH-17..20: a call left open with the sim clock stopped never resolved (window and Auto-assist run on sim time).
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class PromptStallWatchdogTests
    {
        const double Stall = PromptStallWatchdog.StallAfterSeconds;

        [Test]
        public void FrozenClockBehindAnOpenCall_ResolvesAfterTheStallWindow()
        {
            var dog = new PromptStallWatchdog();
            Assert.IsFalse(dog.Tick(true, 1, 158.0, 100.0), "the first frame only arms");
            Assert.IsFalse(dog.Tick(true, 1, 158.0, 100.0 + Stall - 0.01));
            Assert.IsTrue(dog.Tick(true, 1, 158.0, 100.0 + Stall));
            Assert.AreEqual(1, dog.Fired);
        }

        [Test]
        public void ARunningClock_NeverFires_HoweverLongTheCallIsOpen()
        {
            var dog = new PromptStallWatchdog();
            for (int i = 0; i < 600; i++)
                Assert.IsFalse(dog.Tick(true, 1, 100.0 + i * 0.05, i * 0.05), "frame " + i);
            Assert.AreEqual(0, dog.Fired);
        }

        [Test]
        public void PauseSkipAndCoast_AreNotStalls()
        {
            var dog = new PromptStallWatchdog();
            for (int i = 0; i < 100; i++) Assert.IsFalse(dog.Tick(false, 1, 158.0, i * 0.1), "not live (held, skipping, coasting)");
            Assert.AreEqual(0, dog.Fired);
        }

        [Test]
        public void NoOpenCall_NeverFires()
        {
            var dog = new PromptStallWatchdog();
            for (int i = 0; i < 100; i++) Assert.IsFalse(dog.Tick(true, 0, 158.0, i * 0.1));
        }

        [Test]
        public void AfterARescue_TheNextStallGetsItsOwnWindow()
        {
            var dog = new PromptStallWatchdog();
            dog.Tick(true, 1, 10, 0);
            Assert.IsTrue(dog.Tick(true, 1, 10, Stall));
            Assert.IsFalse(dog.Tick(true, 1, 10, Stall + 1), "still frozen, but the window restarted");
            Assert.IsTrue(dog.Tick(true, 1, 10, 2 * Stall));
            Assert.AreEqual(2, dog.Fired);
        }

        [Test]
        public void ClockThatResumesMidWindow_ResetsTheStall()
        {
            var dog = new PromptStallWatchdog();
            dog.Tick(true, 1, 10, 0);
            Assert.IsFalse(dog.Tick(true, 1, 10, Stall - 0.5));
            Assert.IsFalse(dog.Tick(true, 1, 10.2, Stall - 0.4), "moved: re-arm");
            Assert.IsFalse(dog.Tick(true, 1, 10.2, Stall + 1.0));
            Assert.IsTrue(dog.Tick(true, 1, 10.2, Stall - 0.4 + Stall + 0.01));
        }

        [Test]
        public void DriverFeedsItBeforeTheHoldReturn_AndResolvesThroughTheDirectorSkip()
        {
            string root = Kestrel.Core.Data.Catalog.FindRepoRoot(System.IO.Directory.GetCurrentDirectory());
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "unity/Assets/Kestrel.Slice/Runtime/FlightDriver.cs"));
            int tick = src.IndexOf("promptStall.Tick(", System.StringComparison.Ordinal);
            int hold = src.IndexOf("if (Held) return;", tick, System.StringComparison.Ordinal);
            Assert.Greater(tick, 0, "FlightDriver must tick the watchdog");
            Assert.Greater(hold, tick, "the tick comes before the Held early return");
            StringAssert.Contains("Decisions.Skip(open[i].Call)", src);
        }
    }
}
