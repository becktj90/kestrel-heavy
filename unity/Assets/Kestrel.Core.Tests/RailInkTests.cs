using Kestrel.Core.Ui;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class RailInkTests
    {
        [Test]
        public void EveryTimelineLabelReadsOverAnySky()
        {
            foreach (var ink in new[] { RailInk.Passed, RailInk.Upcoming, RailInk.Later })
                for (float sky = 0f; sky <= 1f; sky += 0.05f)
                    Assert.GreaterOrEqual(RailInk.Contrast(ink, sky), 4.5, "sky " + sky);
        }
    }
}
