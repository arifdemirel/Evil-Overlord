"""Generate only fixed spoken dialogue from locally supplied English resources.

The running local model files are not included in the output. Restarting the
script reuses validated WAVs. No song audio or online sources are requested.
"""
import argparse
import concurrent.futures
import hashlib
import io
import json
import os
from pathlib import Path
import queue
import re
import subprocess
import sys
import time
import urllib.request
import wave

BASE = Path(__file__).resolve().parents[1]
ASSETS = BASE / 'assets' / 'English'
VOICE = Path(os.environ['EVILPET_VOICE_ROOT'])
OUTPUT = BASE / 'artifacts' / 'generated-voice-pack'


def corpus():
    # Frequently used command replies are authored in application code rather
    # than the dialogue resource. Preserve the exact runtime speaker and text.
    lines = {('Eviling', "Evil is going for Neuro's cookie!"),
             ('Eviling', "I'll sit here."), ('Neuron', "I'll sit here."),
             ('Neuron', "I'll split it with my sister.")}
    skipped = []
    for path in [ASSETS / 'neuro_lines.txt', ASSETS / 'events.txt']:
        section = ''
        for raw in path.read_text(encoding='utf-8-sig').splitlines():
            text = raw.strip()
            if not text or text.startswith('#'):
                continue
            if text.startswith('[') and text.endswith(']'):
                section = text[1:-1].split('.')[0]
                continue
            if section in ('Neuron', 'Eviling'):
                candidates = [(section, text)]
            elif section in ('Chat', 'Squabble', 'Makeup'):
                candidates = []
                for part in text.split('|'):
                    match = re.fullmatch(r'\s*([NE]):\s*(.*?)\s*', part)
                    if match:
                        candidates.append(('Neuron' if match[1] == 'N' else 'Eviling', match[2]))
            else:
                continue
            for role, text in candidates:
                # Runtime substitutions cannot be matched to a fixed recording.
                spoken = re.sub(r'\([^)]*\)', '', text)
                if re.search(r'\{[^}]+\}|%[sd]|=>', text) or not re.search(r'[A-Za-z0-9]', spoken) or '\t' in text:
                    skipped.append((role, text))
                else:
                    lines.add((role, text))
    return sorted(lines), skipped


def wav_ok(data):
    try:
        with wave.open(io.BytesIO(data)) as wav:
            return (wav.getnchannels() in (1, 2) and wav.getsampwidth() == 2 and
                    8000 <= wav.getframerate() <= 48000 and wav.getnframes() > wav.getframerate() / 5)
    except (wave.Error, EOFError):
        return False


def clip_path(role, text):
    name = hashlib.sha256((role + '\0' + text).encode()).hexdigest() + '.wav'
    return OUTPUT / 'voice' / 'en' / role / name


def render(port, role, text):
    target = clip_path(role, text)
    if target.exists() and wav_ok(target.read_bytes()):
        return 'cached'
    body = json.dumps({'input': text, 'voice': 'neuro' if role == 'Neuron' else 'evil',
                       'waveform': 'cpu'}).encode()
    for attempt in range(3):
        try:
            request = urllib.request.Request(f'http://127.0.0.1:{port}/v1/audio/speech', data=body,
                headers={'Content-Type': 'application/json'})
            with urllib.request.urlopen(request, timeout=120) as result:
                data = result.read(16_000_001)
            if len(data) > 16_000_000 or not wav_ok(data):
                raise ValueError('Invalid generated WAV')
            target.parent.mkdir(parents=True, exist_ok=True)
            temporary = target.with_suffix('.partial')
            temporary.write_bytes(data)
            os.replace(temporary, target)
            return 'generated'
        except Exception:
            if attempt == 2:
                raise
            time.sleep(1 + attempt)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--workers', type=int, default=3, choices=range(1, 7))
    parser.add_argument('--limit', type=int)
    args = parser.parse_args()
    rows, skipped = corpus()
    if args.limit is not None:
        rows = rows[:args.limit]
    print(f'{len(rows)} fixed utterances; {len(skipped)} variable lines excluded', flush=True)
    OUTPUT.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    env['CPU_VOICE_DATA'] = str(VOICE / 'cpu_voice')
    env['NEOTTS_ROOT'] = str(VOICE / 'neo-tts')
    workers = []
    ports = queue.Queue()
    try:
        for number in range(args.workers):
            port = 19270 + number
            log = (OUTPUT / f'worker-{port}.log').open('w', encoding='utf-8')
            proc = subprocess.Popen([str(VOICE / 'python' / 'python.exe'), '-I', '-u', '-B',
                str(BASE / 'src' / 'VoiceServer' / 'server.py'), '--port', str(port), '--parent', str(os.getpid()),
                '--idle', '180'], env=env, stdout=log, stderr=subprocess.STDOUT,
                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
            workers.append((proc, log, port))
        deadline = time.monotonic() + 180
        for proc, _, port in workers:
            while True:
                if proc.poll() is not None:
                    raise RuntimeError(f'Voice worker {port} exited')
                if time.monotonic() > deadline:
                    raise TimeoutError(f'Voice worker {port} failed to start')
                try:
                    with urllib.request.urlopen(f'http://127.0.0.1:{port}/health', timeout=2) as result:
                        if json.load(result).get('status') == 'ok':
                            break
                except Exception:
                    time.sleep(.5)
            ports.put(port)
        print('Voice workers ready', flush=True)
        def run(row):
            port = ports.get()
            try:
                return render(port, *row)
            finally:
                ports.put(port)
        failures = []
        executor = concurrent.futures.ThreadPoolExecutor(max_workers=args.workers)
        futures = {executor.submit(run, row): row for row in rows}
        try:
            for number, future in enumerate(concurrent.futures.as_completed(futures), 1):
                try:
                    future.result()
                except Exception as error:
                    failures.append((futures[future], str(error)))
                if number % 25 == 0 or number == len(rows):
                    print(f'{number}/{len(rows)} completed; {len(failures)} failed', flush=True)
        finally:
            for future in futures:
                future.cancel()
            executor.shutdown(wait=True, cancel_futures=True)
        (OUTPUT / 'failures.json').write_text(json.dumps(failures, ensure_ascii=False, indent=2), encoding='utf-8')
        if failures:
            raise RuntimeError(f'{len(failures)} clips failed; rerun to retry')
        manifest = OUTPUT / 'voice' / 'en' / 'manifest.tsv'
        manifest.parent.mkdir(parents=True, exist_ok=True)
        manifest.write_text(''.join(f'{role}\t{text}\t{clip_path(role, text).name}\n' for role, text in rows), encoding='utf-8')
        print(f'Validated {len(rows)} recordings and wrote manifest', flush=True)
    finally:
        for proc, log, _ in workers:
            proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
            log.close()


if __name__ == '__main__':
    main()
