# Evil Pet — an unofficial NeuroPet remake

**Evil Pet is an unofficial, fan-made Windows remake of [NeuroPet by Weiwei1129 and its contributors](https://github.com/Weiwei1129/NeuroPet).** It adapts the original Java desktop pet into a C# application and builds on NeuroPet's features and character packs. It is not an official NeuroPet release and is not affiliated with or endorsed by the original developers, artists, or Vedal. The original project and its contributors deserve credit for the work this remake builds on. See [distribution and credits](DISTRIBUTION.md) and the original project's [licensing and credits](https://github.com/Weiwei1129/NeuroPet/blob/main/%E6%8E%88%E6%AC%8A%E8%88%87%E4%BE%86%E6%BA%90.md).

## Install on Windows

1. Install the [Microsoft .NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) if it is not already installed.
2. From the [latest release](https://github.com/arifdemirel/Evil-Overlord/releases/latest), download **EvilPet-Windows.zip**.
3. Extract the complete Windows ZIP into a writable folder, such as a folder in Documents.
4. Run **quick_start.bat**. Download the curated assets in setup, or choose an existing **EvilPet-Assets.zip** for offline setup.
5. Optionally install Live Voice for generated character speech. The CPU component is about 975 MB to download and starts when needed; you can skip it and change your voice settings later.

The curated asset pack is for noncommercial use and contains four characters, with simplified cookie and lamp artwork. It does not include audio, accessories, or every original character or photo pose. See the notices inside the pack.

For pre-generated English dialogue, optionally download **EvilPet-Generated-Voices.zip** from the release. With the characters installed, choose that ZIP under **Tools → Updates and assets**, then restart. Existing recordings take priority and personal sounds, songs and settings are preserved. The generated pack contains compressed AAC clips and includes attribution and source information; personalized and variable lines still use the selected live voice.

## Updating

For this signed portable release, open **Tools → Updates and assets** on the pet or use the tray menu. When an update is offered, choose to download it, then restart to install. Keep the extracted folder together and continue launching with **quick_start.bat**. Settings and local assets are kept. Earlier offline previews and the separate installer do not automatically move to this update channel.

**Check or download curated assets** compares installed files with the reviewed pack for the current app version, including packs installed by older releases. If they match, no download is needed. If they differ, the app asks before replacing the artwork and retains a backup. App updates supply the identity of newer reviewed curated packs.

## Building and updating Evil Pet

The public source repository is [arifdemirel/Evil-Overlord](https://github.com/arifdemirel/Evil-Overlord). This source-only repository excludes all assets, model weights and private user data. Nothing in the build scripts registers a runner or publishes a release automatically. Preview builds have no update channel and make no update requests. GitHub Actions runs only on manual dispatch from the repository’s default branch. The workflow never runs for pull requests.

## Local builds

Use a .NET 10 SDK from the project root. Windows users need the x64 .NET 10 Desktop Runtime. The packager targets Windows x64 even when run on Ubuntu. It requires no Java checkout, imagery or voice files to build the app. The separately supplied asset pack is required at runtime. The local voice server Python source is included; its installed models and recordings are not. Choose a fresh output directory for each build.

```sh
dotnet run --project tools/Release -c Release -- test
dotnet run --project tools/Release -c Release -- preview arifdemirel/Evil-Overlord 1.0.1 artifacts/preview
```

The output contains EvilPet-Windows.zip and EvilPet-Source.zip. Extract the entire Windows ZIP to a writable directory and open quick_start.bat. The app prompts for EvilPet-Assets.zip. Either browse to the ZIP or drop it into the prompt. It can be installed offline. Cancelling initial setup exits without installing a partial pack.

## Ubuntu runner

1. Use an unprivileged Linux x64 account dedicated to the build repository. Keep it separate from model data, SSH credentials and personal files. Install Git, curl, tar and the usual .NET dependencies. The optional draft step also requires GitHub CLI.
2. Copy [tools/ubuntu-runner.sh](tools/ubuntu-runner.sh) to that account, then run `bash ubuntu-runner.sh`. The script verifies the pinned runner archive against GitHub's SHA-256 digest. If GitHub retires that version, refresh the version and digest from the [runner releases](https://github.com/actions/runner/releases).
3. Open the [new runner page](https://github.com/arifdemirel/Evil-Overlord/settings/actions/runners/new), select Linux x64 and enter the temporary registration token only at the server prompt. Leave the terminal open for foreground operation. For unattended operation stop it, then use GitHub's [systemd instructions](https://docs.github.com/en/actions/how-tos/manage-runners/self-hosted-runners/configure-the-application) in ~/evil-pet-runner. The runner must have the labels self-hosted, Linux, X64 and evil-pet.
4. After the project is on the default branch, open Actions → Build Evil Pet on Ubuntu → Run workflow. Choose preview to keep output in ~/evil-pet-builds on the runner. Nothing uploads in preview or signed mode. Only trusted maintainers should have write access: manual workflow runs execute code on the self-hosted runner. The workflow does not run on pull requests.

## Signed app releases

Releases can be hosted in this public repository, or in a separate public download repository configured with the `EVILPET_RELEASE_REPOSITORY` variable. Users need no GitHub login. Never include user profiles, private keys, or GitHub tokens in release files.

Generate an RSA signing key once in a secure directory outside the project. Store a protected backup and use the same key across versions. The updater embeds its public key. Losing the private key requires distributing a new trusted installer.

```sh
umask 077
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out evilpet-release.pem
```

Store the complete private PEM as the Actions secret `EVILPET_SIGNING_KEY`. The workflow supplies it only to signed or draft builds. To build locally, set the same environment variable privately and use `build OWNER/REPO 1.0.2 artifacts/v1.0.2` in place of the preview arguments. Signatures authenticate the update manifest with RSA-PSS and SHA-256. They do not constitute Windows Authenticode signing.

- **Signed** builds create files only on the runner. Run a Windows smoke test before distributing.
- **Draft** uses the workflow token for this repository. For a separate release repository, set `EVILPET_DRAFT_TOKEN` to a fine-grained token limited to release repository contents write access. This mode sends the four reviewed app files to an unpublished GitHub draft. Review the draft, release notes and source licensing before manually publishing. Enable immutable releases in the public repository. Use stable tags like `v1.0.2`. Keep the matching source available with every app update.
- The four release files are EvilPet-Windows.zip, EvilPet-Source.zip, EvilPet-update.json and EvilPet-update.zip. No asset pack is attached by this workflow. The seven-file app update changes only native app binaries. Launcher, script, runtime and signing-key changes require the full Windows ZIP.
- The app checks the latest release’s signed manifest after startup when due, then daily. The download is pinned to its signed version tag. On a failed check the running app stays usable. The next scheduled check retries. Manual checks and automatic download preferences live in **More → Updates and assets** or the tray. A verified update is installed by Quick Start after exit. **Restart and install** requests confirmation first. A failed launch restores the previous build. If UI confirmation is missing, close the pet normally and retry or run `quick_start.bat --rollback`.

## Independent English asset packs

On a machine with a trusted installed English pack and the required permissions, run the following separately.

```sh
dotnet run --project tools/Release -c Release -- assets native/assets/NeuroPet artifacts/pack
```

This exports the approved data folders only. The optional `--voices` argument includes the local English recordings. Leave it off unless you have distribution rights. See [distribution notes](DISTRIBUTION.md). Check artwork, dialogue and third-party notices before sharing. Supply the ZIP separately, for instance on an independent asset release that is never marked latest on the app channel. Never attach songs or optional installed services.

Install replacements via **Updates and assets**. Close other copies before restarting. The previous content is kept under native/.asset-import/&lt;transaction&gt;/old. A restart resumes an interrupted swap. ZIP paths and file types are checked, but a user-selected ZIP is not publisher-authenticated. Only install packs from trusted sources. The installer accepts an English pack rooted at assets/NeuroPet, NeuroPet, or its contents. It rejects unrelated files and unsupported language folders.

## Verification

The cross-platform tests use a simulated GitHub release and disposable signing key. Real GitHub upload and Ubuntu execution require a configured runner and a manual dispatch. For Windows integration use a full developer checkout with the local assets, build NeuroPet.sln in Release, then run `tests/setup_smoke.ps1 -Archive <path-to-EvilPet-Assets.zip>` and `tests/native_update_smoke.ps1`. The tests use isolated profiles and an independent update fixture.

For an exact local voice diagnostic, enter /say I will dominate the world in model chat. Long replies are read in bounded chunks. Generated speech uses the same Windows media path as recorded voice lines.

Hands-free local chat: install Whisper, choose and remember the local Unsloth model and token once, then select Voice > Microphone mode > Whenever Evil Pet runs - auto-chat with local Unsloth. The mode is opt-in, transcribes locally, automatically sends text only to loopback Studio, and speaks the response without any chat window. Use Stop mic or lock Windows to suspend listening. No hosted fallback or screenshots.

## Optional NVIDIA GPU waveform synthesis
With the Live Voice add-on installed, run tools/Install-VoiceGpu.ps1 to install the pinned official CUDA runtime packages in an isolated local directory (requires uv, a compatible NVIDIA driver and several GB free disk space). Select Live Voice - GPU waveform (CPU fallback) in the Voice settings. The first request uses CPU while CUDA warms in the background; nearby replies use CUDA for waveform synthesis when a GPU has at least 4 GiB free VRAM and low utilization. The GPU worker exits after 25 seconds idle or on failure. Semantic generation remains CPU, and all speech remains local. Original voice weights are untouched. No GPU packages or model data are committed. Set CPU-only mode if desired.
Unsloth manual and hands-free chats request first-person natural dialogue and remove obvious third-person roleplay action tags.
