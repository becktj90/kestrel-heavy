// Cached Headless reference ascent for designer max-Q.
// Quick() never runs this. A miss leaves maxQStale true.
// Cost: MissionFlightSetup (Stack.SimInputs plus the mission's aim) → the same RK4 step as Headless (dt 0.2 s, default steering, no sample buffer).
// The run goes to thrust cutoff. There is no early stop: a climb-only seal drops a descent peak,
// and a vacuum-periapsis bound both false-stopped the sounding rocket and ran slower than the full ascent.
// The integrator returns when thrust ends, so this is not an unpowered re-entry.
// Budget: the reference ascent is measured by `kestrel readout-bench`. Release builds of the shipped
// presets stay under 30 ms. Debug (what CI runs) is posted against that budget in docs/PHYSICS.md.
// The UI waits ReferenceDebounce.DebounceMs after the last edit, then calls Readout.Reference
// off the main thread, or ReferenceJob.Step with a ≤ 2 ms budget.
using System.Collections.Generic;
using Kestrel.Core.Data;
using Kestrel.Core.Flight;
using Kestrel.Core.Json;
using Kestrel.Core.Physics;
using Kestrel.Core.Save;
using Kestrel.Core.Vehicle;

namespace Kestrel.Core.Designer
{
    public static class ReferenceAscent
    {
        public const double FrameBudgetMs = 2;
        public const double TotalBudgetMs = 30;

        struct Entry
        {
            public string key;
            public double qPa, altM, maxG;
            public bool flown;
            public double lossGravity, lossDrag, lossSteering, minStability, minCar, burnoutSpeed;
            public double apoAltM;
            public FailureEvent failure;
            public List<FlightRisk> risks;
        }

        /// <summary>What Quick can copy out of a cached ascent. <see cref="flown"/> is false for a max-Q seed that did not run the failure model.</summary>
        public struct CachedFlight
        {
            public bool hit, flown;
            public double qPa, altM, maxG;
            public double lossGravity, lossDrag, lossSteering, minStability, minCar, burnoutSpeed;
            /// <summary>Kepler apogee at cutoff (what FlightBatch scores an apogee trip on). NaN when not flown.</summary>
            public double apoAltM;
            public FailureEvent failure;
            public List<FlightRisk> risks;
        }
        static readonly Dictionary<ulong, Entry> Cache = new Dictionary<ulong, Entry>();
        static readonly object Gate = new object();

        public static void Reset()
        {
            lock (Gate) Cache.Clear();
        }

        /// <summary>
        /// Catalog version, catalog content hash, and canonical design JSON.
        /// The cache stores this and compares it on a hash hit.
        /// </summary>
        public static string CanonicalKey(Catalog c, JsonObject design)
        {
            string ver = c != null && c.VersionKey != null ? c.VersionKey : "0";
            string body = c != null && c.ContentHash != null ? c.ContentHash : "0";
            // KH-7 E: the flight flies the live pad's briefing wind for (design hash, pad seed), so the key carries the
            // seed, and whether a briefing is readable (with none the flight is calm, as the live pad is there).
            return "cat=" + ver + ":" + body + "\nbrief=" + BriefingKey(PadSeed(design)) + "\n" + JsonWriter.Stringify(Canon(design));
        }

        /// <summary>FNV-1a 64-bit of <see cref="CanonicalKey"/>, 16 lowercase hex digits.</summary>
        public static string DesignHash(Catalog c, JsonObject design) => Fnv1a64(CanonicalKey(c, design)).ToString("x16");

        public static ulong Fnv1a64(string s)
        {
            ulong h = 14695981039346656037UL;
            if (s == null) return h;
            for (int i = 0; i < s.Length; i++)
            {
                h ^= s[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        public static bool TryGet(string key, out double qPa, out double altM) => TryGet(key, out qPa, out altM, out _);

        public static bool TryGet(string key, out double qPa, out double altM, out double maxG)
        {
            lock (Gate)
            {
                if (key != null && Cache.TryGetValue(Fnv1a64(key), out var e) && e.key == key)
                {
                    qPa = e.qPa; altM = e.altM; maxG = e.maxG; return true;
                }
            }
            qPa = 0; altM = 0; maxG = 0; return false;
        }

        public static void Store(string key, double qPa, double altM, double maxG)
        {
            if (key == null) return;
            lock (Gate) Cache[Fnv1a64(key)] = new Entry { key = key, qPa = qPa, altM = altM, maxG = maxG };
        }

        /// <summary>Full predict-ascent cache: losses, stability, risks and the first failure, if one was predicted.</summary>
        public static void Store(string key, SimResult sim)
        {
            if (key == null || sim == null) return;
            double burnout = double.NaN;
            if (sim.events != null)
                foreach (var e in sim.events)
                    if (e.type == "burnout" && e.v.HasValue) { burnout = e.v.Value; break; }
            lock (Gate)
                Cache[Fnv1a64(key)] = new Entry
                {
                    key = key, qPa = sim.maxQ, altM = sim.maxQAlt, maxG = sim.maxG, flown = true,
                    lossGravity = sim.lossGravity, lossDrag = sim.lossDrag, lossSteering = sim.lossSteering,
                    minStability = sim.minStability, minCar = sim.minCar, burnoutSpeed = burnout,
                    apoAltM = MissionScore.FlownApoAltM(sim),
                    failure = sim.failure, risks = sim.risks,
                };
        }

        public static bool TryGet(string key, out CachedFlight flight)
        {
            lock (Gate)
            {
                if (key != null && Cache.TryGetValue(Fnv1a64(key), out var e) && e.key == key)
                {
                    flight = new CachedFlight
                    {
                        hit = true, flown = e.flown, qPa = e.qPa, altM = e.altM, maxG = e.maxG,
                        lossGravity = e.lossGravity, lossDrag = e.lossDrag, lossSteering = e.lossSteering,
                        minStability = e.minStability, minCar = e.minCar, burnoutSpeed = e.burnoutSpeed,
                        apoAltM = e.flown ? e.apoAltM : double.NaN,
                        failure = e.failure, risks = e.risks,
                    };
                    return true;
                }
            }
            flight = default;
            return false;
        }

        public static QuickReadout Run(Catalog c, JsonObject design)
        {
            string key = CanonicalKey(c, design);
            if (!TryGet(key, out _, out _))
            {
                var sim = Simulate(c, design);
                Store(key, sim);
            }
            return Readout.Quick(c, design);
        }

        public static SimResult Simulate(Catalog c, JsonObject design) => Flight(c, Design.FromJson(design), PadSeed(design)).Run();

        /// <summary>
        /// The designer practice flight (#313): <see cref="Inputs"/> flown under the live pad's director, so the
        /// Ready check, the timeline and the pad share one throttle model. The predict monitor's seeded schedule
        /// (design hash 1, seed 1) drives the director, as it drives the monitor.
        /// </summary>
        public static DirectedFlight Flight(Catalog c, Design d) => Flight(c, d, PadSeed(d.ToJson()));

        /// <summary>As <see cref="Flight(Catalog, Design)"/> in the briefing wind and at the pad of <paramref name="briefingSeed"/>.</summary>
        public static DirectedFlight Flight(Catalog c, Design d, ulong briefingSeed)
        {
            var setup = Setup(c, d, briefingSeed);
            var director = MissionFlightSetup.Director(c, setup, d, PredictHash, PredictSeed);
            var flight = MissionFlightSetup.Start(setup, director);
            // #314 + #313: the designer stops where play breaks up (PlayedChecks), under the pad's director.
            flight.Checks = new PlayedChecks(c, d, setup.Stages, setup.Options, flight.Sim);
            return flight;
        }

        /// <summary>The predict monitor's hash and seed (<see cref="Stack.SimInputs"/> builds it with the defaults).</summary>
        public const ulong PredictHash = 1, PredictSeed = 1;

        /// <summary>The live pad's default mission seed (AscentFlight.ReadSeed), for a call that names none.</summary>
        public const ulong BriefingSeed = 1;

        /// <summary>
        /// The mission seed the pad would fly this design document with now: the design's own seed, else the session's
        /// (today's Daily), else 1. The same rule AscentFlight.Prepare uses, so the designer predicts today's wind and
        /// not seed 1's.
        /// </summary>
        public static ulong PadSeed(JsonObject design)
        {
            var session = GameSession.Current;
            return FlightSeed.ForAscent(design, session != null ? session.Seed : (ulong?)null);
        }

        /// <summary>
        /// #314: the live monitor (Predict off), so the designer breaks up where play does. KH-7 E: under the live pad's
        /// briefing wind and launch site for (design hash, seed), from <see cref="Briefing(Design, ulong)"/>.
        /// </summary>
        static MissionFlightInputs Setup(Catalog c, Design d, ulong seed)
            => MissionFlightSetup.Build(c, MissionFor(c, d), d, MissionFlightSetup.BatchDt, Site(Briefing(d, seed)));

        static string briefingRoot;
        static bool briefingRootRead;

        /// <summary>The checkout the briefing data is read from, or null on a player build (then BriefingBooks).</summary>
        static string BriefingRoot
        {
            get
            {
                lock (Gate)
                {
                    if (!briefingRootRead) { briefingRoot = Catalog.RepoRootOrNull(); briefingRootRead = true; }
                    return briefingRoot;
                }
            }
        }

        /// <summary>True when a checkout or installed books can build a briefing card (DECISIONS #86).</summary>
        static bool BriefingReady => BriefingRoot != null || BriefingBooks.HasBooks;

        static string BriefingKey(ulong seed)
            => BriefingReady ? "seed" + seed.ToString(System.Globalization.CultureInfo.InvariantCulture) : "calm";

        /// <summary>
        /// KH-7 E: the briefing card the live pad flies for this design at <paramref name="seed"/>. The same call AscentFlight.Prepare
        /// makes (MissionBriefing.Load for a campaign mission "mN", MissionBriefing.Free otherwise) with the design's
        /// FlightBatch.DesignHash. Null when no briefing data is readable or it fails; the flight is calm then, as the pad's is.
        /// On a player build the books come from Resources via BriefingBooks (DECISIONS #86), so the device matches the predictor.
        /// </summary>
        public static MissionBriefing Briefing(Design d, ulong seed)
        {
            if (d == null || !BriefingReady) return null;
            try
            {
                ulong hash = FlightBatch.DesignHash(d);
                return MissionBriefing.ForPad(BriefingRoot, MissionIndex(d), hash, seed);
            }
            catch (System.Exception) { return null; }
        }

        /// <summary>The campaign index of a design's missionId ("m5" is 5), 0 for a free build. As AscentFlight.MissionIndex.</summary>
        public static int MissionIndex(Design d)
        {
            string id = d != null ? d.missionId : null;
            if (string.IsNullOrEmpty(id) || id.Length < 2 || (id[0] != 'm' && id[0] != 'M')) return 0;
            return int.TryParse(id.Substring(1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0;
        }

        /// <summary>The pad and wind of a briefing card, as AscentFlight.Prepare hands them to FlightDriver.Launch.</summary>
        static MissionFlightSite Site(MissionBriefing card)
        {
            if (card == null) return null;
            var site = new MissionFlightSite { Wind = card.Wind };
            if (card.Site != null) { site.HasLatitude = true; site.LatitudeDeg = card.Site.LatitudeDeg; }
            return site;
        }

        /// <summary>
        /// Predict inputs: the same <see cref="MissionFlightSetup"/> the live pad flight and FlightBatch fly (F1). The
        /// monitor is the live one (Predict off) and the flight runs under <see cref="PlayedChecks"/>, so the designer
        /// stops where play breaks up (#314). A design whose missionId (or kh- orbit) is a campaign
        /// mission gets that mission's aim, cutoff, run length, coast boil-off and held-out landing fuel. Before F1 the
        /// designer built its own Stack.SimInputs and aimed an apogee hop at its apogee, so a 100 km hop was called
        /// "out of fuel" at its normal burnout. A free build keeps the design's own orbit (an apogee target is
        /// judged against the 1 km hop floor, in MissionFlightSetup for the pad too).
        /// </summary>
        public static (List<SimStage> stages, SimOptions opts) Inputs(Catalog c, JsonObject design)
        {
            var setup = Setup(c, Design.FromJson(design), PadSeed(design));
            return (setup.Stages, setup.Options);
        }

        /// <summary>As <see cref="Inputs(Catalog, JsonObject)"/> for a parsed design, which carries no seed of its own: the session's, else 1.</summary>
        public static (List<SimStage> stages, SimOptions opts) Inputs(Catalog c, Design design)
        {
            var setup = Setup(c, design, PadSeed(design.ToJson()));
            return (setup.Stages, setup.Options);
        }

        /// <summary>The campaign mission a design flies: its missionId, else its catalog orbit key. Null for a free build.</summary>
        public static CampaignMission MissionFor(Catalog c, Design d)
        {
            if (c == null || d == null) return null;
            if (!string.IsNullOrEmpty(d.missionId) && c.CampaignMissions.TryGetValue(d.missionId, out var byId)) return byId;
            if (!string.IsNullOrEmpty(d.payloadOrbit) && c.CampaignMissions.TryGetValue(d.payloadOrbit, out var byOrbit)) return byOrbit;
            return null;
        }

        /// <summary>The reference ascent is a full powered flight. Same steps as <see cref="Headless.Simulate"/>.</summary>
        public static SimResult Fly(System.Collections.Generic.IList<SimStage> stages, SimOptions opts)
            => Headless.Simulate(stages, opts);

        static object Canon(object v)
        {
            if (v is JsonObject o)
            {
                var keys = new List<string>(o.Order);
                keys.Sort(System.StringComparer.Ordinal);
                var n = new JsonObject();
                foreach (var k in keys) n.Add(k, Canon(o[k]));
                return n;
            }
            if (v is List<object> a)
            {
                var n = new List<object>(a.Count);
                foreach (var x in a) n.Add(Canon(x));
                return n;
            }
            return v;
        }
    }

    /// <summary>300 ms after the last committed edit, matching web SIM_DEBOUNCE_MS. The clock is injected so tests do not sleep.</summary>
    public sealed class ReferenceDebounce
    {
        public const int DebounceMs = 300;
        string hash;
        long editMs;
        bool pending;

        public void NoteEdit(string designHash, long nowMs)
        {
            hash = designHash;
            editMs = nowMs;
            pending = true;
        }

        public bool Due(long nowMs, out string designHash)
        {
            designHash = null;
            if (!pending || nowMs - editMs < DebounceMs) return false;
            designHash = hash;
            pending = false;
            return true;
        }
    }

    /// <summary>One reference ascent, advanced in wall-time slices. Step(2) stays inside a frame; Step until true matches Readout.Reference.</summary>
    public sealed class ReferenceJob
    {
        readonly string key;
        readonly DirectedFlight sim;
        bool done;
        public bool Done => done;

        public ReferenceJob(Catalog c, JsonObject design)
        {
            key = ReferenceAscent.CanonicalKey(c, design);
            sim = ReferenceAscent.Flight(c, Design.FromJson(design), ReferenceAscent.PadSeed(design));
        }

        /// <summary>Run ticks until the ascent ends or <paramref name="budgetMs"/> of wall time has elapsed. At least one tick runs when work remains, so a 0 budget still advances.</summary>
        public bool Step(double budgetMs)
        {
            if (done) return true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (!sim.Step())
                {
                    var r = sim.Finish();
                    ReferenceAscent.Store(key, r);
                    done = true;
                    return true;
                }
                if (sw.Elapsed.TotalMilliseconds >= budgetMs) return false;
            }
        }
    }
}
