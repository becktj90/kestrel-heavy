// DIAGNOSTIC ONLY, never merged: holds the flight at a few moments, switches each effect off in turn and writes the GPU time
// to Documents/gpu-cost.csv on the phone.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Kestrel.Kit;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kestrel.Slice
{
    public sealed class GpuCostProbe : MonoBehaviour
    {
        static readonly double[] Moments = { 6, 11, 20, 80, 122 };
        const float Settle = 0.6f, Sample = 1.2f;
        string _label = "GPU cost test: launch KH-7";
        string _path;
        float _scale = -1f;
        GUIStyle _style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("KH_GpuCostProbe") { hideFlags = HideFlags.DontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<GpuCostProbe>();
        }

        static void Smoke(bool on)
        {
            foreach (var s in FindObjectsByType<GpuSmoke>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (s.TryGetComponent<MeshRenderer>(out var r)) r.forceRenderingOff = !on;
        }

        static void Greebles(bool on) { Kestrel.Vehicle.GreebleCluster.Enabled = on; Kestrel.Pad.PadDetailRenderer.Greebles = on; }

        // By name: this assembly does not reference URP.
        static System.Reflection.PropertyInfo ScaleProperty() =>
            QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline.GetType().GetProperty("renderScale") : null;
        static float RenderScale() => ScaleProperty()?.GetValue(QualitySettings.renderPipeline) is float f ? f : 0f;

        void Scale(bool full)
        {
            if (_scale < 0f) _scale = RenderScale();
            if (_scale > 0f) ScaleProperty()?.SetValue(QualitySettings.renderPipeline, full ? _scale : _scale * 0.8f);
        }

        static void All(bool on)
        {
            FilmicLook.Set(on); FilmicLook.BloomTier = on; FilmicLook.FogTier = on; FilmicLook.ScatterTier = on;
            Greebles(on); Smoke(on); Kestrel.Game.Environment.MotionSmear.Enabled = on;
        }

        IEnumerator Start()
        {
            _path = Path.Combine(Application.persistentDataPath, "gpu-cost.csv");
            File.WriteAllText(_path, "simT,altKm,config,gpuMedianMs,gpuP90Ms,cpuMedianMs,frames,zeroGpu,tier,scale\n");
            // Each effect off by itself, with the full picture measured again between them so drift shows.
            var off = new (string Name, Action<bool> Set)[]
            {
                ("no-tonemap-no-bloom", on => FilmicLook.Set(on)),
                ("no-bloom", on => FilmicLook.BloomTier = on),
                ("no-fog", on => FilmicLook.FogTier = on),
                ("no-scatter", on => FilmicLook.ScatterTier = on),
                ("no-smoke", Smoke),
                ("no-greebles", Greebles),
                ("no-smear", on => Kestrel.Game.Environment.MotionSmear.Enabled = on),
                ("scale-0.8", Scale),
                ("everything-off", All),
            };
            FlightDriver driver = null;
            int next = 0;
            while (next < Moments.Length)
            {
                if (driver == null) driver = FindAnyObjectByType<FlightDriver>();
                if (driver == null || !driver.Running || driver.SimTime < Moments[next]) { yield return null; continue; }
                next++;
                driver.Hold(true);
                yield return Measure(driver, "all-on");
                for (int i = 0; i < off.Length; i++)
                {
                    off[i].Set(false);
                    yield return Measure(driver, off[i].Name);
                    off[i].Set(true);
                    if (i % 3 == 2) yield return Measure(driver, "all-on");
                }
                _label = "carry on flying";
                driver.Hold(false);
            }
            _label = "DONE - all measured";
        }

        IEnumerator Measure(FlightDriver driver, string name)
        {
            _label = "T+" + driver.SimTime.ToString("0", CultureInfo.InvariantCulture) + "  " + name + "  (do not touch)";
            yield return new WaitForSecondsRealtime(Settle);
            var gpu = new List<double>(); var cpu = new List<double>();
            var one = new FrameTiming[1];
            int zero = 0;
            for (float end = Time.realtimeSinceStartup + Sample; Time.realtimeSinceStartup < end;)
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, one) > 0)
                {
                    if (one[0].gpuFrameTime > 0) gpu.Add(one[0].gpuFrameTime); else zero++;
                    cpu.Add(one[0].cpuFrameTime);
                }
                yield return null;
            }
            float scale = RenderScale();
            File.AppendAllText(_path, string.Format(CultureInfo.InvariantCulture, "{0:0.0},{1:0.0},{2},{3:0.00},{4:0.00},{5:0.00},{6},{7},{8},{9:0.00}\n",
                driver.SimTime, driver.Sim != null ? driver.Sim.Altitude / 1000 : -1, name, At(gpu, .5), At(gpu, .9), At(cpu, .5), gpu.Count, zero, QualitySettings.GetQualityLevel(), scale));
        }

        static double At(List<double> v, double q)
        {
            if (v.Count == 0) return 0;
            v.Sort();
            return v[Mathf.Min(v.Count - 1, (int)(v.Count * q))];
        }

        void OnGUI()
        {
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { fontSize = Screen.width / 26, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(Screen.width * .05f, Screen.height * .30f, Screen.width * .9f, Screen.height * .045f), _label, _style);
        }
    }
}
