# Kestrel Heavy

Rocket launch game. **The shipping app is the Unity 2.0.0 build** (`unity/`, DECISIONS #1, #30). 1.0.1 was never released (archived on `release/1.0.1`). The app ships as a standalone iOS app (`com.beckify.kestrelheavy`, team 9TR6R5LV8M) and plays on the web at beckify.com/games/kestrel-heavy.

Split out of [becktj90/beckify](https://github.com/becktj90/beckify) with history preserved.

## Layout

- `unity/` – the Unity 6.3 game. **Ships as 2.0.0** (builds from 100).
- `web/` – the Phaser 4 build. **Web demo only** (beckify.com), not the App Store app.
- 1.0.1 (7) in `ios/KestrelHeavy.xcodeproj` was never released; it is the legacy Phaser/WKWebView wrapper.
- `ios/` – standalone Xcode project `KestrelHeavy.xcodeproj` (scheme `KestrelHeavy`). The `Pack Kestrel Heavy game` build phase runs `ios/scripts/pack_kestrelheavy_game.py`, which copies `web/` into `ios/KestrelHeavy/Game` with iOS/offline patches.
- `tests/` – Node tests (`npm test`).
- `docs/` – App Store listing notes.

## Common tasks

```sh
npm test                 # node game-logic tests
dotnet test unity/dotnet/Kestrel.Core.Tests/Kestrel.Core.Tests.csproj
npm run pack:ios         # refresh the legacy Phaser pack in ios/KestrelHeavy/Game
```

The store build is the Unity project in `unity/` (portrait only, version 2.0.0, `com.beckify.kestrelheavy`). Unity CI is `.github/workflows/unity.yml` (EditMode, PlayMode, iOS export compile-check). Core tests without the Editor are `.github/workflows/core-dotnet.yml`.

### QA launch args: start at a later mission

For QA on fresh installs (e.g. Revyl cloud simulators), `-khStartMission KH-17` (also `-khStartMission=KH-17`, `kh-17`, `17` or `m17`) clears KH-1..KH-16 at launch as free passes, so the bank, part unlocks and credits match a played career, and opens KH-17. `-khUnlockAll` opens KH-20. On iOS the player does not see launch arguments, so the same jump is also read from the environment: `KH_START_MISSION=KH-17` or `KH_UNLOCK_ALL=1` (e.g. `revyl device start --launch-env KH_START_MISSION=KH-17`). It never lowers progress (a career already at or past the target is left alone) and logs one `[Kestrel] debug unlock: ...` line. The hook (`Kestrel.Game/Shell/DebugMissionUnlockBoot.cs`) only exists in the editor, development builds and the iOS Simulator export (`BuildScript.BuildIOSSimulator` adds `KH_DEBUG_UNLOCK` for that build only). The App Store/TestFlight export (`BuildIOS`) does not contain it.

## Releasing to beckify.com

beckify vendors `web/` at a git tag. Tag a release here (`git tag web-vN && git push --tags`), then in beckify run
`node artifacts/beckify/scripts/sync-kestrel-heavy.mjs web-vN` and open a PR.
