using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// References the 3 selectively extracted, downsampled flipbooks from
    /// Cinematic Explosions FREE (Mirza Beig, Standard Unity Asset Store EULA).
    /// Zero demo scenes, scripts, Cinemachine, or 8K maps imported.
    /// </summary>
    public sealed class DestructionVfxAssets : ScriptableObject
    {
        public Texture2D explosionFlipbook01; // 2048x1024, 16x8 (128 frames)
        public Texture2D explosionFlipbook02; // 2048x1024, 16x8 (128 frames)
        public Texture2D smokeFlipbook8x16;   // 2048x2048, 8x16 (128 frames)
    }
}
