// Playtest KH-19 (2026-12-05): at touchdown the booster-follow camera dropped below the landing deck (it only knew the sea
// plane), so the deck hid the booster. The floor the follow camera may not go under is the higher of the ground
// plane and the deck's top face, when a deck is up.
using System;

namespace Kestrel.Core.Flight
{
    public static class RecoveryCameraFloor
    {
        /// <summary>Metres the follow camera stays over the floor (matches the old ground clearance of 1 m).</summary>
        public const float Clearance = 1f;

        /// <summary>The surface the camera stays above: the ground, or the deck's top face when that is higher.
        /// <paramref name="deckTopY"/> is NaN (or negative infinity) when no deck is up.</summary>
        public static float Surface(float groundY, float deckTopY)
        {
            if (float.IsNaN(deckTopY) || float.IsInfinity(deckTopY)) return groundY;
            return Math.Max(groundY, deckTopY);
        }

        /// <summary>The lowest camera y: <see cref="Surface"/> plus <see cref="Clearance"/>.</summary>
        public static float MinCameraY(float groundY, float deckTopY) => Surface(groundY, deckTopY) + Clearance;
    }
}
