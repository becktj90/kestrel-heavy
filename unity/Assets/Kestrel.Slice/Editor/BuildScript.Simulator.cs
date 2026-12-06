// Batch-mode entry point for the iOS *Simulator* export used only by CI (.github/workflows/ios-simulator-build.yml)
// so Revyl can run an unsigned simulator build of the shipping app on a cloud device.
//   Unity -batchmode -quit -projectPath unity -executeMethod Kestrel.Slice.Editor.BuildScript.BuildIOSSimulator
//
// This never changes the device export (BuildIOS) and never writes the SDK choice to the committed
// ProjectSettings: the Simulator SDK is applied to the in-memory PlayerSettings for this one export and the
// previous value is restored afterwards. Signing, entitlements, icons, splash, orientation and the Game Center
// strip (IosXcodePostprocess) are untouched, so the simulator app stays portrait-only with no Game Center.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Kestrel.Slice.Editor
{
    public static partial class BuildScript
    {
        /// <summary>Scripting define for the QA mission-unlock launch args; set for the simulator export only.</summary>
        public const string DebugUnlockDefine = "KH_DEBUG_UNLOCK";

        public static void BuildIOSSimulator()
        {
            string path = Arg("-customBuildPath") ?? Environment.GetEnvironmentVariable("KH_BUILD_PATH") ?? "build/iOSSimulator";
            var previousSdk = PlayerSettings.iOS.sdkVersion;
            var previousArch = PlayerSettings.iOS.simulatorSdkArchitecture;
            BuildResult result;
            try
            {
                PlayerSettings.iOS.sdkVersion = iOSSdkVersion.SimulatorSDK;
                PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64;
                SliceBootstrap.EnsureAll();
                global::Kestrel.Game.Editor.ShellSetup.EnsureAll();
                string[] scenes = BuildScenes();
                PackGuideClips();
                Directory.CreateDirectory(path);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = path,
                    target = BuildTarget.iOS,
                    options = BuildOptions.None,
                    // QA-only: compiles Kestrel.Game.Shell.DebugMissionUnlockBoot (-khStartMission / -khUnlockAll)
                    // into this simulator export only. BuildIOS (TestFlight/App Store) passes no extra defines.
                    extraScriptingDefines = new[] { DebugUnlockDefine },
                });
                result = report.summary.result;
                Debug.Log($"[Kestrel] iOS Simulator export {result} in {report.summary.totalTime} -> {path}");
            }
            finally
            {
                PlayerSettings.iOS.sdkVersion = previousSdk;
                PlayerSettings.iOS.simulatorSdkArchitecture = previousArch;
            }
            if (Application.isBatchMode) EditorApplication.Exit(result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
