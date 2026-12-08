// While the flight camera follows the booster (RecoveryShow.SteerCamera: boostback, entry, landing), the HUD's
// telemetry strip reads the booster, not the upper stage. Before: the #381 landing capture read S3's ascent numbers
// (T+491, 158.9 km, 4.53 km/s), a red Fair chip and BACK TO DESIGN while the booster hung 40 m over the Haven deck.
// Booster focus: ALT, UP/DOWN (vertical speed), FUEL (landing propellant left) and TO HAVEN (or TO PAD for a
// return-to-launch-site landing): the horizontal distance from the landing spot. In the grid-fin window the last
// cell is MISS instead: where the landing burn will put the stage from the deck's centre (wind drift plus the
// player's fin trim, BoosterDescent.AimM), so each Fins ◀ / ▶ tap shows its effect at once. The upper stage's health tabs, its stage chip and BACK TO DESIGN are hidden
// (visibility only, so nothing in the layout moves) and come back when the camera returns or the flight ends.
// Every number is read from the recovery sample BoosterLanding already steps; nothing here is new physics.
// Static text and colours, no blink or pulse (photosensitivity / Reduce Motion safe). No Unity types; AscentHud converts.
using System;
using System.Globalization;

namespace Kestrel.Core.Flight
{
    public enum FlightHudFocus { Ascent = 0, Booster = 1 }

    /// <summary>Colour slot of a booster cell, the same palette as the ascent strip (ink, amber, green).</summary>
    public enum BoosterHudTone { Ink = 0, Amber = 1, Green = 2 }

    public struct BoosterHudCell
    {
        /// <summary>Short key over the value (ALT, DOWN, FUEL, TO DECK).</summary>
        public string Key;
        /// <summary>The value as drawn ("40 m", "12 m/s", "35%").</summary>
        public string Value;
        /// <summary>The cell read out in words, for the tooltip (the project's VoiceOver pattern).</summary>
        public string Spoken;
        public BoosterHudTone Tone;
    }

    public struct BoosterHudReadout
    {
        public BoosterHudCell Alt, Vertical, Fuel, Target;

        public BoosterHudCell this[int i]
        {
            get
            {
                switch (i)
                {
                    case 0: return Alt;
                    case 1: return Vertical;
                    case 2: return Fuel;
                    case 3: return Target;
                    default: throw new ArgumentOutOfRangeException(nameof(i));
                }
            }
        }

        public const int Count = 4;
    }

    public static class BoosterHud
    {
        public const string AltKey = "ALT";
        public const string DownKey = "DOWN";
        public const string UpKey = "UP";
        public const string FuelKey = "FUEL";
        /// <summary>Horizontal distance to the Haven deck (playtest build 66: "TO DECK" / "TO PAD" did not say which).</summary>
        public const string DeckKey = "TO HAVEN";
        public const string PadKey = "TO PAD";
        /// <summary>Every key the booster strip can show, for the text-fit sweeps (FlightHudLayoutTests, WebLayoutModeTests).</summary>
        public static readonly string[] Labels = { AltKey, DownKey, UpKey, FuelKey, DeckKey, PadKey, BoosterDescent.MissKey };
        /// <summary>The widest booster readings per format (m, km, m/s, km/s, %, the MISS aim).</summary>
        public static readonly string[] ValueSamples = { "999 m", "999.9 km", "999 m/s", "9.99 km/s", "100%", "48 m ▶" };

        /// <summary>Fuel at or under this share of the landing reserve draws amber (static, never blinks).</summary>
        public const double LowFuel01 = 0.15;

        /// <summary>The HUD reads the booster exactly while the camera is steered onto it.</summary>
        public static FlightHudFocus Focus(bool cameraOnBooster) => cameraOnBooster ? FlightHudFocus.Booster : FlightHudFocus.Ascent;

        /// <summary>The upper stage's own chrome (health tabs, stage chip, BACK TO DESIGN) shows only in ascent focus.</summary>
        public static bool ShowsAscentChrome(FlightHudFocus focus) => focus == FlightHudFocus.Ascent;

        /// <summary>
        /// The red BACK TO DESIGN is the way out of a finished flight. It ends the flight at a tap, so it stays off
        /// while any stage is still flying: the ascent (upper-stage burns and the climax coast included) or the
        /// returning booster. A live flight is left through Pause.
        /// </summary>
        public static bool ShowsBackToDesign(bool ascentEnded, bool boosterFlying) => ascentEnded && !boosterFlying;

        /// <summary>The landing target's key: the Haven deck at sea, the pad for a return-to-launch-site landing.</summary>
        public static string TargetKey(string mode) => mode == "rtls" ? PadKey : DeckKey;

        /// <summary>Share of the landing reserve still aboard, 0..1 (0 when the craft carried no reserve).</summary>
        public static double Fuel01(double propKg, double reserveKg)
        {
            if (!(reserveKg > 0) || double.IsNaN(propKg)) return 0;
            double f = propKg / reserveKg;
            return f < 0 ? 0 : f > 1 ? 1 : f;
        }

        /// <summary>The HUD reads the booster exactly while the camera is steered onto it.
        /// <paramref name="deckOffsetM"/> is where the swell has moved the deck (#79): the TO DECK cell
        /// reads the deck's live position, 0 keeps the charted centre as before.</summary>
        public static BoosterHudReadout Read(in RecoverySample s, in RecoveryCraft craft, double deckOffsetM = 0)
        {
            var inv = CultureInfo.InvariantCulture;
            double alt = Math.Max(0, s.Alt);
            // Radial is the signed vertical speed (+ up); the sample's Sink is its falling half only.
            double vUp = s.Radial;
            bool rising = vUp > 0.5;
            double vAbs = Math.Abs(vUp);
            double fuel = Fuel01(s.Prop, craft.ReserveKg);
            int fuelPct = (int)Math.Round(fuel * 100.0, MidpointRounding.AwayFromZero);
            double miss = Math.Abs(s.MissM - deckOffsetM);
            bool pad = craft.Mode == "rtls";
            string place = pad ? "pad" : "deck";
            return new BoosterHudReadout
            {
                Alt = new BoosterHudCell
                {
                    Key = AltKey,
                    Value = Distance(alt, inv),
                    Spoken = "Booster height " + SpokenDistance(alt, inv) + ".",
                    Tone = BoosterHudTone.Ink,
                },
                Vertical = new BoosterHudCell
                {
                    Key = rising ? UpKey : DownKey,
                    Value = Speed(vAbs, inv),
                    Spoken = "Booster " + (rising ? "going up " : "coming down ") + SpokenSpeed(vAbs, inv) + ".",
                    Tone = BoosterHudTone.Ink,
                },
                Fuel = new BoosterHudCell
                {
                    Key = FuelKey,
                    Value = fuelPct.ToString(inv) + "%",
                    Spoken = "Landing fuel " + fuelPct.ToString(inv) + " percent left.",
                    Tone = fuel <= LowFuel01 ? BoosterHudTone.Amber : BoosterHudTone.Green,
                },
                Target = FinWindow(s) ? Miss(s, inv) : new BoosterHudCell
                {
                    Key = TargetKey(craft.Mode),
                    Value = Distance(miss, inv),
                    Spoken = (pad ? "Landing pad " : "Haven deck ") + SpokenDistance(miss, inv) + " away.",
                    Tone = BoosterHudTone.Amber,
                },
            };
        }

        /// <summary>The grid-fin window with the wind known: the last cell reads MISS (BoosterDescent.AimM).</summary>
        public static bool FinWindow(in RecoverySample s)
            => BoosterDescent.Stage(s) == BoosterDescentStage.FinSteer && !double.IsNaN(BoosterDescent.AimM(s));

        static BoosterHudCell Miss(in RecoverySample s, IFormatProvider inv)
        {
            double aim = BoosterDescent.AimM(s);
            double a = Math.Abs(aim);
            return new BoosterHudCell
            {
                Key = BoosterDescent.MissKey,
                Value = BoosterDescent.MissText(aim),
                Spoken = "Landing aim " + a.ToString("0", inv) + " metres " + (a < 0.5 ? "on the centre." : aim > 0 ? "east of the centre." : "west of the centre."),
                Tone = a <= LandingSkill.BullseyeM ? BoosterHudTone.Green : BoosterHudTone.Amber,
            };
        }

        /// <summary>The engineer's recovery numbers line (RecoveryShow.Call): phase, sink and tilt describe the booster's
        /// real coast, and the landing miss and propellant left are reported only when the booster is actually landing.
        /// An expendable booster was never going to land (BoosterLanding.Fate Expendable: the design picked no landing,
        /// so the attempt is ungraded), so a miss from the Haven deck and a 0 kg reserve would read as a landing that
        /// failed instead of a stage that was never meant to come back. Its coast numbers stay; the miss and prop go.</summary>
        public static string EngineerLine(in RecoverySample s, bool expendable)
        {
            var inv = CultureInfo.InvariantCulture;
            string line = s.Phase + "  sink " + s.Sink.ToString("0.0", inv)
                + " m/s  tilt " + s.TiltDeg.ToString("0.0", inv) + "°";
            if (!expendable)
                line += "  miss " + s.MissM.ToString("0", inv)
                    + " m  prop " + s.Prop.ToString("0", inv) + " kg";
            return line;
        }

        /// <summary>Metres under 1 km ("40 m"), then kilometres to one place ("12.3 km"), as the ascent ALT reads.</summary>
        public static string Distance(double m, IFormatProvider inv)
            => m < 999.5 ? m.ToString("0", inv) + " m" : (m / 1000.0).ToString("0.0", inv) + " km";

        /// <summary>m/s under 1 km/s, then km/s to two places, the ascent SPEED format.</summary>
        public static string Speed(double mps, IFormatProvider inv)
            => mps < 999.5 ? mps.ToString("0", inv) + " m/s" : (mps / 1000.0).ToString("0.00", inv) + " km/s";

        static string SpokenDistance(double m, IFormatProvider inv)
            => m < 999.5 ? m.ToString("0", inv) + " metres" : (m / 1000.0).ToString("0.0", inv) + " kilometres";

        static string SpokenSpeed(double mps, IFormatProvider inv) => mps.ToString("0", inv) + " metres a second";
    }
}
