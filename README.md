# Evil Pet — an unofficial NeuroPet remake

**Evil Pet is an unofficial, fan-made Windows remake of [NeuroPet by Weiwei1129 and its contributors](https://github.com/Weiwei1129/NeuroPet).** It adapts the original Java desktop pet into a C# application and builds on NeuroPet's features and character packs. It is not an official NeuroPet release and is not affiliated with or endorsed by the original developers, artists, or Vedal. The original project and its contributors deserve credit for the work this remake builds on. See [distribution and credits](DISTRIBUTION.md) and the original project's [licensing and credits](https://github.com/Weiwei1129/NeuroPet/blob/main/%E6%8E%88%E6%AC%8A%E8%88%87%E4%BE%86%E6%BA%90.md).

## Install on Windows x64

Choose one edition from the [latest release](https://github.com/arifdemirel/Evil-Overlord/releases/latest). Both have English menus and dialogue. The Windows executables have no publisher certificate. Compare the download against SHA256SUMS.txt.

- **Standalone** — Run EvilPet-Setup-2027.1.13-win-x64.exe. It includes the .NET runtime, four characters and generated English dialogue.
- **Portable** — Install the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Extract all of EvilPet-Windows.zip to a writable folder and run quick_start.bat. Confirm the base download or choose EvilPet-Assets.zip. Import EvilPet-Generated-Voices.zip through **Tools → Updates and assets** for the same generated dialogue, then restart.

Setup offers six additional characters from the upstream GitHub release or an original NeuroPet ZIP. You can skip them. Live Voice is a separate optional download. No songs are included. Artwork is for noncommercial use. Keep the supplied notices and both source archives with distributions.

## Updates

Both editions check for signed app updates daily. Use **Tools → Updates and assets** to check now, disable checks, download a selected version or skip it. Confirm installation on restart. Asset and voice packs are managed separately. Older standalone builds without this updater need a one-time installer upgrade.

See the [build and update guide](RELEASES.md) for source builds, verification, rollback and the manual GitHub Actions workflow.

## Optional NVIDIA GPU waveform synthesis
With the Live Voice add-on installed, run tools/Install-VoiceGpu.ps1 to install the pinned official CUDA runtime packages in an isolated local directory (requires uv, a compatible NVIDIA driver and several GB free disk space). Select Live Voice - GPU waveform (CPU fallback) in the Voice settings. The first request uses CPU while CUDA warms in the background; nearby replies use CUDA for waveform synthesis when a GPU has at least 4 GiB free VRAM and low utilization. The GPU worker exits after 25 seconds idle or on failure. Semantic generation remains CPU, and all speech remains local. Original voice weights are untouched. No GPU packages or model data are committed. Set CPU-only mode if desired.
Unsloth manual and hands-free chats request first-person natural dialogue and remove obvious third-person roleplay action tags.
