# Current project baseline — historical reports, not reproduced
As of 2026-12-30, owner reports Gemini completed IF-013 / v0.24. The final report, local source and actual build have not been inspected by this author. Do not infer acceptance. The following data are from prior project discussion and must be verified against repository/logs. If different, report actual state and reconcile.

| Area | Last known report |
|---|---|
| Repository | `/Users/mmrumii/Desktop/IronFrontier-Blueprint/`; Unity project `Game/`; verify root and path |
| Editor | Unity 6 URP, 6000.7.1f1 reported on Apple Silicon; verify ProjectVersion.txt and package lock |
| Prior accepted release | v0.20.3, main 1183a89 reported; preserve historical checkpoint |
| IF-012 | v0.22 Stage A/B reported, firing/reload tested by owner; full acceptance/merge/tag not independently confirmed |
| IF-012 tests | 229/229 (134 Edit, 95 Play); 6/6 actual 3P scenarios reported |
| IF-012 benchmark | 442.1 FPS Abrams cloned, 442.8 MPB; separate combat 613.9 FPS |
| Audio | global 28 voices; 4 MiB target; 1.766 MiB estimated cumulative prior runtime audio; verify decoded memory |
| VFX | global 500 particles; existing pool/dedupe, LOD and lifecycle cleanup |
| IF-013 | Destruction, spectator, respawn authorized; implementation finished per owner, evidence/acceptance pending |
| IF-013 assets | owner confirms explosion audio and Cinematic Explosions FREE locally supplied; file/license/compatibility not verified here |
| Windows/LAN/WAN | Windows build module/host not confirmed; local 3P is not LAN/WAN certification |

## Accepted invariants to protect
Agile C handling and controlled pushing; 60 Hz authority; frozen DTOs; MinimalDynamic HUD, dynamic dotted ring, reload independent, range consistency; overhead HP correct identity and occlusion; F5 reset; neutralized engine/exhaust stop; direct app launch; existing firing/reload and impact feedback. Prior owner concern: excessive startup volume and insufficiently convincing firing sound. Preserve function while improving quality under explicit authorization.

## Paths and closeout
Reported v0.22: `Game/Builds/macOS/v0.22/IronFrontier.app`; launcher `Launch_v0.22_Combat3P.command` (verify actual location). Reported executable SHA-256 `8ca853a04c6425c2951758242908f70015834f07d1c3d47f50fa5ad3fe0850d9`; full manifest to verify. Expected v0.24: `Game/Builds/macOS/v0.24/IronFrontier.app` and `Launch_v0.24_Combat3P.command`; do not assert existence. IF-012 report discrepancy “0 output clips” vs five runtime clips must be reconciled. Review actual IF-012 closeout and IF-013 report before IF-014; retain prior evidence, do not fabricate acceptance or overwrite builds.
