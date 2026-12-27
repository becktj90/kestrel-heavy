// Plays one failure on the vehicle already built by SliceApp, then opens the post-flight card.
// Registered once from SliceApp after the #187–#192 detail art landed on main.
// Particles use URP Particles/Unlit with the same keywords PadGlow already enables.
// No new shader keyword, so the iOS stripper keeps the variant that build 101 lost.
using System.Collections.Generic;
using Kestrel.Core.Flight;
using Kestrel.Core.Physics;
using Kestrel.Slice;
using Kestrel.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Kestrel.Game.Failure
{
    public sealed class FailureHost : MonoBehaviour
    {
        public const string ParticleShader = "Universal Render Pipeline/Particles/Unlit";

        FlightDriver flight;
        VisualElement ui;
        FailureCue cue = new FailureCue();
        Vector3[] exits = new Vector3[0];
        readonly TelemetryLog log = new TelemetryLog();
        bool played;
        bool reported;
        SimResult closedResult;
        readonly ReportLatch latch = new ReportLatch();
        readonly ReportWatchdog reportWatchdog = new ReportWatchdog();
        Mesh intactMesh;
        float age;
        bool reduce;
        bool cardPending;
        bool cardTapped;
        /// <summary>The failure is playing and its result card is still to come (FailureFx.CardDelaySeconds, or a tap).</summary>
        public bool CardPending => cardPending;
        /// <summary>Age (s) at which the pending card opens.</summary>
        public float CardDueAt { get; private set; }
        /// <summary>Tests only: decide Reduce Motion for live failures instead of the player prefs (null = the prefs). Nothing in play sets it.</summary>
        public static bool? ReduceMotionOverride;
        FailureEvent failure;
        FailurePlan plan = new FailurePlan();
        int seenEvents;
        double nextSample = -1, prevT, prevV, lossG, lossD, lossS;
        Quaternion baseRotation = Quaternion.identity;
        Mesh lowerMesh, upperMesh;
        Transform upper;
        Transform[] bits = new Transform[8];
        HullPlates plates;
        Transform marker;
        ParticleSystem burst;
        bool emitted;
        PlumeController plume;
        Material particleMat, markerMat, bitMat;
        readonly FailurePool pool = new FailurePool();

        public TelemetryLog Log => log;
        public FailurePlan Plan => plan;
        public bool Played => played;
        public VisualElement Card { get; private set; }

        public static FailureHost Attach(GameObject rocket, FlightDriver flight, VisualElement ui, RocketMeshBuilder.Result built)
        {
            if (rocket == null) return null;
            var host = rocket.GetComponent<FailureHost>();
            if (host == null) host = rocket.AddComponent<FailureHost>();
            host.Bind(flight, ui, built);
            return host;
        }

        public void Bind(FlightDriver flightDriver, VisualElement root, RocketMeshBuilder.Result built)
        {
            flight = flightDriver;
            // A rebuilt rocket gets a new host. The finished flight's result is still on the driver;
            // without this the next frame re-opened the card and swallowed the tap that left it.
            if (!played) latch.Arm(flight != null ? flight.Result : null);
            reportWatchdog.Reset();
            ui = root;
            plume = flight != null ? flight.Plume : null;
            cue = FromRocket(built);
            exits = Exits(built);
        }

        /// <summary>Capture and tests: play a failure without a running flight.</summary>
        public void Play(FailureEvent ev, FailureCue scene, Vector3[] engines, bool? reduceMotion) => Play(ev, scene, engines, reduceMotion, true);

        /// <summary>Capture and tests: <paramref name="cardNow"/> false plays the failure the way a live flight does, with the card held back.</summary>
        public void Play(FailureEvent ev, FailureCue scene, Vector3[] engines, bool? reduceMotion, bool cardNow)
        {
            if (scene != null) cue = scene;
            if (engines != null) exits = engines;
            reduce = reduceMotion ?? Comfort.ReduceMotion;
            Begin(ev, cardNow);
        }

        /// <summary>Open the held-back card now (a tap, or a capture after its show frame).</summary>
        public void OpenCardNow()
        {
            if (!cardPending) return;
            cardPending = false;
            ShowCardOrUndo();
        }

        /// <summary>
        /// A retry keeps this host. Drop the last report, the playback, the telemetry and the
        /// broken mesh so the next result can open its own card. The result already on the
        /// driver is remembered and ignored until Launch replaces it.
        /// </summary>
        public void ResetFlight()
        {
            // A pass never calls Begin, so baseRotation is still the default and the mesh is whole.
            bool broke = played;
            latch.Arm(flight != null ? flight.Result : null);
            reportWatchdog.Reset();
            played = false;
            cardPending = false;
            cardTapped = false;
            reported = false;
            failure = null;
            age = 0f;
            emitted = false;
            seenEvents = 0;
            nextSample = -1;
            prevT = 0;
            prevV = 0;
            lossG = 0;
            lossD = 0;
            lossS = 0;
            log.Clear();
            if (Card != null)
            {
                if (Card.parent != null) Card.RemoveFromHierarchy();
                Card = null;
            }
            if (!broke) return;
            var filter = GetComponent<MeshFilter>();
            if (filter != null && intactMesh != null) filter.sharedMesh = intactMesh;
            if (upper != null)
            {
                Destroy(upper.gameObject);
                upper = null;
            }
            if (lowerMesh != null) { Destroy(lowerMesh); lowerMesh = null; }
            if (upperMesh != null) { Destroy(upperMesh); upperMesh = null; }
            HideBits();
            DropPlates();
            if (marker != null) marker.gameObject.SetActive(false);
            transform.localRotation = baseRotation;
            if (burst != null) burst.Clear(true);
            if (plume != null)
            {
                double ambient = flight != null ? flight.AmbientPressure : Atmosphere.P0;
                double speed = flight != null ? flight.Speed : 0;
                plume.Apply(1, ambient, speed);
            }
        }

        public void Seek(float seconds)
        {
            age = seconds < 0f ? 0f : seconds;
            ApplyPose();
        }

        void Update()
        {
            if (!Application.isPlaying || flight == null) return;
            Sample();
            if (flight.Result == null)
                flight.EnsureReportReady(Time.unscaledTime);
            // Only an on-screen card counts. latch.Reported / reported can be true while
            // cardPending still waits on RecoveryLog.Active — counting those as "reported"
            // made this host's watchdog never Release (Trevor mission-done softlock).
            bool cardUp = CardIsUp();
            bool ascentOver = flight.Result != null || (flight.Sim != null && flight.Sim.Done);
            reportWatchdog.TryRelease(ascentOver, RecoveryLog.Active, cardUp, Time.unscaledTime);
            if (played)
            {
                Seek(age + Time.deltaTime);
                if (cardPending)
                {
                    if (Tapped()) cardTapped = true;
                    if (FailureFx.CardOpens(age, CardDueAt, cardTapped, RecoveryLog.Active)) OpenCardNow();
                }
                else if (!cardUp && !RecoveryLog.Active)
                {
                    // OpenCardNow cleared cardPending; ShowCardOrUndo may have UndoOpen'd the latch.
                    // Keep presenting without requiring latch.Reported (Codex P2 on #531).
                    try { ShowCard(); }
                    catch (System.Exception e) { Debug.LogWarning("[Kestrel] post-flight card: " + e.Message); }
                }
                return;
            }
            var result = flight.Result;
            if (result == null) return;
            bool failed = result.failure != null;
            // #333: wait for booster landing to complete before showing the failure card.
            // The latch's recovering wait covers the pass path only ("a failure opens at
            // once"), so the failure path checks RecoveryLog.Active itself, before the
            // latch, so the player gets their landing attempt. Checked before TryOpen so
            // the latch is not consumed while the recovery is still running.
            // The watchdog above is what stops that wait from lasting forever.
            if (failed && RecoveryLog.Active) return;
            // A GTO or C3 flight's card also waits for the transfer / departure burn on screen (FlightDriver.Departure).
            // Only a flight with no ascent failure has one, so a loss still opens at once.
            if (flight.ReportHeld) return;
            // A booster touchdown the player is watching stays up a moment before the card covers it.
            if (!failed && Time.unscaledTime < ReportWatchdog.CardNotBefore) return;
            if (!latch.TryOpen(result, failed, flight.Running, RecoveryLog.Active))
            {
                if (latch.Reported && !CardIsUp() && !RecoveryLog.Active && !flight.Running)
                    RetryShowCard();
                return;
            }
            reduce = ReduceMotionOverride ?? Comfort.ReduceMotion;
            StampLosses(result);
            if (!failed)
            {
                failure = null;
                ShowCardOrUndo();
                return;
            }
            Begin(result.failure, false);
            reported = true;
            closedResult = result;
        }

        bool CardIsUp() => Card != null || (ui != null && ui.Q(ReportView.RootName) != null);

        /// <summary>
        /// SliceApp's FlightUiWatchdog: the flight is over, nothing the player can tap is on screen and this flight's
        /// card never opened. Open it now, the same card ShowCard builds. True when a card is up afterwards.
        /// </summary>
        public bool RequestCard()
        {
            // A card built but never attached (Present threw after ReportView.Build) still read as "up" here.
            if (Card != null && Card.panel == null) Card = null;
            if (CardIsUp()) return true;
            if (flight == null || flight.Result == null) return false;
            cardPending = false;
            if (failure == null && flight.Result.failure != null) failure = flight.Result.failure;
            try { ShowCard(); }
            catch (System.Exception e) { Debug.LogWarning("[Kestrel] watchdog card: " + e.Message); }
            return CardIsUp();
        }

        /// <summary>ShowCard never landed a card after the latch fired — try again.</summary>
        void RetryShowCard()
        {
            latch.UndoOpen();
            if (flight == null || flight.Result == null) return;
            var result = flight.Result;
            bool failed = result.failure != null;
            if (!latch.TryOpen(result, failed, flight.Running, RecoveryLog.Active)) return;
            if (!failed) { failure = null; ShowCardOrUndo(); }
            else if (!cardPending && Card == null) ShowCardOrUndo();
        }

        void ShowCardOrUndo()
        {
            try { ShowCard(); }
            catch (System.Exception e) { Debug.LogWarning("[Kestrel] post-flight card: " + e.Message); }
            if (Card == null && (ui == null || ui.Q(ReportView.RootName) == null))
                latch.UndoOpen();
        }

        static bool Tapped()
        {
            try
            {
                if (Input.GetMouseButtonDown(0)) return true;
                for (int i = 0; i < Input.touchCount; i++) if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            }
            catch (System.InvalidOperationException) { }
            return false;
        }

        void Begin(FailureEvent ev, bool cardNow)
        {
            failure = ev;
            played = true;
            age = 0f;
            baseRotation = transform.localRotation;
            if (ev != null)
            {
                cue.EngineIndex = ev.engineIndex;
                if (ev.kind == "structural-maxq" && ev.cause == "q") cue.QPa = (float)ev.value;
                if (ev.kind == "leg-collapse") { cue.Sink = (float)ev.value; cue.VLeg = (float)ev.limit; }
            }
            SeedIfEmpty(ev);
            plan = FailureFx.Plan(ev != null ? ev.kind : "", ev != null ? ev.cause : "", cue, 0f, reduce);
            ApplyPose();
            CardDueAt = FailureFx.CardDelaySeconds(plan.Mode, reduce);
            cardPending = false;
            cardTapped = false;
            // The break-up plays now, live. Its card waits for the show and for a booster landing still in the air (#333).
            if (cardNow || FailureFx.CardOpens(0f, CardDueAt, false, RecoveryLog.Active)) ShowCardOrUndo();
            else cardPending = true;
        }

        void ApplyPose()
        {
            plan = FailureFx.Plan(failure != null ? failure.kind : "", failure != null ? failure.cause : "", cue, age, reduce);
            if (plan.Mode == FailureFx.BreakMode || plan.Mode == FailureFx.TumbleMode || plan.Mode == FailureFx.BumpMode)
                EnsureSplit();
            if (upper != null)
            {
                upper.localPosition = new Vector3(plan.Shake, plan.Gap, 0f);
                float spin = plan.Mode == FailureFx.BreakMode ? plan.AngleDeg : plan.AngleDeg * 0.25f;
                upper.localRotation = Quaternion.Euler(spin * 0.15f, 0f, spin);
            }
            if (plan.Mode == FailureFx.TumbleMode || plan.Mode == FailureFx.BumpMode || plan.Mode == FailureFx.FoldMode)
                transform.localRotation = baseRotation * Quaternion.Euler(0f, 0f, plan.AngleDeg);
            if (plan.Mode == FailureFx.FoldMode) PlaceLegs();
            else if (plan.Mode == FailureFx.BreakMode) PlaceShards();
            else HideBits();
            ShowMarker();
            CutPlume();
            EmitOnce();
        }

        void ShowMarker()
        {
            bool on = plan.Mode == FailureFx.BellMode || plan.Mode == FailureFx.SputterMode
                || plan.Mode == FailureFx.GlowMode || plan.Mode == FailureFx.FrostMode
                || plan.Mode == FailureFx.BreakMode;
            if (!on)
            {
                if (marker != null) marker.gameObject.SetActive(false);
                return;
            }
            if (marker == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "FailureMarker";
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                go.transform.SetParent(transform, false);
                marker = go.transform;
                // CreatePrimitive leaves Unity's Default-Material (Standard), which a URP player does not ship: the
                // marker drew as a flat magenta ball on WebGL (QA #417). Pinned URP material, or no marker at all.
                markerMat = Kestrel.Kit.FxMaterials.Solid(Tint(plan.Tint), "FailureMarker", glow: true);
                Kestrel.Kit.FxMaterials.Apply(go.GetComponent<Renderer>(), markerMat);
            }
            marker.gameObject.SetActive(true);
            marker.localPosition = BurstPoint(0f);
            marker.localScale = Vector3.one * MarkerSize(plan.Mode, plan.Gap, plan.Flash, cue.Radius);
            if (markerMat != null)
            {
                var tint = Tint(plan.Tint);
                if (markerMat.HasProperty("_BaseColor")) markerMat.SetColor("_BaseColor", tint);
                markerMat.color = tint;
                if (markerMat.HasProperty("_EmissionColor")) markerMat.SetColor("_EmissionColor", tint * 0.6f);
            }
        }

        /// <summary>Marker diameter. A break used to grow with the gap to 2.4 + 28 x 0.45 = 15 m, a ball far wider than the
        /// rocket. ExplosionFx is the blast now; the marker stays within two body diameters (radius x 4).</summary>
        public static float MarkerSize(string mode, float gap, bool flash, float bodyRadius)
        {
            float size = mode == FailureFx.BreakMode ? 2.4f + gap * 0.45f : flash ? 1.8f : 1.1f;
            float cap = Mathf.Max(1.1f, (bodyRadius > 0f ? bodyRadius : 1.6f) * 4f);
            return Mathf.Min(size, cap);
        }

        void EnsureSplit()
        {
            if (plan.Gap <= 0.01f && plan.Mode != FailureFx.BreakMode) return;
            if (upper != null) return;
            var filter = GetComponent<MeshFilter>();
            var renderer = GetComponent<MeshRenderer>();
            if (filter == null || filter.sharedMesh == null) return;
            if (intactMesh == null) intactMesh = filter.sharedMesh;
            if (plan.Mode != FailureFx.BreakMode || !Shatter(filter.sharedMesh, renderer))
                FailureCut.Halves(filter.sharedMesh, plan.JointY, out lowerMesh, out upperMesh);
            if (lowerMesh.vertexCount > 0) filter.sharedMesh = lowerMesh;
            if (upperMesh.vertexCount == 0) return;
            var go = new GameObject("FailureUpper");
            go.transform.SetParent(transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = upperMesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (renderer != null) mr.sharedMaterial = renderer.sharedMaterial;
            upper = go.transform;
        }

        /// <summary>B10: the wall round the joint breaks into Voronoi plates, so the two halves are cut either side of it.</summary>
        bool Shatter(Mesh whole, Renderer skin)
        {
            float radius = cue.Radius;
            if (cue.Joints != null && plan.JointIndex >= 0 && plan.JointIndex < cue.Joints.Length && cue.Joints[plan.JointIndex].Radius > 0.05f)
                radius = cue.Joints[plan.JointIndex].Radius;
            float half = HullFracture.HalfBand(plan.JointY, radius, cue.AftY, whole.bounds.max.y);
            var paint = skin != null && skin.sharedMaterial != null && skin.sharedMaterial.HasProperty("_BaseColor") ? skin.sharedMaterial.GetColor("_BaseColor") : Color.white;
            DropPlates();
            plates = HullPlates.Build(transform, plan.JointY, radius, half, QualitySettings.GetQualityLevel(), paint);
            if (plates == null) return false;
            FailureCut.Halves(whole, plan.JointY - half, out lowerMesh, out var rest);
            Destroy(rest);
            FailureCut.Halves(whole, plan.JointY + half, out rest, out upperMesh);
            Destroy(rest);
            return true;
        }

        void DropPlates()
        {
            if (plates != null) plates.Destroy();
            plates = null;
        }

        void PlaceShards()
        {
            if (plates != null) { HideBits(); plates.Pose(age, reduce); return; }
            if (plan.Gap < 0.4f) { HideBits(); return; }
            const int n = 8;
            EnsureBits(n);
            for (int i = 0; i < n; i++)
            {
                var shard = FailureFx.Shard(i, n, plan.Gap, plan.JointY, age);
                var bit = bits[i];
                if (bit == null) continue;
                bit.gameObject.SetActive(true);
                bit.localPosition = new Vector3(shard.X, shard.Y, shard.Z);
                bit.localRotation = Quaternion.Euler(shard.Spin, shard.Spin * 0.7f, i * 20f);
                bit.localScale = new Vector3(shard.Scale, shard.Scale * 1.5f, shard.Scale);
            }
        }

        void PlaceLegs()
        {
            var legs = new LegPose[LandingLayout.Count];
            FailureFx.FoldedLegs(cue.Radius, cue.AftY, plan.Fold01, legs);
            EnsureBits(LandingLayout.Count * 2);
            for (int i = 0; i < legs.Length; i++)
            {
                PoseBit(bits[i * 2], legs[i].HipX, legs[i].HipY, legs[i].HipZ, legs[i].KneeX, legs[i].KneeY, legs[i].KneeZ);
                PoseBit(bits[i * 2 + 1], legs[i].KneeX, legs[i].KneeY, legs[i].KneeZ, legs[i].FootX, legs[i].FootY, legs[i].FootZ);
            }
        }

        void PoseBit(Transform bit, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            if (bit == null) return;
            bit.gameObject.SetActive(true);
            var a = new Vector3(x0, y0, z0);
            var b = new Vector3(x1, y1, z1);
            var span = b - a;
            float len = span.magnitude;
            bit.localPosition = (a + b) * 0.5f;
            bit.localRotation = len > 1e-4f ? Quaternion.FromToRotation(Vector3.up, span / len) : Quaternion.identity;
            bit.localScale = new Vector3(0.08f, Mathf.Max(0.05f, len * 0.5f), 0.08f);
        }

        void EnsureBits(int count)
        {
            if (bits.Length < count) bits = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                if (bits[i] != null) continue;
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.name = "FailureLeg";
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                go.transform.SetParent(transform, false);
                // Same Default-Material trap as the marker: shards and folded legs drew magenta in the player.
                if (bitMat == null) bitMat = Kestrel.Kit.FxMaterials.Solid(new Color(0.32f, 0.31f, 0.30f), "FailureBit");
                Kestrel.Kit.FxMaterials.Apply(go.GetComponent<Renderer>(), bitMat);
                bits[i] = go.transform;
            }
        }

        void HideBits()
        {
            for (int i = 0; i < bits.Length; i++)
                if (bits[i] != null) bits[i].gameObject.SetActive(false);
        }

        void CutPlume()
        {
            if (plume == null) plume = GetComponentInChildren<PlumeController>();
            if (plume == null) return;
            double ambient = flight != null ? flight.AmbientPressure : Atmosphere.P0;
            double speed = flight != null ? flight.Speed : 0;
            plume.Apply(plan.PlumeScale, ambient, speed);
        }

        void EmitOnce()
        {
            if (emitted || plan.Burst <= 0) return;
            emitted = true;
            RaiseCinematic();
            var ps = Burst();
            if (ps == null) return;
            int n = plan.Burst;
            var emit = new ParticleSystem.EmitParams();
            emit.applyShapeToPosition = false;
            var tint = Tint(plan.Tint);
            emit.startColor = tint;
            bool blast = plan.Mode == FailureFx.BreakMode;
            emit.startSize = blast ? 3.4f : plan.Mode == FailureFx.BellMode ? 0.8f : 1.6f;
            emit.startLifetime = blast ? 0.85f : reduce ? 8f : 1.4f;
            for (int i = 0; i < n; i++)
            {
                pool.Acquire();
                float ang = i * Mathf.PI * 2f / n;
                Vector3 at = BurstPoint(ang);
                Vector3 vel = Vector3.zero;
                if (!reduce && plan.ParticleSpeed > 0f)
                {
                    var dir = new Vector3(Mathf.Cos(ang), blast ? 1.35f : 0.6f, Mathf.Sin(ang));
                    vel = dir.normalized * plan.ParticleSpeed;
                }
                emit.position = transform.TransformPoint(at);
                emit.velocity = vel;
                ps.Emit(emit, 1);
            }
        }

        // Layered explosion / fire / smoke lives in Environment/ExplosionFx; this is the only hook.
        void RaiseCinematic()
        {
            if (Kestrel.Kit.CinematicEvents.FlightSinkActive) return;   // CinematicFlightSink raises the same event from the sim hook
            bool engine = plan.Mode == FailureFx.BellMode || plan.Mode == FailureFx.SputterMode;
            Vector3 p = transform.TransformPoint(engine ? BurstPoint(0f) : new Vector3(0f, plan.JointY, 0f));
            if (engine)
                Kestrel.Kit.CinematicEvents.EngineFailure(p.x, p.y, p.z, plan.EngineIndex, failure != null && failure.kind == "engine-overpressure", reduce);
            else
                Kestrel.Kit.CinematicEvents.Failure(p.x, p.y, p.z, 1f, Mathf.Max(0.4f, cue.Radius), reduce);
        }

        Vector3 BurstPoint(float ang)
        {
            if (plan.Mode == FailureFx.BellMode || plan.Mode == FailureFx.SputterMode)
            {
                int i = plan.EngineIndex;
                if (exits != null && i >= 0 && i < exits.Length) return exits[i];
                return Vector3.zero;
            }
            float r = Mathf.Max(0.4f, cue.Radius);
            return new Vector3(Mathf.Cos(ang) * r, plan.JointY, Mathf.Sin(ang) * r);
        }

        ParticleSystem Burst()
        {
            if (burst != null) return burst;
            var go = new GameObject("FailureBurst");
            go.transform.SetParent(transform, false);
            burst = go.AddComponent<ParticleSystem>();
            burst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = burst.main;
            main.loop = false;
            main.playOnAwake = false;
            main.maxParticles = FailurePool.Capacity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            var emission = burst.emission;
            emission.enabled = false;
            var sh = burst.shape;
            sh.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            particleMat = ParticleMaterial();
            Kestrel.Kit.FxMaterials.Apply(renderer, particleMat);
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            burst.Play();
            return burst;
        }

        static Material ParticleMaterial() => Kestrel.Kit.FxMaterials.Particle(SoftParticle.Texture, "FailureBurst", true);

        static Color Tint(string name)
        {
            switch (name)
            {
                case "green": return new Color(0.45f, 0.95f, 0.35f, 0.9f);
                case "frost": return new Color(0.75f, 0.9f, 1f, 0.85f);
                case "white": return new Color(1f, 0.95f, 0.85f, 1f);
                case "dim": return new Color(0.55f, 0.45f, 0.3f, 0.7f);
                case "none": return new Color(0f, 0f, 0f, 0f);
                default: return new Color(1f, 0.5f, 0.18f, 0.9f);
            }
        }

        void ShowCard()
        {
            // A finished flight with no failure event still owes the report. Only a missing tree bails.
            if (ui == null) return;
            var old = ui.Q(ReportView.RootName);
            if (old != null && old.userData == this) old.RemoveFromHierarchy();
            else if (old != null) old.RemoveFromHierarchy();
            float ppp = DesignFraming.PixelsPerPoint(
                Screen.width > 8 ? Screen.width : 750f,
                Screen.height > 8 ? Screen.height : 1334f,
                Screen.dpi);
            float wPt = Screen.width > 8 ? Screen.width / ppp : 375f;
            float hPt = Screen.height > 8 ? Screen.height / ppp : 667f;
            var safe = Screen.safeArea;
            float top = Screen.height > 8 ? (Screen.height - safe.yMax) / ppp : 20f;
            float bottom = Screen.height > 8 ? safe.yMin / ppp : 0f;
            float left = Screen.width > 8 ? safe.xMin / ppp : 0f;
            float right = Screen.width > 8 ? (Screen.width - safe.xMax) / ppp : 0f;
            var frame = ReportLayout.Solve(wPt, hPt, top, bottom, left, right, reduce);
            float upp = ReportCardChrome.UnitsPerPoint(
                Screen.width > 8 ? Screen.width : 750f,
                Screen.height > 8 ? Screen.height : 1334f,
                Screen.dpi,
                ui.layout.width);
            var shown = failure;
            if (shown == null) shown = Kestrel.Core.Flight.BoosterLanding.ReportFailure(null, RecoveryLog.Current);
            FlightDebrief debrief = null;
            try { debrief = PostFlightSource.Publish(flight, failure); }
            catch (System.Exception e) { Debug.LogWarning("[Kestrel] post-flight report: " + e.Message); }
            var actions = PostFlightSource.Actions();
            // F2: a miss with no failure event still repairs the speed. "" opened Structure and changed nothing.
            string kind = Kestrel.Core.Designer.DesignerRepair.ReportFixKind(shown, debrief != null ? debrief.Kind : null);
            var design = ui.Q("design");
            if (design != null) design.AddToClassList("hidden");
            System.Action reveal = () =>
            {
                var sheet = ui.Q("design");
                if (sheet != null) sheet.RemoveFromClassList("hidden");
            };
            if (actions != null)
            {
                var next = actions.Next;
                var again = actions.Again;
                var missions = actions.Missions;
                var home = actions.Home;
                var designer = actions.Designer;
                System.Action leave = () =>
                {
                    ReportCardChrome.Dismiss(ui);
                    reveal();
                };
                actions.Next = () => { leave(); if (next != null) next(); };
                actions.Again = () => { leave(); if (again != null) again(); };
                actions.Missions = () => { leave(); if (missions != null) missions(); };
                actions.Home = () => { leave(); if (home != null) home(); };
                actions.Designer = () => { leave(); if (designer != null) designer(); };
                actions.Fix = () => { leave(); FixField.Apply(ui, FixField.For(kind)); };
            }
            bool failed = debrief == null || !debrief.Passed;
            try { FlightGhost.CommitLive(failed); }
            catch (System.Exception) { /* ghost is best-effort */ }
            // DECISIONS #102: a test flight's card has its own three exits.
            var test = debrief != null && debrief.TestCard != null ? TestFlightRoutes.For(ui, debrief.TestCard, actions, reveal) : null;
            Card = ReportView.Build(shown, log, frame, reduce, () => { reveal(); FixField.Apply(ui, FixField.For(kind)); }, debrief, actions, test);
            Card.userData = this;
            ReportCardChrome.Present(ui, Card, upp, top, bottom);
            string headline = test != null ? debrief.TestCard.Title
                : RewardsCard.IsPass(shown, debrief) ? "Mission complete"
                : debrief != null ? debrief.CauseTitle
                : FlightDebrief.TitleOf(shown);
            FlightVoice.Say(FlightVoice.Moment.Report, "Flight report. " + (headline ?? "").TrimEnd('.', '!') + ".");
            if (ui.layout.width <= 1f)
            {
                var sheet = ui;
                var shownCard = Card;
                EventCallback<GeometryChangedEvent> relayout = null;
                relayout = _ =>
                {
                    sheet.UnregisterCallback(relayout);
                    float live = ReportCardChrome.UnitsPerPoint(
                        Screen.width > 8 ? Screen.width : 750f,
                        Screen.height > 8 ? Screen.height : 1334f,
                        Screen.dpi,
                        sheet.layout.width);
                    ReportCardChrome.Dress(shownCard, live, top, bottom);
                    ReportCardChrome.Cover(shownCard);
                    ReportCardChrome.RetireFlight(sheet);
                    shownCard.BringToFront();
                };
                sheet.RegisterCallback(relayout);
            }
        }

        /// <summary>
        /// One telemetry sample from the skip pump (StageSkip.Advance via FlightDriver.SkipSampler): the same
        /// 0.1 s cadence and the same values Sample() records from a rendered frame, but taken from the real
        /// stepped state while the sim fast-forwards between frames. It shares Sample()'s gate (nextSample), so
        /// a frame sample and a skip sample never double-record one interval, and it keeps prevT/prevV current
        /// so the next frame sample's g-load is still a 0.1 s difference, not a whole skip. The loss channels
        /// stay the host's own (0 until the result lands, then stamped onto the newest sample): the sim's
        /// running totals are a different definition and must not mix with the frame samples in one log.
        /// </summary>
        public void SampleSkip(AscentSample s)
        {
            double t = s.T;
            if (t + 1e-4 < nextSample) return;
            nextSample = t + 0.1;
            double dt = t - prevT;
            double g = dt > 1e-3 ? (s.SpeedMps - prevV) / dt / FailureModel.G0 : 0;
            log.Push(t, s.AltM, s.SpeedMps, s.QPa, g, s.MassKg, lossG, lossD, lossS);
            prevT = t;
            prevV = s.SpeedMps;
        }

        void Sample()
        {
            if (flight.Sim == null) return;
            var events = flight.Sim.Events;
            while (events != null && seenEvents < events.Count)
            {
                var ev = events[seenEvents++];
                bool fail = ev.type == "failure";
                string kind = fail && flight.Result != null && flight.Result.failure != null ? flight.Result.failure.kind : ev.type;
                log.Mark(ev.t, kind, fail);
            }
            double t = flight.SimTime;
            if (t + 1e-4 < nextSample) return;
            nextSample = t + 0.1;
            double v = flight.Speed;
            double dt = t - prevT;
            double g = dt > 1e-3 ? (v - prevV) / dt / FailureModel.G0 : 0;
            double mass = flight.Sim.Y != null && flight.Sim.Y.Length > 4 ? flight.Sim.Y[4] : 0;
            if (flight.Result != null) StampLosses(flight.Result);
            log.Push(t, flight.Altitude, v, flight.DynPressure, g, mass, lossG, lossD, lossS);
            prevT = t;
            prevV = v;
        }

        void StampLosses(SimResult result)
        {
            if (result == null) return;
            lossG = result.lossGravity;
            lossD = result.lossDrag;
            lossS = result.lossSteering;
            log.StampLatestLosses(lossG, lossD, lossS);
        }

        void SeedIfEmpty(FailureEvent ev)
        {
            if (log.Count > 0 || ev == null) return;
            double t = ev.t > 0 ? ev.t : 1;
            for (int i = 0; i <= 8; i++)
            {
                double u = i / 8.0;
                log.Push(t * u, 1200 * u, 220 * u, cue.QPa * u, 1.2 + u, 8000 * (1 - 0.3 * u), 40 * u, 12 * u, 6 * u);
            }
            log.Mark(t, ev.kind, true);
        }

        static FailureCue FromRocket(RocketMeshBuilder.Result built)
        {
            var cue = new FailureCue();
            if (built == null) return cue;
            var joints = new List<FailureJoint>();
            if (built.interstages != null)
                for (int i = 0; i < built.interstages.Count; i++)
                {
                    var s = built.interstages[i];
                    FailureFx.AddInterstage(joints, s.Y0, s.Y1, s.R0, s.R1);
                }
            if (built.fairing.Present)
            {
                var f = built.fairing;
                FailureFx.AddFairing(joints, f.BaseY, f.Radius, f.Length, f.NoseFraction, f.Conic);
            }
            cue.Joints = joints.ToArray();
            cue.EngineCount = built.engines != null ? built.engines.Count : 0;
            if (built.tanks != null)
                for (int i = 0; i < built.tanks.Count; i++)
                    if (built.tanks[i].Stage == 0 && !built.tanks[i].StrapOn) cue.Radius = built.tanks[i].Radius;
            cue.AftY = built.stage1AftY;
            return cue;
        }

        static Vector3[] Exits(RocketMeshBuilder.Result built)
        {
            if (built == null || built.engines == null || built.engines.Count == 0) return new Vector3[0];
            var exits = new Vector3[built.engines.Count];
            for (int i = 0; i < exits.Length; i++) exits[i] = built.engines[i].Exit;
            return exits;
        }

        void OnDestroy()
        {
            if (Card != null && Card.parent != null) Card.RemoveFromHierarchy();
            DropPlates();
            if (lowerMesh != null) Destroy(lowerMesh);
            if (upperMesh != null) Destroy(upperMesh);
            if (particleMat != null) Destroy(particleMat);
            if (markerMat != null) Destroy(markerMat);
            if (bitMat != null) Destroy(bitMat);
        }
    }
}
