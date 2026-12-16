"""Generate two original, quiet UI sound sets without external samples."""
from pathlib import Path
from math import cos, exp, pi, sin, tau
from random import Random
import struct
import wave

ROOT = Path(__file__).resolve().parent
RATE = 24000

# Duration, peak before the volume slider, harmonic modes, short noise taps.
# Mode tuple: delay, fundamental (Hz), level, attack, decay, metal amount.
# Noise tuple: delay, level, attack, decay.
CUES = {
    # Two softly struck, layered tones; brief contact sound for tactile feedback.
    "relic-tap": (.092, .106, ((0, 332.00, .68, .005, .020, .29),
                              (.009, 498.00, .22, .009, .019, .19)),
                             ((0, .21, .003, .008),)),
    "relic-startup": (.486, .149, ((.025, 220.00, .36, .033, .150, .09),
                                  (.037, 293.66, .64, .022, .144, .27),
                                  (.086, 440.00, .34, .028, .128, .15),
                                  (.130, 587.33, .20, .026, .098, .20)),
                                 ((.018, .06, .016, .020),)),
    "relic-confirm": (.298, .134, ((.000, 329.63, .56, .010, .064, .22),
                                  (.047, 493.88, .43, .013, .070, .19),
                                  (.083, 659.25, .20, .012, .050, .15)),
                                 ((.003, .10, .003, .010),)),
    "relic-hover": (.056, .049, ((0, 496., .42, .004, .011, .16),),
                               ((0, .13, .006, .006),)),
    "relic-tab": (.119, .091, ((0, 294., .50, .007, .023, .16),
                              (.016, 440., .17, .013, .022, .14)),
                             ((0, .16, .006, .012),)),
    "relic-modal": (.202, .119, ((0, 249., .48, .016, .050, .16),
                                 (.021, 373.5, .31, .018, .035, .20)),
                                ((.008, .14, .014, .022),)),
    # Tighter, drier and less pitched. Paper/wood suggestion via filtered noise.
    "parchment-tap": (.073, .082, ((0, 180.00, .43, .003, .012, .08),
                                  (.007, 351.00, .16, .006, .012, .07)),
                                 ((0, .34, .004, .011),)),
    "parchment-startup": (.321, .128, ((.013, 196.00, .62, .022, .069, .05),
                                      (.058, 293.66, .25, .018, .062, .08),
                                      (.095, 392.00, .14, .016, .052, .06)),
                                     ((.005, .28, .011, .026),(.058, .07, .006, .014))),
    "parchment-confirm": (.202, .106, ((0, 221.00, .59, .007, .030, .07),
                                      (.032, 330.00, .35, .010, .038, .08)),
                                     ((.003, .25, .005, .015),(.035, .10, .004, .009))),
    "parchment-hover": (.046, .044, ((0, 279., .27, .004, .010, .04),),
                                   ((0, .25, .005, .008),)),
    "parchment-tab": (.089, .079, ((0, 212., .36, .005, .016, .06),
                                  (.008, 318., .15, .009, .013, .06)),
                                 ((.002, .32, .005, .012),)),
    "parchment-modal": (.145, .099, ((0, 184., .54, .011, .035, .05),
                                     (.023, 276., .20, .013, .023, .05)),
                                    ((.002, .29, .011, .020),)),
}


def envelope(age, attack, decay):
    if age < 0:
        return 0
    return sin(pi / 2 * min(age / attack, 1)) ** 2 * exp(-age / decay)


def mode(t, delay, pitch, level, attack, decay, metal):
    age = t - delay
    if age < 0:
        return 0
    phase = tau * pitch * age
    return level * envelope(age, attack, decay) * (
        (1 - metal) * sin(phase)
        + metal * (.64 * exp(-age / .041) * sin(phase * 2.013)
                   + .36 * exp(-age / .018) * sin(phase * 2.765))
    )


def samples(duration, peak, modes, taps):
    count = round(duration * RATE)
    rand = Random(271)
    fast, slow, raw = 0., 0., []
    for frame in range(count):
        now = frame / RATE
        remaining = (count - 1 - frame) / RATE
        # Two smoothed Brown-like signals give a band-limited contact texture.
        u = rand.uniform(-1, 1)
        fast += .26 * (u - fast)
        slow += .066 * (u - slow)
        texture = (fast - slow) * sum(level * envelope(now - start, attack, decay)
                                      for start, level, attack, decay in taps)
        release = (1 - cos(pi * min(remaining / .023, 1))) / 2
        raw.append((sum(mode(now, *voice) for voice in modes) + texture) * release)
    gain = 32767 * peak / max(map(abs, raw))
    return [round(sample * gain) for sample in raw]


if __name__ == "__main__":
    for cue, params in CUES.items():
        pcm = samples(*params)
        with wave.open(str(ROOT / (cue + ".wav")), "wb") as file:
            file.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
            file.writeframes(struct.pack(f"<{len(pcm)}h", *pcm))
