# IF-013 VFX Package Evaluation — Cinematic Explosions FREE (Mirza Beig)

- **Source:** https://assetstore.unity.com/packages/vfx/particles/fire-explosions/cinematic-explosions-free-257086
- **Publisher:** Mirza Beig
- **License:** Standard Unity Asset Store EULA (commercial game use permitted inside compiled builds; raw source package must remain gitignored and not redistributed).
- **Archive:** `IronFrontier-Assets/VFX/Original/Cinematic Explosions FREE.unitypackage` (`156,025,815 B`, SHA-256 `2d1757133cb0c1d3ecf87242be7e1873262678f4b71bd8d435ddcc5bd8a355d9`).
- **Unity 6 URP Inspection Findings (`71` total archive entries):**
  - Package's embedded `Packages/manifest.json` requests `com.unity.cinemachine 2.9.7` (**excluded** — demo camera shake only; zero extra packages added).
  - `Explosion FREE 1..4.mat` already target **URP `Particles/Unlit`** (`guid: 0406db5a14f94604a8c57ccfbc9f3b46`).
  - `Explosion 1..3.mat` and `Smoke.mat` target Shader Graph (`b7839dad95683814aa64166edc107ae2`) with `8192×8192` normal/smoke/emissive maps (`6–13 MiB` PNG each; excessive GPU RAM for desktop/mobile!).
  - **Raw textures are huge:** `Explosion FREE 1..4.png` are `8192×4096` (`16.9–20.3 MiB` PNG each, **`128 MiB` uncompressed RGBA8 GPU each!**). `Smoke1_Render All_8x16.png` is `4096×4096` (`2.22 MiB` PNG, `64 MiB` uncompressed RGBA8).
  - **Flipbook Grids Verified from Package Prefabs:**
    - `Explosion FREE 1/2.png` (`_Explosion (BASE).prefab`): **`16 × 8` (`128` frames)**.
    - `Smoke1_Render All_8x16.png` (`Smoke 1.prefab`): **`8 × 16` (`128` frames)**.
- **Selective Integration Decision (Zero Package Bloat):**
  - Imported **ONLY 3 deterministically downsampled textures** into `Game/Assets/IronFrontier/VFX/Destruction/` with Unity mipmaps + BC7/DXT5 compression (~**`8.0 MiB` estimated total GPU texture RAM**, down from `> 600 MiB` raw!):
    1. `destruction_explosion_01.png` (`2048×1024`, `16×8` flipbook, `1.29 MiB` PNG).
    2. `destruction_explosion_02.png` (`2048×1024`, `16×8` flipbook, `1.28 MiB` PNG).
    3. `destruction_smoke_8x16.png` (`2048×2048`, `8×16` flipbook, `1.14 MiB` PNG).
  - **Excluded:** Demo scenes, `Packages/manifest.json` (`Cinemachine`), demo scripts (`CustomImpulse.cs`, `DemoController.cs`, `FPSDisplay.cs`, `FPSTest.cs`), `8K` normal/scattering maps, `Explosion FREE 3/4`, animations, and button prefabs.
  - **Runtime Materials:** Driven via native URP `Particles/Unlit` transparent/additive materials created safely with full blend/keyword setup (zero magenta shaders, zero opaque square particles, mobile-friendly).
