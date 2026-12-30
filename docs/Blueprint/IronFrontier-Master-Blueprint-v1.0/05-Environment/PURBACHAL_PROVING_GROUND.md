# Purbachal Proving Ground — proposed IF-014 test scene
Purpose: permanent realistic presentation sandbox alongside unchanged engineering arena. Fictionalized original environment inspired by Purbachal, not a geographic replica or production battle map. Initial proposed extent ~500 x 500 m; adjust if existing gameplay range, camera or performance requires it, with approval. Keep real-world-sensitive locations out. Scope is quality laboratory, not a city-building project.

## Zones and fixtures
| Zone | Content | Verification purpose |
|---|---|---|
| PG-A | Asphalt road and generic intersection | Flat motion, braking, camera and track response |
| PG-B | Gentle slopes, undulations, mixed terrain | Hull/suspension movement, ground alignment, camera stability |
| PG-C | Dirt, grass, sparse tropical vegetation | Surface material and movement FX, rendering and sound |
| PG-D | Generic unfinished concrete buildings and walls | Obstacle-aware camera, generic surface effects, local scale |
| PG-E | Open practice area with existing fictional fixtures | Firing, targeting, audio/AV and lifecycle presentation |
| PG-F | Representative lighting and simple local signage | Material/shadow/atmosphere and readability review |

Create original topology; no actual map import. Use existing assets, primitive/procedural construction and approved free textures; only request new assets with identified gaps. Use consistent daylight reference preset initially, one alternate lighting preset if low effort. No full weather simulation, extensive interiors, civilians or production map content. Keep visually polished representative route; unfinished non-hero areas clearly scoped, not passed as commercial map quality.

## Test route
Deterministic starting pose and seed, flat drive/turn/brake, slope transition, mixed surface, generic wall camera obstruction, zoom/mode transitions, practice-event sequence, reset. Capture side view and player view; measure ground alignment, pose changes, camera invalid states and event correlation. Record render settings and route checkpoints. Exercise 10 vehicle stress separately; do not degrade controlled benchmark. Preserve original no-argument launch and existing F5 behavior unless explicit approval; add approved scene selection/launcher. Document test fixture names and expected tolerances after local baseline.

## Exit
Native route works with no P0/P1, no obvious placeholder material in reviewed route, readable Bangla/English signs if supplied, local identity accepted, stable performance target from performance standards, existing sandbox unchanged, scene assets registered. Owner can judge weight, camera, sound and effects in context. Do not market it as production map. Defer expanded local props to v0.45–0.50.
