# -*- coding: utf-8 -*-
"""Optional isolated CUDA waveform decoding; text and tokens stay on CPU.

The first request warms CUDA in the background and still returns CPU audio.
Numeric tensors travel over pipes; no text, network requests, or files are
written. A bounded idle lifetime releases the worker's VRAM for other models.
"""
import glob
import io
import os
import queue
import re
import shutil
import struct
import subprocess
import sys
import threading
import time

MIN_FREE_MIB = 4096
MAX_UTILIZATION = 35
GPU_LIMIT_BYTES = 2 * 1024**3
WARM_TIMEOUT = 90
RENDER_TIMEOUT = 5
IDLE_SECONDS = 25
FAILURE_COOLDOWN = 30
MAX_PACKET = 64 * 1024**2
_lock = threading.RLock()
_worker = None
_key = None
_timer = None
_generation = 0
_warming = False
_retry_after = 0.0


def choose_device(csv):
    choices = []
    for line in csv.splitlines():
        parts = [p.strip() for p in line.split(',')]
        if len(parts) != 3 or not re.fullmatch(r'GPU-[0-9a-fA-F-]{36}', parts[0]):
            continue
        try:
            free, util = int(parts[1]), int(parts[2])
        except ValueError:
            continue
        if free >= MIN_FREE_MIB and 0 <= util <= MAX_UTILIZATION:
            choices.append((free, -util, parts[0]))
    return max(choices)[2] if choices else None


def device():
    smi = shutil.which('nvidia-smi.exe') or shutil.which('nvidia-smi')
    if not smi:
        return None
    try:
        result = subprocess.run(
            [smi, '--query-gpu=uuid,memory.free,utilization.gpu', '--format=csv,noheader,nounits'],
            capture_output=True, text=True, timeout=2, check=True,
            creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        return choose_device(result.stdout)
    except (OSError, subprocess.SubprocessError):
        return None


def read_exact(stream, size):
    data = bytearray()
    while len(data) < size:
        part = stream.read(size - len(data))
        if not part:
            raise EOFError('GPU worker closed its pipe')
        data.extend(part)
    return bytes(data)


def read_frame(stream):
    size = struct.unpack('<Q', read_exact(stream, 8))[0]
    if size > MAX_PACKET:
        raise ValueError('GPU packet too large')
    return read_exact(stream, size)


def write_frame(stream, data):
    if len(data) > MAX_PACKET:
        raise ValueError('GPU packet too large')
    stream.write(struct.pack('<Q', len(data)))
    stream.write(data)
    stream.flush()


def stop_worker():
    global _worker, _key, _timer, _generation, _warming
    with _lock:
        _generation += 1
        _warming = False
        if _timer is not None:
            _timer.cancel()
            _timer = None
        child, _worker, _key = _worker, None, None
        if child is not None:
            try:
                if child.poll() is None:
                    child.kill()
                child.wait(timeout=2)
            except (OSError, subprocess.SubprocessError):
                pass
            finally:
                for stream in (child.stdin, child.stdout):
                    try:
                        if stream: stream.close()
                    except (OSError, ValueError):
                        pass


def _expire(child, generation):
    with _lock:
        if _worker is child and _generation == generation:
            stop_worker()


def _schedule_idle(child):
    global _timer, _generation
    if _timer is not None:
        _timer.cancel()
    _generation += 1
    _timer = threading.Timer(IDLE_SECONDS, _expire, (child, _generation))
    _timer.daemon = True
    _timer.start()


def _exchange(child, payload, timeout):
    result = queue.Queue(maxsize=1)
    def io_job():
        try:
            write_frame(child.stdin, payload)
            result.put(read_frame(child.stdout))
        except (OSError, ValueError, EOFError):
            result.put(None)
    threading.Thread(target=io_job, daemon=True).start()
    try:
        return result.get(timeout=timeout)
    except queue.Empty:
        return None


def _finish_warmup(child, payload):
    global _warming, _retry_after
    result = _exchange(child, payload, WARM_TIMEOUT)
    with _lock:
        if _worker is not child:
            return
        _warming = False
        if not result:
            _retry_after = time.monotonic() + FAILURE_COOLDOWN
            stop_worker()
        else:
            _schedule_idle(child)


def try_render(model, who, jobs):
    """Return decoded arrays or None, preserving identical noise for CPU fallback."""
    global _worker, _key, _timer, _warming, _retry_after
    import numpy as np
    runtime = os.environ.get('EVILPET_GPU_RUNTIME', '')
    if not runtime or not os.path.isfile(os.path.join(runtime, 'onnxruntime', '__init__.py')):
        stop_worker()
        return None
    with _lock:
        if _warming:
            # The current line keeps using CPU; never wait for CUDA's first run.
            return None
        if time.monotonic() < _retry_after:
            return None
    gpu = device()
    if gpu is None:
        stop_worker()
        return None
    data = {'who': who, 'count': np.asarray(len(jobs), dtype='i8')}
    for i, (tokens, phones, noise) in enumerate(jobs):
        data['tokens_' + str(i)] = tokens[None, None]
        data['phones_' + str(i)] = phones[None]
        data['noise_' + str(i)] = noise
    packet = io.BytesIO()
    np.savez(packet, **data)
    key = (gpu, model, runtime)
    with _lock:
        if _timer is not None:
            _timer.cancel()
            _timer = None
        if _worker is None or _worker.poll() is not None or _key != key:
            stop_worker()
            env = os.environ.copy()
            env['CUDA_VISIBLE_DEVICES'] = gpu
            env['CUDA_DEVICE_ORDER'] = 'PCI_BUS_ID'
            try:
                _worker = subprocess.Popen(
                    [sys.executable, '-I', '-B', os.path.abspath(__file__), '--worker', model, runtime],
                    stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                    env=env, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
                _key = key
                _warming = True
                threading.Thread(target=_finish_warmup, args=(_worker, packet.getvalue()), daemon=True).start()
                return None
            except OSError:
                _retry_after = time.monotonic() + FAILURE_COOLDOWN
                stop_worker()
                return None
        try:
            result = _exchange(_worker, packet.getvalue(), RENDER_TIMEOUT)
            if result is None:
                raise TimeoutError('GPU waveform unavailable')
            with np.load(io.BytesIO(result), allow_pickle=False) as result_data:
                waves = [result_data['wave_' + str(i)] for i in range(len(jobs))]
            if any(not x.size or not np.isfinite(x).all() for x in waves):
                raise ValueError('Invalid GPU waveform')
            _schedule_idle(_worker)
            return waves
        except Exception:
            _retry_after = time.monotonic() + FAILURE_COOLDOWN
            stop_worker()
            return None


def cuda_compatible_graph(path):
    """Unfuse CPU-exported Conv activations that the CUDA fused kernel rejects.

    Preserve exact convolution attributes and activation alpha. Unknown variants
    fall back to CPU rather than changing their mathematical meaning. The original
    on-disk model is never modified.
    """
    import onnx
    from onnx import helper
    model = onnx.load(path, load_external_data=False)
    if any(i.data_location == onnx.TensorProto.EXTERNAL for i in model.graph.initializer):
        raise ValueError('Unsupported external weight layout')
    nodes = []
    names = {name for n in model.graph.node for name in (*n.input, *n.output)}
    conv_attrs = {'auto_pad', 'dilations', 'group', 'kernel_shape', 'pads', 'strides'}
    for index, node in enumerate(model.graph.node):
        if node.domain != 'com.microsoft' or node.op_type != 'FusedConv':
            nodes.append(node)
            continue
        attrs = {a.name: helper.get_attribute_value(a) for a in node.attribute}
        activation = attrs.pop('activation', b'').decode('ascii')
        params = attrs.pop('activation_params', [])
        if (activation not in ('LeakyRelu', 'Relu', 'Tanh') or len(node.input) not in (2, 3)
                or len(node.output) != 1 or set(attrs) - conv_attrs
                or (activation == 'LeakyRelu' and len(params) != 1)
                or (activation != 'LeakyRelu' and params)):
            raise ValueError('Unsupported fused convolution variant')
        temp = f'__evilpet_cuda_conv_{index}'
        while temp in names:
            temp += '_'
        names.add(temp)
        nodes.append(helper.make_node('Conv', list(node.input), [temp], **attrs))
        kwargs = {'alpha': float(params[0])} if activation == 'LeakyRelu' else {}
        nodes.append(helper.make_node(activation, [temp], list(node.output), **kwargs))
    del model.graph.node[:]
    model.graph.node.extend(nodes)
    return model.SerializeToString()


def worker(model, runtime):
    output = sys.stdout.buffer
    sys.stdout = sys.stderr
    sys.path.insert(0, runtime)
    # cuDNN dynamically loads engine sublibraries during the first convolution.
    # Search paths belong only to this worker, not the user's global PATH.
    bins = glob.glob(os.path.join(runtime, 'nvidia', '*', 'bin'))
    os.environ['PATH'] = os.pathsep.join(bins + [os.environ.get('PATH', '')])
    dll_handles = [os.add_dll_directory(path) for path in bins] if os.name == 'nt' else []
    import numpy as np
    import onnxruntime as ort
    if 'CUDAExecutionProvider' not in ort.get_available_providers():
        raise RuntimeError('CUDA provider unavailable')
    ort.preload_dlls(directory='')
    options = ort.SessionOptions()
    options.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_BASIC
    options.intra_op_num_threads = 2
    options.enable_mem_pattern = False
    options.log_severity_level = 3
    session = ort.InferenceSession(cuda_compatible_graph(model), sess_options=options, providers=[
        ('CUDAExecutionProvider', {
            'device_id': 0,
            'gpu_mem_limit': GPU_LIMIT_BYTES,
            'arena_extend_strategy': 'kSameAsRequested',
            'cudnn_conv_algo_search': 'HEURISTIC',
        }), 'CPUExecutionProvider'])
    if not session.get_providers() or session.get_providers()[0] != 'CUDAExecutionProvider':
        raise RuntimeError('CUDA provider failed to initialize')
    session.disable_fallback()
    while True:
        try:
            payload = read_frame(sys.stdin.buffer)
        except EOFError:
            return
        with np.load(io.BytesIO(payload), allow_pickle=False) as data:
            count = int(data['count'])
            if count < 1 or count > 100:
                raise ValueError('Invalid number of wave jobs')
            waves = {}
            for i in range(count):
                suffix = str(i)
                waves['wave_' + suffix] = session.run(None, {
                    'tokens': data['tokens_' + suffix], 'phones': data['phones_' + suffix],
                    'who': data['who'], 'noise': data['noise_' + suffix]})[0]
        packet = io.BytesIO()
        np.savez(packet, **waves)
        write_frame(output, packet.getvalue())


if __name__ == '__main__':
    if len(sys.argv) != 4 or sys.argv[1] != '--worker':
        raise SystemExit(2)
    worker(sys.argv[2], sys.argv[3])