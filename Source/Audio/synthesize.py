"""Generate original, quiet mono UI cues. No game recordings or external samples."""
from pathlib import Path
from math import cos, exp, pi, sin, tau
import struct
import wave

ROOT = Path(__file__).resolve().parent
RATE = 24000

# Duration, normalized peak before the launcher's persisted volume multiplier,
# and strikes (seconds, fundamental Hz, level, attack, decay).
# Small inharmonic modes suggest wood/metal without an abrupt high-register click.
CUES = {
    "startup": (.490, .155, ((.025, 293.66, .72, .024, .142),
                            (.075, 440.00, .45, .029, .153),
                            (.128, 587.33, .24, .032, .131))),
    "tap": (.095, .102, ((0, 349.23, .65, .006, .021),
                        (.004, 586.17, .24, .008, .015))),
    "confirm": (.307, .139, ((0, 392.00, .64, .011, .069),
                            (.060, 523.25, .48, .016, .080),
                            (.103, 659.25, .18, .018, .059))),
}


def strike(t, offset, pitch, level, attack, decay):
    age = t - offset
    if age < 0:
        return 0
    ramp = sin(pi / 2 * min(age / attack, 1)) ** 2
    phase = tau * pitch * age
    return level * ramp * exp(-age / decay) * (
        .86 * sin(phase)
        + .10 * exp(-age / .044) * sin(phase * 2.013)
        + .04 * exp(-age / .019) * sin(phase * 2.765)
    )


def samples(duration, peak, strikes):
    count = round(duration * RATE)
    raw = []
    for frame in range(count):
        now = frame / RATE
        remaining = (count - 1 - frame) / RATE
        release = (1 - cos(pi * min(remaining / .030, 1))) / 2
        raw.append(sum(strike(now, *voice) for voice in strikes) * release)
    gain = 32767 * peak / max(map(abs, raw))
    return [round(sample * gain) for sample in raw]


if __name__ == "__main__":
    for cue, params in CUES.items():
        pcm = samples(*params)
        with wave.open(str(ROOT / (cue + ".wav")), "wb") as file:
            file.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
            file.writeframes(struct.pack(f"<{len(pcm)}h", *pcm))
