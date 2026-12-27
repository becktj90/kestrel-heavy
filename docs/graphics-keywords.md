# Graphics keywords

The visual pass works through these one at a time. Each gets a before/after screenshot pair and a frame-time note on a
mid-range device. If one costs more than about 10% frame time or fights the portrait layout, it stops there and is reported.

The frame-time note is taken on the lowest tier in `data/quality.json` where the keyword runs, on a real phone, with the
keyword on and off. A tier that skips a keyword proves nothing about its cost. CI renders in software, so its times do not count.

| # | Keyword | State |
|---|---|---|
| 1 | ACES tone mapping | Built for the HDR tiers (High, Ultra), in flight only: the hangar shares the camera and keeps its own colours. Cost: High on a real phone, not measured yet. Medium and Low run no post pass. |
| 2 | HDR bloom | Built for the HDR tiers, in flight only (`bloom` in `data/quality.json` switches it off per tier). URP's bloom at quarter size. The cutoff sits above the brightest sky, so only the plume core, staging flash, sun and pad lamps glow. Cost: High on a real phone, not measured yet. |
| 3 | GPU particles | Built. Launch smoke (Medium 160, High 320, Ultra 600) and a staging gas puff (24, 48, 72) move in the vertex shader, one draw call each. The launch smoke replaces the CPU ground cloud one for one; Low keeps that cloud. Plume, breakup sparks and debris keep their existing capped systems. Cost: Medium and High on a real phone, not measured yet. |
| 4 | Volumetric fog | Built for High and Ultra (`fog` in `data/quality.json`), in flight only. A 55 m haze layer on the ground: thicker with distance and low sun, thinning with simulated altitude, not drawn above 12 km. Timeline labels got dark chips and read at 4.5:1 or better on any sky. Cost: High on a real phone, not measured yet. |
| 5 | Atmospheric scattering | Built for High and Ultra (`scatter` in `data/quality.json`), in flight only. The sky is worked out per pixel from the air above the rocket and the sun's direction: blue at noon, orange toward a low sun, a bright limb at the real horizon when high, black at 100 km. Sunlight and haze take the same colours. Cost: High on a real phone, not measured yet. |
| 6 | Cinematic chase camera | Built for every tier. In the Auto view the chase swings low and close at liftoff, max-Q and staging, and wide at 100 km, then settles back within 7 seconds. Dragging, another view or Reduce Motion stops it. No drawing cost of its own. |
| 7 | Greebling | Built for Medium and up. Tanks get conduits, panel seams, hatches, vents and fasteners; the pad deck gets railings, cabinets and cable trays. All instanced boxes, slightly larger than life so they show on a phone. Example rocket: 2 draws, 1,956 triangles at chase distance; pad: 3 draws, under 1,500. Cost on a real phone not measured yet. |
| 8 | Per-object motion blur | Built, High only, off under reduce motion. Dropped stages, fairing halves and up to 24 explosion fragments get 8 soft copies along the path they took; sparks stretch into streaks. No full-screen pass. Cost: one 512-triangle draw per stage or fairing half, one 96-triangle draw per fragment, only while they fly fast. Cost on a real phone not measured yet. |
| 9 | Planar reflections | |
| 10 | Subsurface scattering, displacement mapping, anisotropic reflections, Voronoi fracture, HDRI skybox, GPU instancing | |
