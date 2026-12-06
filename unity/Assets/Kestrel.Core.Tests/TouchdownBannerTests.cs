// Playtest KH-19: TOUCHDOWN stayed on screen through orbit and the burn.
using System.IO;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class TouchdownBannerTests
    {
        [Test]
        public void TheBanner_ClearsOnceTheTouchdownHasHadItsTime()
        {
            Assert.IsTrue(RecoveryViews.StillShowing(RecoveryPhase.Down, 0));
            Assert.IsFalse(RecoveryViews.StillShowing(RecoveryPhase.Down, RecoveryViews.TouchdownShowSec));
            Assert.IsFalse(RecoveryViews.StillShowing(RecoveryPhase.Down, 600));
        }

        [Test]
        public void RecoveryShow_HidesTheBanner_WhenDisarmed_AndWhenStale()
        {
            string root = Kestrel.Core.Data.Catalog.FindRepoRoot(Directory.GetCurrentDirectory());
            string src = File.ReadAllText(Path.Combine(root, "unity/Assets/Kestrel.Slice/Runtime/RecoveryShow.cs"));
            int disarmed = src.IndexOf("if (!armed || flight == null", System.StringComparison.Ordinal);
            int hide = src.IndexOf("callout.style.display = DisplayStyle.None", disarmed, System.StringComparison.Ordinal);
            int ret = src.IndexOf("return;", disarmed, System.StringComparison.Ordinal);
            Assert.Less(hide, ret, "the disarmed early return hides the banner first");
            StringAssert.Contains("RecoveryViews.StillShowing(sample.Phase, downAge)", src);
        }
    }
}
