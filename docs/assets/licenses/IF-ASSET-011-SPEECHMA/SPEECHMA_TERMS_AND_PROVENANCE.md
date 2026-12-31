# IF-ASSET-011 — Speechma License Evidence & Provenance Record (English Crew Voices)

- **Audit / capture date:** 2026-12-31
- **Source archive:** `IronFrontier-Assets/Audio/crew_voice.zip` (owner-supplied; SHA-256 `c5cbca9b34dd40d0fe4f62ca0f76cc3039e18b8b67bb790ad81a0380aa7ef415`)
- **Published license URLs inspected:**
  - `https://speechma.com/terms` (fetched 2026-12-31; HTML SHA-256 `11319b7826afcfcc6ce3dd2a4a3eeaacf200d7e8113cba9e15be8b76426d2330`; document states **"Last updated: December 29, 2026"**)
  - `https://speechma.com/voice-design` (fetched 2026-12-31; HTML SHA-256 `f283eae99eac5f90e53d025bc2c6e897d5894eb8759c5715f0d26e8a67cf6a1e`)

## Key Excerpts from Speechma Terms of Service (Section 7 — Outputs and your license to use them)
- *"Subject to your compliance with these Terms, the Acceptable Use Policy and the rights of third parties, Speechma grants you a worldwide, non-exclusive, perpetual, royalty-free license to use, copy, edit, publish, distribute, and monetize your Outputs for any lawful personal or commercial purpose..."*
- *"Speechma does not claim ownership of your Outputs. To the extent any rights in an Output belong to Speechma, we assign or license them to you as described above."*
- *"AI systems may produce the same or similar Outputs for different users, especially from similar prompts. Your license does not give you exclusive rights in Outputs generated for other people."*
- *"Tools that reproduce or transform a voice, including Voice Cloning, Voice Changer and AI Voice Cover, carry special responsibilities. You may use them only with a voice that is your own, or a voice whose owner has given explicit consent."*

## Voice Generation Provenance & Constraints
- The 16 English WAV files (`48 kHz`, mono, `16-bit` PCM) were supplied by the product owner as Speechma-generated outputs (no unauthorized voice cloning attested; no copyrighted third-party reference audio copied; no runtime TTS or cloud dependency).
- Note: Full original WAVs remain isolated in gitignored `IronFrontier-Assets/Audio/CrewVoiceOriginal/en/`.
- Reproducible Hybrid Intercom derivatives prepared via `scripts/audio_prep/prepare_if014_cp5_crew_voices.py` are stored in `IronFrontier-Assets/Audio/CrewVoicePrepared/en/` and copied into `Game/Assets/IronFrontier/Audio/CrewVoice/en/`.
- Full per-file SHA-256 source and derivative hashes, durations, peaks, RMS, clipping counts, and silence trim measurements are recorded in `IronFrontier-Assets/Audio/CrewVoicePrepared/en/crew_en_manifest.json` and summarized in `docs/releases/IF-014-CP5-CREW-VOICE-REPORT.md`.
- **Owner confirmation retained:** Do not substitute or clone any real person's voice without explicit written consent. Commercial-use disclosure requirements of distribution platforms (e.g., AI-generated audio disclosure on storefronts if applicable) remain tracked for PC release review (`v1.0`).

