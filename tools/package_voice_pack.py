"""Validate and package generated dialogue; never include songs or model data."""
from array import array
import hashlib
from pathlib import Path
import sys
import wave
from zipfile import ZipFile, ZIP_DEFLATED, ZIP_STORED

import encode_voice_pack as encoded
import generate_voice_pack as generated


def main():
    rows, skipped = generated.corpus()
    manifest = encoded.OUT / 'manifest.tsv'
    wanted = ''.join(f'{role}\t{text}\t{encoded.target_for(role,text).name}\n' for role, text in rows)
    if not manifest.exists() or manifest.read_text(encoding='utf-8') != wanted:
        raise RuntimeError('The compressed manifest is incomplete or does not match the source corpus.')
    root = generated.OUTPUT / 'voice' / 'en'
    if not (root / 'NOTICE.txt').is_file() or not (root / 'LICENSE-GPL-3.0.txt').is_file():
        raise RuntimeError('Missing source and license notices.')
    hashes = []
    total_wav = total_aac = 0
    for number, (role, text) in enumerate(rows, 1):
        wav_path = generated.clip_path(role, text)
        aac_path = encoded.target_for(role, text)
        if not encoded.valid(aac_path):
            raise RuntimeError('Missing or invalid AAC clip: ' + str(aac_path))
        with wave.open(str(wav_path), 'rb') as wav:
            if wav.getsampwidth() != 2 or wav.getnchannels() != 1 or wav.getnframes() < wav.getframerate() / 5:
                raise RuntimeError('Invalid WAV source: ' + str(wav_path))
            samples = array('h', wav.readframes(wav.getnframes()))
            if not samples or max(samples) < 64 and min(samples) > -64:
                raise RuntimeError('Silent WAV source: ' + str(wav_path))
        data = aac_path.read_bytes()
        hashes.append(hashlib.sha256(data).hexdigest() + '  ' + role + '/' + aac_path.name + '\n')
        total_wav += wav_path.stat().st_size
        total_aac += len(data)
        if number % 250 == 0:
            print(f'{number}/{len(rows)} clips validated', flush=True)
    (root / 'SOURCE' / 'audio-sha256.txt').write_text(''.join(hashes), encoding='utf-8')
    output = generated.BASE / 'artifacts' / 'EvilPet-Generated-Voices.zip'
    temporary = output.with_suffix('.zip.partial')
    if output.exists() or temporary.exists():
        raise FileExistsError('Choose a fresh output path or move the previous pack first.')
    try:
        with ZipFile(temporary, 'x') as zip:
            zip.writestr('voice/en/manifest.tsv', wanted.encode(), compress_type=ZIP_DEFLATED)
            for role, text in rows:
                path = encoded.target_for(role, text)
                zip.write(path, f'voice/en/{role}/{path.name}', compress_type=ZIP_STORED)
            for path in sorted(root.rglob('*.txt')):
                zip.write(path, 'voice/en/' + path.relative_to(root).as_posix(), compress_type=ZIP_DEFLATED)
        with ZipFile(temporary) as zip:
            if zip.testzip() is not None:
                raise RuntimeError('ZIP integrity check failed.')
        temporary.replace(output)
    finally:
        if temporary.exists():
            temporary.unlink()
    print(f'Pack: {len(rows)} clips, {len(skipped)} variable or nonspoken lines excluded', flush=True)
    print(f'WAV intermediates {total_wav} bytes; AAC {total_aac} bytes; ZIP {output.stat().st_size} bytes', flush=True)
    print('ZIP SHA-256', hashlib.file_digest(output.open('rb'), 'sha256').hexdigest(), flush=True)


if __name__ == '__main__':
    main()
