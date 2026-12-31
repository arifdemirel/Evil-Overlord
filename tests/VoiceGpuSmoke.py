"""Asset-free regression tests for the GPU waveform policy and pipe framing."""
import io
import pathlib
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'src' / 'VoiceServer'))
import gpu_wave


class WaveGpuTests(unittest.TestCase):
    A = 'GPU-11111111-1111-1111-1111-111111111111'
    B = 'GPU-22222222-2222-2222-2222-222222222222'

    def test_prefers_free_gpu(self):
        self.assertEqual(gpu_wave.choose_device(f'{self.A}, 5000, 10\n{self.B}, 14000, 2'), self.B)

    def test_busy_and_low_vram_fallback(self):
        self.assertIsNone(gpu_wave.choose_device(f'{self.A}, 3000, 0\n{self.B}, 14000, 95'))

    def test_unknown_query_fallback(self):
        self.assertIsNone(gpu_wave.choose_device('N/A\nnot-a-gpu, 9000, 0'))

    def test_pipe_roundtrip(self):
        stream = io.BytesIO()
        gpu_wave.write_frame(stream, b'fixture')
        stream.seek(0)
        self.assertEqual(gpu_wave.read_frame(stream), b'fixture')

    def test_truncated_pipe_refused(self):
        with self.assertRaises(EOFError):
            gpu_wave.read_frame(io.BytesIO(b'bad'))

    def test_gpu_probe_failure(self):
        with patch.object(gpu_wave.shutil, 'which', return_value=None):
            self.assertIsNone(gpu_wave.device())


if __name__ == '__main__':
    unittest.main()