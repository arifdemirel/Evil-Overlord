"""Assemble locally on Windows or review the identical files offline on the Linux runner."""
import hashlib
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SUMS = 'SHA256SUMS.txt'
TOOL = ROOT / 'tools/Release/bin/Release/net10.0/Release.dll'
CONTENT = {n: h for h, n in (s.split() for s in (ROOT / 'installer/content-sha256.txt').read_text().splitlines())}
APP = ['EvilPet-Windows.zip', 'EvilPet-Source.zip', 'EvilPet-update.json', 'EvilPet-update.zip']


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


def run(*args):
    subprocess.run(['dotnet', TOOL, *args], check=True, cwd=ROOT)


def main(mode, version, source, destination, extra, repo):
    require(mode in ('assemble', 'review') and re.fullmatch(r'\d+\.\d+\.\d+', version), 'Invalid operation or version')
    source, destination = Path(source).resolve(), Path(destination).resolve()
    require(not destination.exists(), 'Choose a new candidate directory')
    installer = f'EvilPet-Setup-{version}-win-x64.exe'
    names = sorted([*APP, *CONTENT, installer])
    with tempfile.TemporaryDirectory(dir=destination.parent) as tmp:
        out = Path(tmp) / 'files'
        out.mkdir()
        for name in names:
            parent = source
            if mode == 'assemble':
                if name in CONTENT:
                    parent = Path(extra)
                if name == installer:
                    parent = ROOT / 'installer_output'
            file = parent / name
            require(file.is_file() and not file.is_symlink(), 'Missing regular file ' + name)
            shutil.copyfile(file, out / name)
        sums = {n: digest(out / n) for n in names}
        (out / SUMS).write_bytes(''.join(f'{h}  {n}\n' for n, h in sums.items()).encode())
        if mode == 'review':
            require(digest(out / SUMS) == extra.lower(), 'Candidate does not match approved checksum list')
        require(all(sums[n] == h for n, h in CONTENT.items()), 'Content hash mismatch')
        run('verify-update', out, version, repo)
        key = ROOT / 'installer/update-public-key.txt'
        with zipfile.ZipFile(out / APP[0]) as app, zipfile.ZipFile(out / APP[3]) as update:
            for entry in update.namelist():
                require(app.read('native/' + entry) == update.read(entry), 'Update mismatch ' + entry)
            dll = Path(tmp) / 'NeuroPet.App.dll'
            dll.write_bytes(update.read(dll.name))
            run('verify-installer', dll, version, repo, key)
            if mode == 'assemble':
                stage = ROOT / 'installer_output' / ('stage-' + version)
                run('verify-installer', stage / dll.name, version, repo, key)
                for n in ('tools/Install-VoiceGpu.ps1', 'tools/native_update.ps1', 'DISTRIBUTION.md',
                          'LICENSE', 'src/NeuroPet.App/LICENSE.txt', 'notices/HQX-LGPL-3.0.txt'):
                    require((stage / n.replace('native_update', 'standalone_update')).read_bytes() == app.read(n), n)
                for n, prefix in [('EvilPet-Assets.zip', ''), ('EvilPet-Generated-Voices.zip', 'assets/NeuroPet')]:
                    with zipfile.ZipFile(out / n) as pack:
                        for entry in pack.namelist():
                            require((stage / prefix / entry).read_bytes() == pack.read(entry), entry)
        with zipfile.ZipFile(out / APP[1]) as code:
            for required in ('src/NeuroPet.App/app.manifest', 'installer/EvilPet.iss', 'tools/Build-Installer.ps1',
                             'tools/assemble_candidate.py', 'installer/content-sha256.txt'):
                code.getinfo(required)
            for n in code.namelist():
                require((ROOT / n).resolve().is_relative_to(ROOT) and
                        code.read(n).replace(b'\r\n', b'\n') == (ROOT / n).read_bytes().replace(b'\r\n', b'\n'),
                        'Source mismatch ' + n)
        print('SHA256SUMS.txt', digest(out / SUMS))
        out.rename(destination)


if __name__ == '__main__':
    main(*sys.argv[1:])
