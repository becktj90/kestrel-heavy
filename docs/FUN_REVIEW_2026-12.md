# Kestrel Heavy fun review (2026-12-03)

Trevor asked (Dec 3): "Do a full review and make the game more fun and exciting with more interactive gameplay."

**How this was done.** Main at `3164838` (#557). The loop was traced through the Unity code and flown headless with the Core sim:
the six landing missions' campaign winners went through `BoosterLanding` at 60 fps, the way `RecoveryShow` steps it, hands-off,
"coached" and Engineer-manual. Nothing here was played on a device or with touch and sound. The Nov 3 review
(`docs/playtest/fun-review-2026-11-03/TOP10.md`) is the baseline; most of its P0s have landed since (KH-5 retune, one-shot accept,
coast warp, Skip to next stage, the pass card, the player-flown landing burn).

## The loop today

| Step | What the player does | Notes |
|---|---|---|
| First run | Home pad, Thrum's welcome, LAUNCH (KH-1 hop) | Fast: two taps to liftoff. |
| Design | Starter screen (Simple), Hangar, Test Flight | Honest Ready, Why cards, X-ray. Builder/Engineer tiers still behind flags. |
| Countdown and liftoff | Watch, or skip the count | LIFTOFF banner and pad rumble for 1.75 s. The clamp-release tap is unfinished (draft #558). |
| Ascent (1–10 min of sim, warped ×4/×10) | Up to two calls (pitch confirm, engine-out) and Skip | Engineer has the pitch nudge row. |
| Booster landing (6 of 20 missions) | Hold to burn, tilt left/right | Autopilot flies boostback, entry and descent; the player has the final burn. |
| Results | Pass card, stars, medal, Kc, personal bests, Next / Retry | One-tap relaunch. |
| Progression | KH-1 to KH-20 in order, Daily, Test Flight | Economy 2 budget gate. |

## What's fun

- **Building and seeing it fly.** The Starter-to-pad path is quick and the pad, plume and staging pictures are good.
- **The landing.** It's the one part of a flight where the player has the controls, the moving deck reads well, and there's a slow-motion touchdown.
- **Honest numbers.** Gap-to-goal, Why cards and the live spare make a miss feel fixable rather than random.
- **The loop is short now.** Coast warp, Skip to next stage and one-tap relaunch make a retry cheap.

## Where it drags or confuses

1. **The landing burn's last stretch is a slow hover.** Below 40 m the autopilot tracks 0.8 m/s. In the headless runs the burn took 25–50 s,
   with 20–45 s of that being the descent from 20–37 m (m19: 50 s from burn start to touchdown). It's safe, but long.
2. **Engineer's manual burn is nearly unflyable.** The burn is all-or-nothing (hold to burn = full throttle). A near-empty booster has a
   thrust-to-weight of about 11, so every 0.1 s tap takes off about 11 m/s. A bot that burned exactly when needed still bounced, hovered
   at 6 m and either ran dry or hit at 2–3 m/s (leg limit 2 m/s). The unmerged `feat/arcade-haven-landing` throttle slider (capped at
   T/W 3.5) is the fix for this, and it's still waiting on Trevor's call (HANDOFF §7 Q1).
3. **The "player-flown ×2" landing bonus is earned by one tap.** `PlayerFlown` is set by any input during the burn, and Assisted with no
   input already lands Perfect (0.8 m/s). One tilt tap doubles the landing bonus without any skill.
4. **Long missions are still long.** Even warped, a transfer or escape mission's climb is minutes of watching between beats.
5. **Same rhythm on every mission.** 20 missions, 4 profiles, the same two calls. Mission variety (TOP10 #10) is still the biggest open item.

## Where the player is passive

- **Ascent: nearly all of it.** No input, auto-assist and decline-all fly the same flight (DECISIONS #76, #89). That's correct for honesty,
  but it means the ascent is a show. The only skill levers are the Engineer nudge (bounded, gated at 100 m/s) and the random engine-out call.
- **Liftoff:** watch the count, watch the clamps. The draft #558 clamp-release tap is the planned fix.
- **Landing, Assisted:** hands-off lands Perfect every time (6/6 at 0.8 m/s). Before this review there was nothing to aim for.
  But the autopilot flies to the deck's *charted centre* and ignores the swell, so it touches down 0–8 m off the moving deck
  (hands-off: m6 3.7 m, m7 7.7 m, m13 5.1 m, m19 2.4 m, m10 0.1 m, m15 0.5 m). That gap is a real, gentle skill target.

## Ideas ranked by impact versus effort

Impact is fun for both kids and engineers; effort is for this codebase. Built in this pass: 1 and 2.

| # | Idea | Impact | Effort | Notes |
|---|---|---|---|---|
| 1 | **Bullseye landing: live coach + touchdown score** | High | Low | **Built** (#563). The coach on the burn panel says which way the swell has carried the deck (TILT ◀ / TILT ▶ / ON TARGET · HOLD), a tip in the first 2 s, and BURN NOW / EASE OFF for Engineer. The touchdown gets a 0–100 score (accuracy against the moving deck 50, softness 30, upright 20) and moments: BULLSEYE (≤ 2 m), FEATHER TOUCH (≤ 1 m/s), CLUTCH (last 10% of burn fuel), BY HAND. Grades, medals and the mission score don't change. Headless: hands-off bullseyes 2 of 6, following the coach with a 0.3 s reaction delay bullseyes 5 of 6 (m13's burn is ~3 s, too short to steer). |
| 2 | **Flight moments: Mach 1, max-Q margin, the Kármán line** | Medium | Low | **Built** (#564). Each takes the webcast banner once, like LIFTOFF. Max-Q reads the measured peak against the airframe's structural limit and says CLOSE CALL! at 85%+, so a marginal design gets a real near-miss moment. One true fact per line (Yeager's Bell X-1, 1947; the Kármán line). Presentation only. |
| 3 | **Finish the clamp-release tap (draft #558)** | High | Medium | A thrust gauge climbs into green; release in green earns timing credit, early waits on the pad, late auto-releases. Auto-release at the green time reproduces today's flight. 31 files of WIP, compile state unknown, and its haptics plugin needs Trevor's check for any Xcode change. |
| 4 | **Throttle-limited manual landing for Engineer** | High (engineers) | Medium | **Approved by Trevor 12-03, being built** (follow-up PR `feat/manual-landing-throttle`). The autopilot brakes the hoverslam, then hands Engineer a throttle range of T/W 0.8 (released, engine at its floor) to 2.0 (held), easing to 1.2 at the deck. The attitude stays the autopilot's, with the player's tilt as a bias. Headless: a coach-follower 0.3 s late lands every mission, 4 of 5 hand-flown landings Good or better; idle after the hand-over still crashes. |
| 5 | **Gate the ×2 player-flown bonus on skill** | Medium | Low | **Approved by Trevor 12-03, being built** (same follow-up PR). The bonus needs ≥ 30% and ≥ 2 s of the burn hand-flown (a step counts within 1 s of input) and a touchdown score ≥ 70. One tap no longer earns it; the multiplier itself is unchanged. |
| 6 | **Landing Practice from the results card** | High | Medium-high | "Fly the landing again" replays only the burn from the same hand-over (the sim is deterministic from `BoosterLanding`'s body state). It writes nothing, like Test Flight. Turns the one skill segment into a 30-second loop. Needs a route and a scene path. |
| 7 | **Landing best + bullseye streak on the career record** | Medium | Medium | Show the best landing score per mission on the pass card (the landing-offset PB already exists) and a run of bullseyes across flights. Needs a save field and migration. |
| 8 | **Quicker final descent** | Medium | Medium | Track 2–3 m/s down to ~5 m before the 0.8 m/s settle, so the burn takes ~10 s, not 25–50 s. A guidance change; Physics reviews the landing goldens. |
| 9 | **One twist per mission** (wind shear, crew abort, hot engine) | High | High | TOP10 #10. The real cure for "every mission feels the same". |
| 10 | **Photo moment** | Low-medium | Medium | A one-tap still at touchdown or orbit through the share sheet (DECISIONS #9 allows it, no Photos permission). |

## Not changed, on purpose

- Physics formulas, the sim, grades (`RecoveryScore`, `data/landing.json`), medals, stars and the mission score are untouched by both PRs.
- No Game Center, ads, analytics, accounts, IAP or SDKs. No new assets. Portrait-only. No signing, Xcode or App Store Connect changes.
- The build/editor panel files (being reworked in #562) are untouched. The moments PR adds six lines to `SliceApp.RefreshWebcast`, which #562 also edits elsewhere in the file.
