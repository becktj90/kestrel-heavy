# Graphics keywords

The visual pass works through these one at a time. Each gets a before/after screenshot pair and a frame-time note on a
mid-range device. If one costs more than about 10% frame time or fights the portrait layout, it stops there and is reported.

"Mid-range device" means the Medium tier in `data/quality.json` (no HDR, MSAA 2).

| # | Keyword | State |
|---|---|---|
| 1 | ACES tone mapping | Built for the HDR tiers (High, Ultra). Off on Medium and Low, so no post pass runs there. High's cost still needs a device reading. |
| 2 | HDR bloom | |
| 3 | GPU particles | |
| 4 | Volumetric fog | |
| 5 | Atmospheric scattering | |
| 6 | Cinematic chase camera | |
| 7 | Greebling | |
| 8 | Per-object motion blur | |
| 9 | Planar reflections | |
| 10 | Subsurface scattering, displacement mapping, anisotropic reflections, Voronoi fracture, HDRI skybox, GPU instancing | |
