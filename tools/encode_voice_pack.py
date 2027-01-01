"""Encode local generated speech as AAC; waits for an in-progress synthesis run."""
import concurrent.futures
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time

import generate_voice_pack as generated

OUT = generated.BASE / 'artifacts' / 'generated-voice-aac' / 'voice' / 'en'


def target_for(role, text):
    stem = hashlib.sha256(('aac\0' + role + '\0' + text).encode()).hexdigest()
    return OUT / role / (stem + '.m4a')


def valid(path):
    try:
        with path.open('rb') as f:
            header = f.read(12)
        return path.stat().st_size >= 128 and header[4:8] == b'ftyp'
    except OSError:
        return False


def encode(row):
    role, text = row
    target = target_for(role, text)
    if valid(target):
        return
    target.parent.mkdir(parents=True, exist_ok=True)
    tmp = target.with_suffix('.partial')
    flags = getattr(subprocess, 'CREATE_NO_WINDOW', 0) | getattr(subprocess, 'BELOW_NORMAL_PRIORITY_CLASS', 0)
    subprocess.run(['ffmpeg', '-nostdin', '-hide_banner', '-loglevel', 'error', '-y',
        '-i', str(generated.clip_path(role, text)), '-c:a', 'aac', '-b:a', '64k',
        '-movflags', '+faststart', '-f', 'ipod', str(tmp)], check=True, creationflags=flags)
    if not valid(tmp):
        raise ValueError('Invalid M4A')
    os.replace(tmp, target)


def main():
    if not shutil.which('ffmpeg'):
        raise RuntimeError('Install FFmpeg with the AAC encoder to create the compressed pack.')
    rows, _ = generated.corpus()
    remaining = set(rows)
    active = {}
    failed = []
    done = 0
    idle_since = time.monotonic()
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as executor:
        while remaining or active:
            ready = [r for r in remaining if generated.clip_path(*r).is_file()]
            while ready and len(active) < 2:
                row = ready.pop()
                remaining.remove(row)
                active[executor.submit(encode, row)] = row
            if not active:
                if time.monotonic() - idle_since > 600:
                    raise TimeoutError(f'No new speech files for ten minutes; {len(remaining)} still missing.')
                time.sleep(1)
                continue
            completed, _ = concurrent.futures.wait(active, timeout=1, return_when=concurrent.futures.FIRST_COMPLETED)
            for future in completed:
                row = active.pop(future)
                try:
                    future.result()
                except Exception as error:
                    failed.append((row, str(error)))
                done += 1
                idle_since = time.monotonic()
                if done % 50 == 0 or done == len(rows):
                    print(f'{done}/{len(rows)} encoded; {len(failed)} failed', flush=True)
    if failed:
        for row, error in failed:
            print(repr(row), error, file=sys.stderr)
        raise RuntimeError(f'{len(failed)} clips failed; rerun to retry')
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / 'manifest.tsv').write_text(''.join(f'{role}\t{text}\t{target_for(role,text).name}\n'
        for role, text in rows), encoding='utf-8')
    print(f'Encoded {len(rows)} AAC clips and wrote manifest', flush=True)


if __name__ == '__main__':
    main()
