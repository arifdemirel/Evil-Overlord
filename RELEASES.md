# Building and updating Evil Pet

The public source repository is [arifdemirel/Evil-Overlord](https://github.com/arifdemirel/Evil-Overlord). Nothing here pushes a branch, registers a runner automatically or publishes a release. Preview builds have no update channel and make no update requests. GitHub Actions runs only on manual dispatch from the repository’s default branch. The workflow never runs for pull requests.

## Local builds

Use a .NET 10 SDK from the project root. Windows users need the x64 .NET 10 Desktop Runtime. Existing .NET 8 installations must install the .NET 10 Desktop Runtime before upgrading the app. The packager targets Windows x64 even when run on Ubuntu. It requires no Java checkout, imagery or voice files to build the app. Choose a fresh output directory for each build.

```sh
dotnet run --project tools/Release -c Release -- test
dotnet run --project tools/Release -c Release -- preview arifdemirel/Evil-Overlord 1.0.1 artifacts/preview
```

The output contains EvilPet-Windows.zip and EvilPet-Source.zip. Extract the entire Windows ZIP to a writable directory and open quick_start.bat. The app prompts for EvilPet-Assets.zip. Either browse to the ZIP or drop it into the prompt. It can be installed offline. Cancelling initial setup exits without installing a partial pack.

For a local Git checkout using SHA-256 object IDs, the .NET 10 SDK may reject the commit hash in its Source Link task. If that happens, set the process environment variable `EnableSourceLink=false` for the local preview build only. This disables debugger source links, not package/update signing or integrity checks.

## Ubuntu runner

1. Use an unprivileged Linux x64 account dedicated to the build repository. Keep it separate from model data, SSH credentials and personal files. Install Git, curl, tar and the usual .NET dependencies. The manual draft step requires Python 3.11 or later.
2. Copy [tools/ubuntu-runner.sh](tools/ubuntu-runner.sh) to that account, then run `bash ubuntu-runner.sh`. The script verifies the pinned runner archive against GitHub's SHA-256 digest. If GitHub retires that version, refresh the version and digest from the [runner releases](https://github.com/actions/runner/releases).
3. Open the [new runner page](https://github.com/arifdemirel/Evil-Overlord/settings/actions/runners/new), select Linux x64 and enter the temporary registration token only at the server prompt. Leave the terminal open for foreground operation. For unattended operation stop it, then use GitHub's [systemd instructions](https://docs.github.com/en/actions/how-tos/manage-runners/self-hosted-runners/configure-the-application) in ~/evil-pet-runner. The runner must have the labels self-hosted, Linux, X64 and evil-pet.
4. After the project is on the default branch, open Actions → Build Evil Pet on Ubuntu → Run workflow. Choose preview to keep output in ~/evil-pet-builds on the runner. Nothing uploads in preview or signed mode. Only trusted maintainers should have write access: manual workflow runs execute code on the self-hosted runner. The workflow does not run on pull requests.

## Signed app releases

Releases can be hosted in this public repository or in a separate public download repository configured with the `EVILPET_RELEASE_REPOSITORY` variable. Users need no GitHub login. Never include user profiles, private keys, or GitHub tokens in release files.

Signed portable builds and standalone installers from 2027.1.11 onward use the same GitHub release manifest and update ZIP. Users of earlier standalone builds must install the new version once. Both layouts need a writable installation folder. A preview without an embedded repository and public key has no update channel.

Generate an RSA signing key once in a secure directory outside the project. Store a protected backup and use the same key across versions. The updater embeds its public key. Losing the private key requires distributing a new trusted installer.

```sh
umask 077
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out evilpet-release.pem
```

Store the complete private PEM as the Actions secret `EVILPET_SIGNING_KEY`. The workflow supplies it only to signed builds. To build locally, set the same environment variable privately and use `build OWNER/REPO 1.0.2 artifacts/v1.0.2` in place of the preview arguments. Signatures authenticate the update manifest with RSA-PSS and SHA-256. They do not constitute Windows Authenticode signing.

- **Signed** builds create files only on the runner. Run a Windows smoke test before distributing.
- **Draft** accepts only an already reviewed unified candidate. Place the complete release directory under ~/evil-pet-candidates/<version> on the runner and enter the SHA-256 of SHA256SUMS.txt from the Windows review. The workflow verifies the exact files, matching source and signed updater before creating an unpublished draft. It never publishes automatically. For a separate repository, configure EVILPET_DRAFT_TOKEN with access to that repository.
- The four portable build outputs are EvilPet-Windows.zip, EvilPet-Source.zip, EvilPet-update.json and EvilPet-update.zip. The manual draft step requires the complete Windows candidate. Portable installs use all seven files in the update ZIP. Standalone installs verify the same ZIP and apply only NeuroPet.App.dll and NeuroPet.Core.dll. The full installer owns the launcher, bundled .NET runtime and dependency files. Runtime, dependency set, updater or signing key changes require a new standalone installer. The app displays the running version, while Windows Installed Apps shows the installer version.
- The app checks the latest signed manifest after startup when due, then daily. Under **Tools → Updates and assets**, select **Download update** or skip that version. The download is pinned to the selected version tag. Choose **Restart and install** to confirm a restart or reopen the app later. Startup verification checks for a responsive window. An unsuccessful launch with a nonzero exit code restores the previous build. A missing UI response leaves verification pending. Close the pet and reopen it to retry.
## Rollback and recovery

With Evil Pet closed, use `quick_start.bat --rollback` for portable installs. In a standalone installation folder, run `powershell.exe -NoProfile -File .\tools\standalone_update.ps1 -Action Status` to inspect local state or use `-Action Rollback` to restore the previous app libraries. Standalone snapshots live under `.native-update` in that installation.

## Independent English asset packs

On a machine with a trusted installed English pack and the required permissions, run the following separately.

```sh
dotnet run --project tools/Release -c Release -- assets native/assets/NeuroPet artifacts/pack
```

This exports the approved data folders only. The optional `--voices` argument includes the local English recordings. Leave it off unless you have distribution rights. See [distribution notes](DISTRIBUTION.md). Check artwork, dialogue and third-party notices before sharing. Supply the ZIP separately, for instance on an independent asset release that is never marked latest on the app channel. Never attach songs or optional installed services.

Install replacements via **Updates and assets**. Close other copies before restarting. The previous content is kept under native/.asset-import/&lt;transaction&gt;/old. A restart resumes an interrupted swap. ZIP paths and file types are checked, but a user-selected ZIP is not publisher-authenticated. Only install packs from trusted sources. The installer accepts an English pack rooted at assets/NeuroPet, NeuroPet, or its contents. It rejects unrelated files and unsupported language folders.

### Standalone Windows installer

The build uses `arifdemirel/Evil-Overlord` and [the public verification key](installer/update-public-key.txt). For another channel, set `-UpdateRepository` and `-UpdatePublicKeyFile` to the matching owner/repository and base64-encoded SubjectPublicKeyInfo file. Keep the private signing key out of the installer. Run `tests/standalone_update_smoke.ps1` and `tests/native_update_smoke.ps1` on Windows to exercise both helpers.

Use the .NET 10 SDK, Python 3.11 or later and Inno Setup 6 on Windows. Put the three content archives listed in installer/content-sha256.txt in artifacts/reviewed-content. To recreate them offline, use the original v2027.1.5 base and v2027.1.9 generated voices as inputs to tools/prepare_release_assets.py with a new output directory. The script checks both input hashes. Compare its TSV with src/NeuroPet.App/curated-assets-manifest.tsv.

Run these commands from a clean checkout. Supply the release key only to the build process. The example outputs must be new directories.

```powershell
./tools/Build-Installer.ps1 -Version 2027.1.13
dotnet build tools/Release -c Release
dotnet tools/Release/bin/Release/net10.0/Release.dll build arifdemirel/Evil-Overlord 2027.1.13 artifacts/portable
python tools/assemble_candidate.py assemble 2027.1.13 artifacts/portable artifacts/candidate artifacts/reviewed-content arifdemirel/Evil-Overlord
```

Build the Windows installer and portable files from the same source. Test the actual installer and verify its installed files against the stage before approving the checksum list. Keep both source archives with the release. The base download URL is pinned to v2027.1.13. Use the local ZIP before this tag is public.

Test in an isolated Windows profile with no registered Evil Pet installation. Verify the four base characters before launch. Confirm the GitHub download in setup, then verify the optional Live Voice prompt and all ten menu choices. Restart to check that neither prompt repeats. The local executable is unsigned unless you provide `-Sign` and a configured signing certificate.

### Optional characters

First-run setup offers six extra characters immediately after the English base pack and before Live Voice. A fresh standalone installation with the base pack bundled offers them on first launch. Choose **Get from GitHub…** and confirm the download, choose a local **NeuroPet_lite.zip**, or click **Skip for now**. No background check downloads these files. Setup applies the verified characters before opening the pet. If a download fails, retry or skip to continue with the base pack.

The downloader reads the ZIP directory and selected byte ranges from the [original NeuroPet release](https://github.com/Weiwei1129/NeuroPet/releases/latest). It transfers about 6 MB for the tested release. Both paths verify 347 sprite PNGs and two English notices against [reviewed sizes and SHA-256 checksums](src/NeuroPet.App/optional-characters.tsv). The app ignores programs, audio, dialogue and other characters. If partial requests fail or upstream changes the files, try a compatible local archive. Tested with the local v2026.12.29-3 archive and the v2026.12.30-4 GitHub release.

To add the six sets later, open **Tools → Updates and assets → Six optional characters**. After importing, choose **Restart and install**. Existing versions of these sets are backed up under the native app folder in **.asset-import**. The base pack, other characters, settings, voices and songs stay in place. Installing a full replacement asset pack later can remove the optional sets. Import them again if needed.

Keep these additional characters local. Importing from upstream grants no additional redistribution rights. The standard asset export and installer exclude the six optional sets.

### Ten-character local pack

The reviewed GitHub ZIP has four characters. For a local ten-character copy, use the original four-character ZIP and the full local NeuroPet asset tree. Choose an unused output folder.

```sh
dotnet run --project tools/Release -c Release -- local-characters artifacts/curated-assets/EvilPet-Assets.zip assets/NeuroPet artifacts/ten-characters
```

This stages the base ZIP, adds sprite PNGs and accompanying notices, then imports the finished ZIP into a temporary directory for verification. It adds Broken Neuron, Evil Neuroling, Eviling Classic, Neuroling, Neuron Classic and Weuron Classic. It adds no recordings or dialogue. Keep this ZIP local because distribution terms for some of the added artwork remain unverified. The automatic download still points to the reviewed base pack. Replacing the entire image directory with the base pack removes the extra characters.

## Verification

The cross-platform tests use a simulated GitHub release and disposable signing key. Real GitHub upload and Ubuntu execution require a configured runner and a manual dispatch. For Windows integration use a full developer checkout with the local assets, build NeuroPet.sln in Release, then run `tests/setup_smoke.ps1 -Archive <path-to-EvilPet-Assets.zip>` and `tests/native_update_smoke.ps1`. The tests use isolated profiles and an independent update fixture.
