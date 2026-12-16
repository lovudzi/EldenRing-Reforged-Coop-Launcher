"""Validate generated assets, native PCM limits, quiet peaks and reproducibility."""
from math import log10
from pathlib import Path
from synthesize import CUES, RATE, samples
import struct
import wave

ROOT = Path(__file__).resolve().parent
assert {p.stem for p in ROOT.glob("*.wav")} == set(CUES)
seen = set()
for cue, (duration, peak, modes, taps) in CUES.items():
    asset = ROOT / (cue + ".wav")
    assert asset.stat().st_size <= 32000
    with wave.open(str(asset), "rb") as file:
        assert (file.getnchannels(), file.getsampwidth(), file.getframerate(), file.getcomptype()) == (1, 2, RATE, "NONE")
        n = file.getnframes()
        data = file.readframes(n)
    pcm = struct.unpack(f"<{n}h", data)
    assert list(pcm) == samples(duration, peak, modes, taps)
    assert data not in seen and n == round(duration * RATE) and .04 < n / RATE < .50
    seen.add(data)
    assert pcm[0] == pcm[-1] == 0
    assert max(abs(a - b) for a, b in zip(pcm, pcm[1:])) < 1200
    default_peak = 20 * log10(max(map(abs, pcm)) / 32767 * .28)
    assert (-40 < default_peak < -36) if cue.endswith("-hover") else (-36 < default_peak < -26)
    print(f"{cue}: duration={duration*1000:.0f} ms, default peak={default_peak:.1f} dBFS")
