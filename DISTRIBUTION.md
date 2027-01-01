# Evil Pet for Windows

Evil Pet is an unofficial English-language C# adaptation of [NeuroPet](https://github.com/Weiwei1129/NeuroPet). It has no affiliation with or endorsement from Vedal, the artists or the original developers. The original Java engine has been ported to a native WPF desktop application, with changes to input, animation, dialogue, storage and distribution.

## Code and notices

**Modified 2027-01-01.** The reminder and hide-and-seek discovery bell follows the generated chime in NeuroPet’s `AudioOut.java`.

**Modified 2026-12-31.** Four opt-in microphone modes include the existing push-to-talk and three hands-free modes. Hands-free speech audio stays in memory and is sent only to local Whisper. The microphone setting and private drafts are not distributed.

**Modified 2026-12-31.** Chat fields send on Enter and insert a new line with Shift+Enter. The Unsloth token can be saved with explicit consent using Windows current-user encryption. A saved token is local private data, not part of the release. Installed Live Voice starts on demand and restarts after becoming idle.

**Modified 2026-12-31.** The application, test tools and release workflow now target .NET 10 LTS. Windows packages require the x64 .NET 10 Desktop Runtime; the source package includes a .NET 10 SDK selection file.

**Modified 2026-12-31.** Karaoke uses user-selected local recordings and optional catalog metadata searches. The Windows picker clears the previous selection when switching between local files and catalog results.

**Modified 2026-12-31.** The English Windows app can import Java playlist metadata, relink missing tracks to user-selected recordings, play individual queue entries and recognize more English song requests. Recordings, personal playlists and local score files are excluded from this distribution.

**Modified 2026-12-31.** The native app follows pose velocities for manual climbs, waits for the hide-and-seek opening voice, and aligns group arrivals. The karaoke picker can use a local Java recording index, open playlists and cancel requests. Recording indexes stay on the user's computer.

**Modified 2026-12-31.** The English Windows app supports requests from an explicitly connected recording folder, optional title searches and singer-aware matching. The folder reference belongs to the Windows user. The distribution excludes that reference, recordings and timing files.

**Modified 2026-12-31.** The Windows adaptation adds opt-in karaoke catalog searches, playback from user-selected recordings, cleanup of managed copies and native interpretation of finite character effects. No website recordings, lyrics or personal song files are included.

**Modified 2026-12-31.** The Windows ledge detector adapts the panel scoring and stability checks from NeuroPet’s Edges.java and Ledges.java. Scrolling uses coarse edge color averages. Temporary character effects now support timed XML sequences, facing choices and motion.

**Modified 2026-12-31.** The Windows adaptation adds configurable chat and speech services, partner requests, moving perches, transient effects, dictation keys and HQ2x sprite scaling.

[Hq2x.cs](src/NeuroPet.Core/Image/Hq2x.cs) adapts the hqx-java scaling rules from NeuroPet’s `source/engine/src/hqx` to C#. Copyright © 2003 Maxim Stepin, 2010 Cameron Zemek, 2011 Tamme Schichler and 2012 A. Eduardo García. This component is available under the [GNU Lesser General Public License version 3](notices/HQX-LGPL-3.0.txt) or later. Keep this notice, the license and the corresponding source with distributions.

**Modified 2026-12-31.** This revision adds activity presets, partner invitations, interrupted hug recovery, turtle catch poses, throw collisions, shared head ride poses and separate automatic game controls to the Windows C# adaptation. Group photo framing, studio controls, stage entrances, independent rider cues, pause and resume behavior and voice volume mixing were also updated. This build adds partner edge jumps, XML-based launch and fall movement, named local playlists and a shared persistent queue. Caption changes include editable character colors, timed backing lines and shared duet outlines. Character splits now use XML birth cues. The Windows app adds saved splits, individual clone affection, tap responses, configurable quiet periods and a shared local song index. This revision also updates live cursor summons, group spacing, landing recovery, hide-and-seek timing and window tracking, and rock-paper-scissors poses and reactions. The celebration update adds group positioning, birthday candles, countdown cues, firework motion, seasonal English dialogue and friendly multi-pet conversations. This revision adds a startup roster chooser, sprite scaling filters, moving foreground window perches, reminder and alert settings, automatic quiet rule controls, saved click-through and game mode, and changes to English group requests. Further changes include update skipping, dictation shortcuts, address preferences, saved vision models, local model resource options and controls for dialogue, diary, life, cookies, monitors and rendering.

**Modified 2026-12-30.** Evil Pet adapts NeuroPet for Windows in C#. This revision changes English caption timing and placement, dialogue playback, Tutel sound selection, desktop file reactions, head pats, cursor chases, XML movement timing, elevated poses, bedtime routines, synchronized group dances, temporary clones, photo poses and rock-paper-scissors positioning. The adapted program is distributed under the GNU GPL version 3.

The app includes code derived from NeuroPet under [GNU GPL version 3](LICENSE). The existing program notice in [src/NeuroPet.App/LICENSE.txt](src/NeuroPet.App/LICENSE.txt) permits later versions for that code. Existing third-party terms and copyright notices remain in effect. Preserve the upstream notices when redistributing modified copies. This software comes without warranty.

The source package for each signed build is EvilPet-Source.zip. Offer that matching source alongside the Windows app and update ZIP, including build scripts. Do not include credentials, user data or signing keys. Preview packages are for local testing.

## Artwork, voices and other content

See [the upstream licensing and credits](https://github.com/Weiwei1129/NeuroPet/blob/main/%E6%8E%88%E6%AC%8A%E8%88%87%E4%BE%86%E6%BA%90.md). Paccha and Moneka created the primary sprites. Their sprites and derivative artwork are licensed under [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). APG is credited for the Neurolings. ChaosFerret's interface illustration is [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). Original illustrations were cropped and scaled upstream. The English pack selects the Windows art and English dialogue from the supplied collection. Retain the pack's individual notices and check each component's redistribution terms before sharing.

App updates exclude artwork, voice packs, songs and optional services. The separate asset exporter excludes songs, scripts and installed models. English recordings require an explicit local packaging option and a separate rights review. Neither a free download nor a separate ZIP grants permission to redistribute third-party material.
