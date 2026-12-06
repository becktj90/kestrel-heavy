// Playtest KH-19: the follow camera sank below the landing deck at touchdown.
using System.IO;
using Kestrel.Core.Flight;
using NUnit.Framework;

namespace Kestrel.Core.Tests
{
    public class RecoveryCameraFloorTests
    {
        [Test]
        public void NoDeck_FloorIsTheGroundPlane()
        {
            Assert.AreEqual(0f, RecoveryCameraFloor.Surface(0f, float.NaN));
            Assert.AreEqual(1f, RecoveryCameraFloor.MinCameraY(0f, float.NaN));
            Assert.AreEqual(5f, RecoveryCameraFloor.Surface(5f, float.NegativeInfinity));
        }

        [Test]
        public void DeckAboveTheGround_RaisesTheFloorOverTheDeck()
        {
            Assert.AreEqual(3.2f, RecoveryCameraFloor.Surface(0f, 3.2f));
            Assert.AreEqual(4.2f, RecoveryCameraFloor.MinCameraY(0f, 3.2f), 1e-5f);
        }

        [Test]
        public void DeckBelowTheGround_NeverLowersTheFloor()
        {
            Assert.AreEqual(0f, RecoveryCameraFloor.Surface(0f, -2f));
        }

        [Test]
        public void RecoveryShow_AimsWithTheDeckFloor()
        {
            string root = Kestrel.Core.Data.Catalog.FindRepoRoot(Directory.GetCurrentDirectory());
            string src = File.ReadAllText(Path.Combine(root, "unity/Assets/Kestrel.Slice/Runtime/RecoveryShow.cs"));
            StringAssert.Contains("RecoveryCameraFloor.Surface(groundY, DeckTopY())", src);
            StringAssert.Contains("RecoveryCameraFloor.MinCameraY(groundY, DeckTopY())", src);
        }
    }
}
