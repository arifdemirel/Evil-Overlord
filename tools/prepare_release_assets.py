"""Prepare English release content from the reviewed offline archives. No network access."""
import hashlib
import pathlib
import re
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
BASE = 'EvilPet-Assets.zip'
VOICE = 'EvilPet-Generated-Voices.zip'
INPUTS = {BASE: 'b2512203320044edd450acec8e6ea207b344c13be7acaa40480915e984c23696',
          VOICE: '9bd4347f90e58a62dff334044e2ebe07a0fd284f1c83fad33b4ba4ed313df6e6'}
SOURCE = 'EvilPet-Content-Source.zip'
FOREIGN = re.compile(r'[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7ff]')


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def put(archive, path, data):
    # Fixed timestamps and stored entries give reproducible bytes across zlib versions.
    info = zipfile.ZipInfo(path)
    info.create_system = 3
    info.external_attr = 0o100644 << 16
    archive.writestr(info, data)


def prepare(base, voice, out):
    for name, path in [(BASE, base), (VOICE, voice)]:
        if digest(path) != INPUTS[name]:
            raise ValueError('Unexpected input for ' + name)
    out.mkdir(parents=True, exist_ok=False)
    manifest = []
    with zipfile.ZipFile(out / SOURCE, 'x') as sources:
        for name, path in [(BASE, base), (VOICE, voice)]:
            with zipfile.ZipFile(path) as original, zipfile.ZipFile(out / name, 'x') as result:
                for n in sorted(original.namelist()):
                    data = original.read(n)
                    if '/LICENSES/' in n or '/SOURCE/' in n or n.endswith(('NOTICE.txt', 'LICENSE-GPL-3.0.txt')):
                        put(sources, n, data)
                    if '/source-data/' in n or ('/SOURCE/' in n and
                            (FOREIGN.search(data.decode('utf-8')) or n.endswith('.py.txt'))):
                        continue
                    if n.endswith(('/NeuroPet-Credits.md', '/UI-attribution.txt')):
                        data = (ROOT / 'notices' / pathlib.Path(n).name).read_bytes().replace(b'\r\n', b'\n')
                    if n.endswith('/NOTICE.txt'):
                        data = data.replace(b'included under SOURCE', b'in EvilPet-Content-Source.zip under voice/en/SOURCE')
                        data = data.replace(b'in SOURCE.', b'in EvilPet-Content-Source.zip under voice/en/SOURCE.')
                    if n.endswith(('/NOTICE.txt', '/EvilPet-asset-notice.md')):
                        data += b'\nOriginal inputs, notices and generation sources accompany this release in EvilPet-Content-Source.zip.\n'
                    if FOREIGN.search(n) or (n.endswith(('.txt', '.md', '.tsv', '.xml')) and FOREIGN.search(data.decode('utf-8'))):
                        raise ValueError('Non-English runtime data in ' + n)
                    put(result, n, data)
                    if name == BASE:
                        manifest.append(f'{hashlib.sha256(data).hexdigest().upper()}\t{len(data)}\t{n.removeprefix("assets/NeuroPet/")}\n')
    (out / 'curated-assets-manifest.tsv').write_bytes(''.join(manifest).encode())
    for name in (BASE, VOICE, SOURCE):
        print(name, (out / name).stat().st_size, digest(out / name))


if __name__ == '__main__':
    if len(sys.argv) != 4:
        sys.exit('Usage: prepare_release_assets.py reviewed-base.zip reviewed-voices.zip new-directory')
    prepare(*map(pathlib.Path, sys.argv[1:]))
