#!/usr/bin/env python3
"""
BLACKWATER - placeholder sound synthesizer
==========================================

Writes every placeholder sound effect / ambience / music loop the game needs
into  Assets/Audio/  as 16-bit PCM mono WAV @ 44100 Hz.  Nothing is sampled:
every sound is built from noise, oscillators, filters and synthetic reverb.

    python tools/make_audio.py                 # render everything
    python tools/make_audio.py boat_horn thunder   # render only these (name prefix match)

Design notes for whichever AI (or human) inherits this:

* DETERMINISTIC.  Every sound gets its own RNG seeded from BASE_SEED + crc32(file
  name), so re-rendering one sound never changes another, and the output is
  identical on every run.

* SEAMLESS LOOPS ARE BUILT "CIRCULARLY", not patched afterwards.  For a loop of
  length L we treat time as a circle:
    - noise beds are generated in the frequency domain (inherently periodic),
    - one-off events are placed with `place(..., wrap=True)` so tails that run
      off the end re-enter at the start,
    - IIR filters on loop material use `circ=True`, which runs the filter over
      two copies of the signal and keeps the second (steady-state) copy,
    - reverb on loop material is a circular FFT convolution,
    - LFOs / sustained oscillators use frequencies quantised to a whole number
      of cycles per loop (`qf`).
  The result: the last sample flows into the first exactly like any other pair
  of samples - equivalent to "synthesise longer and crossfade the tail into the
  head", but with no crossfade smear.  The script verifies this (seam metric).

* scipy is used only for `lfilter` (fast IIR filtering).  If scipy is missing
  a pure-Python fallback is used - correct but MUCH slower.  FFTs are numpy.

* Replace any file with a real recording of the same name - the game only
  cares about the file name.  See Assets/Audio/README.md.

Studio motto #001: "Code shall remain understandable to whichever AI inherits
this mess."
"""

from __future__ import annotations

import math
import sys
import time
import wave
import zlib
from pathlib import Path

import numpy as np

try:  # fast IIR filtering if available
    from scipy.signal import lfilter as _scipy_lfilter
    HAVE_SCIPY = True
except ImportError:  # pragma: no cover - fallback path
    HAVE_SCIPY = False

SR = 44100                      # sample rate (Hz)
BASE_SEED = 0xB1AC              # change to get a whole new "take" of every sound
TWO_PI = 2.0 * np.pi
ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "Assets" / "Audio"


# =============================================================================
# 1. Basic helpers: time, noise, envelopes, oscillators
# =============================================================================

def N(seconds: float) -> int:
    """Seconds -> sample count."""
    return int(round(seconds * SR))


def tvec(n: int) -> np.ndarray:
    """Time axis (seconds) for n samples."""
    return np.arange(n) / SR


def qf(freq: float, loop_seconds: float) -> float:
    """Quantise a frequency so it completes a whole number of cycles in a loop
    (>= 1 cycle).  Use for LFOs and sustained tones inside seamless loops."""
    return max(1, round(freq * loop_seconds)) / loop_seconds


def white(n: int, rng) -> np.ndarray:
    """Gaussian white noise (unit variance).  White noise is trivially loopable."""
    return rng.standard_normal(n)


def colored(n: int, rng, slope: float) -> np.ndarray:
    """Periodic coloured noise with power spectrum ~ f^slope
    (slope -1 = pink, -2 = brown/red).  Built via FFT, so it loops perfectly."""
    spec = np.fft.rfft(rng.standard_normal(n))
    f = np.fft.rfftfreq(n, 1.0 / SR)
    f[0] = f[1] if len(f) > 1 else 1.0
    spec *= f ** (slope / 2.0)
    spec[0] = 0.0
    y = np.fft.irfft(spec, n)
    return y / (np.std(y) + 1e-12)


def band_noise(n: int, rng, lo: float, hi: float, soft: float = 0.25) -> np.ndarray:
    """Periodic band-limited noise between lo..hi Hz with soft (raised-cosine)
    band edges.  Loops perfectly; good for insects, hiss, rain sheets."""
    spec = np.fft.rfft(rng.standard_normal(n))
    f = np.fft.rfftfreq(n, 1.0 / SR)
    g = np.zeros_like(f)
    w_lo, w_hi = lo * soft, hi * soft
    inside = (f >= lo) & (f <= hi)
    g[inside] = 1.0
    ramp = (f > lo - w_lo) & (f < lo)
    g[ramp] = 0.5 - 0.5 * np.cos(np.pi * (f[ramp] - (lo - w_lo)) / w_lo)
    ramp = (f > hi) & (f < hi + w_hi)
    g[ramp] = 0.5 + 0.5 * np.cos(np.pi * (f[ramp] - hi) / w_hi)
    y = np.fft.irfft(spec * g, n)
    return y / (np.std(y) + 1e-12)


def smooth_rand(n: int, rng, rate: float) -> np.ndarray:
    """Smooth random control signal in [-1, 1] that changes ~`rate` times per
    second (cosine-interpolated random points).  It is periodic over n samples,
    so it is safe to use inside loops."""
    k = max(2, int(round(n / SR * rate)))
    pts = rng.uniform(-1.0, 1.0, k)
    x = np.arange(n) * (k / n)
    i0 = np.floor(x).astype(np.int64)
    fr = x - i0
    w = 0.5 - 0.5 * np.cos(np.pi * fr)
    return pts[i0 % k] * (1.0 - w) + pts[(i0 + 1) % k] * w


def env(n: int, pts) -> np.ndarray:
    """Piecewise-linear envelope.  pts = [(time_s, level), ...] (sorted)."""
    ts = [p[0] for p in pts]
    vs = [p[1] for p in pts]
    return np.interp(tvec(n), ts, vs)


def decay(n: int, tau: float, attack: float = 0.0005) -> np.ndarray:
    """Exponential decay exp(-t/tau) with a short linear attack (avoids clicks)."""
    t = tvec(n)
    e = np.exp(-t / tau)
    if attack > 0:
        e *= np.minimum(1.0, t / attack)
    return e


def smoothstep(x):
    x = np.clip(x, 0.0, 1.0)
    return x * x * (3 - 2 * x)


def swell(n: int, attack: float, release: float) -> np.ndarray:
    """Smooth (S-curve) attack/release envelope over n samples."""
    t = tvec(n)
    d = n / SR
    a = smoothstep(t / max(attack, 1e-4))
    r = smoothstep((d - t) / max(release, 1e-4))
    return a * r


def phase_of(freq, n: int, ph0: float = 0.0) -> np.ndarray:
    """Running phase (in cycles) for a (possibly time-varying) frequency."""
    f = np.broadcast_to(np.asarray(freq, dtype=float), (n,))
    return ph0 + np.cumsum(f) / SR


def sine(freq, n: int, ph0: float = 0.0) -> np.ndarray:
    return np.sin(TWO_PI * phase_of(freq, n, ph0))


def saw(freq, n: int, ph0: float = 0.0) -> np.ndarray:
    """Band-limited sawtooth (polyBLEP) - avoids the harsh aliasing of a naive
    saw.  freq may be an array (pitch glides, vibrato)."""
    f = np.broadcast_to(np.asarray(freq, dtype=float), (n,))
    dt = np.clip(f / SR, 1e-7, 0.5)
    ph = (ph0 + np.cumsum(dt)) % 1.0
    y = 2.0 * ph - 1.0
    m = ph < dt
    x = ph[m] / dt[m]
    y[m] -= x + x - x * x - 1.0
    m = ph > 1.0 - dt
    x = (ph[m] - 1.0) / dt[m]
    y[m] -= x * x + x + x + 1.0
    return y


def square(freq, n: int, ph0: float = 0.0) -> np.ndarray:
    """Band-limited square = difference of two half-cycle-offset saws."""
    return 0.5 * (saw(freq, n, ph0) - saw(freq, n, ph0 + 0.5))


def mtof(m: float) -> float:
    """MIDI note number -> Hz."""
    return 440.0 * 2.0 ** ((m - 69) / 12.0)


def place(buf: np.ndarray, ev: np.ndarray, t: float, gain: float = 1.0, wrap: bool = False):
    """Mix event `ev` into `buf` starting at time t (s).  wrap=True treats the
    buffer as a circle (for seamless loops): whatever runs off the end comes
    back in at the start."""
    n = len(buf)
    start = int(round(t * SR))
    ev = ev * gain
    if wrap:
        start %= n
        pos = 0
        while pos < len(ev):
            s = (start + pos) % n
            m = min(len(ev) - pos, n - s)
            buf[s:s + m] += ev[pos:pos + m]
            pos += m
    else:
        if start >= n:
            return
        if start < 0:
            ev = ev[-start:]
            start = 0
        m = min(len(ev), n - start)
        buf[start:start + m] += ev[:m]


def fit(x: np.ndarray, n: int) -> np.ndarray:
    """Pad with zeros / truncate to exactly n samples."""
    if len(x) >= n:
        return x[:n]
    return np.concatenate([x, np.zeros(n - len(x))])


def softclip(x: np.ndarray, drive: float = 1.0) -> np.ndarray:
    """tanh saturation normalised so small signals keep unity gain."""
    return np.tanh(drive * x) / max(drive, 1e-9)


def norm(x: np.ndarray) -> np.ndarray:
    """Scale to peak 1 (safe for silence)."""
    p = np.max(np.abs(x))
    return x / p if p > 1e-12 else x


# =============================================================================
# 2. Filters (RBJ "audio EQ cookbook" biquads, applied with lfilter)
# =============================================================================

def _py_lfilter(b, a, x, zi):
    """Pure-python transposed direct-form-II filter.  Only used when scipy is
    missing.  Correct, but ~100x slower."""
    b = np.asarray(b, float) / a[0]
    a = np.asarray(a, float) / a[0]
    order = max(len(a), len(b)) - 1
    b = np.pad(b, (0, order + 1 - len(b)))
    a = np.pad(a, (0, order + 1 - len(a)))
    z = np.zeros(order) if zi is None else np.array(zi, float)
    y = np.empty(len(x))
    for i, xi in enumerate(x):
        yi = b[0] * xi + z[0]
        for k in range(order - 1):
            z[k] = b[k + 1] * xi + z[k + 1] - a[k + 1] * yi
        z[order - 1] = b[order] * xi - a[order] * yi
        y[i] = yi
    return y, z


def lfilter(b, a, x, zi=None):
    """IIR filter.  Returns y, or (y, zf) when zi is given."""
    if HAVE_SCIPY:
        return _scipy_lfilter(b, a, x) if zi is None else _scipy_lfilter(b, a, x, zi=zi)
    y, z = _py_lfilter(b, a, x, zi)
    return y if zi is None else (y, z)


def biquad(kind: str, f: float, q: float = 0.707, gain_db: float = 0.0):
    """Biquad coefficients.  kind: 'lp', 'hp', 'bp' (0 dB peak), 'peak'."""
    f = min(max(float(f), 10.0), SR * 0.45)
    w0 = TWO_PI * f / SR
    cw, sw = math.cos(w0), math.sin(w0)
    alpha = sw / (2.0 * max(q, 1e-3))
    if kind == "lp":
        b = [(1 - cw) / 2, 1 - cw, (1 - cw) / 2]
        a = [1 + alpha, -2 * cw, 1 - alpha]
    elif kind == "hp":
        b = [(1 + cw) / 2, -(1 + cw), (1 + cw) / 2]
        a = [1 + alpha, -2 * cw, 1 - alpha]
    elif kind == "bp":
        b = [alpha, 0.0, -alpha]
        a = [1 + alpha, -2 * cw, 1 - alpha]
    elif kind == "peak":
        A = 10 ** (gain_db / 40.0)
        b = [1 + alpha * A, -2 * cw, 1 - alpha * A]
        a = [1 + alpha / A, -2 * cw, 1 - alpha / A]
    else:
        raise ValueError(kind)
    a0 = a[0]
    return np.array(b) / a0, np.array(a) / a0


def filt(x, kind, f, q=0.707, gain_db=0.0, circ=False, stages=1):
    """Static biquad filter.  circ=True = circular (loop-safe) filtering:
    the filter runs over [x, x] and we keep the second copy, whose start is
    'warmed up' by the end of the first copy."""
    b, a = biquad(kind, f, q, gain_db)
    n = len(x)
    y = np.concatenate([x, x]) if circ else x
    for _ in range(stages):
        y = lfilter(b, a, y)
    return y[n:] if circ else y


def lp(x, f, q=0.707, circ=False, stages=1):
    return filt(x, "lp", f, q, circ=circ, stages=stages)


def hp(x, f, q=0.707, circ=False, stages=1):
    return filt(x, "hp", f, q, circ=circ, stages=stages)


def bp(x, f, q=1.0, circ=False):
    return filt(x, "bp", f, q, circ=circ)


def peq(x, f, gain_db, q=1.0, circ=False):
    return filt(x, "peak", f, q, gain_db=gain_db, circ=circ)


def tv_filter(x, kind, freq, q=0.707, block=128, circ=False):
    """Time-varying biquad: cutoff/centre `freq` may be an array (one value per
    sample).  Coefficients are updated every `block` samples and the filter
    state is carried across, which is smooth enough for sweeps and vowels."""
    n = len(x)
    freq = np.broadcast_to(np.asarray(freq, float), (n,))
    qarr = np.broadcast_to(np.asarray(q, float), (n,))
    if circ:
        y = tv_filter(np.concatenate([x, x]), kind, np.concatenate([freq, freq]),
                      np.concatenate([qarr, qarr]), block)
        return y[n:]
    y = np.empty(n)
    zi = np.zeros(2)
    for s in range(0, n, block):
        e = min(s + block, n)
        m = (s + e) // 2
        b, a = biquad(kind, freq[m], qarr[m])
        y[s:e], zi = lfilter(b, a, x[s:e], zi=zi)
    return y


def resonators(x, modes, circ=False):
    """Parallel bank of band-pass resonators: modes = [(freq, q, gain), ...].
    Used for formants, wooden bodies, metal panels."""
    out = np.zeros(len(x))
    for f, q, g in modes:
        out += g * bp(x, f, q, circ=circ)
    return out


# =============================================================================
# 3. Space: synthetic reverb + delays
# =============================================================================

def reverb_ir(t60: float, rng, damp_hz: float = 3500.0, predelay: float = 0.012,
              hi_ratio: float = 0.35) -> np.ndarray:
    """Synthetic impulse response: exponentially decaying noise.  Highs decay
    faster than lows (hi_ratio * t60) like real air/absorption; a handful of
    discrete early reflections; a short diffuse build-up.  Unit energy."""
    n = N(t60 * 1.15)
    t = tvec(n)
    nz = rng.standard_normal(n)
    dark = lp(nz, damp_hz)
    bright = nz - dark
    ir = dark * np.exp(-6.91 * t / t60) + bright * np.exp(-6.91 * t / (t60 * hi_ratio))
    ir *= 1.0 - np.exp(-t / 0.01)
    for _ in range(7):  # early reflections
        k = N(rng.uniform(0.004, 0.06))
        if k < n:
            ir[k] += rng.uniform(-1, 1) * 4.0 * math.exp(-6.91 * k / SR / t60)
    ir = np.concatenate([np.zeros(N(predelay)), ir])
    return ir / (np.sqrt(np.sum(ir ** 2)) + 1e-12)


def convolve(x: np.ndarray, h: np.ndarray, circ: bool = False) -> np.ndarray:
    """FFT convolution.  circ=True wraps the tail around (loop-safe), output
    length always == len(x)."""
    n = len(x)
    if circ:
        hh = np.zeros(n)
        for s in range(0, len(h), n):   # fold IR longer than the loop
            seg = h[s:s + n]
            hh[:len(seg)] += seg
        return np.fft.irfft(np.fft.rfft(x) * np.fft.rfft(hh), n)
    m = n + len(h) - 1
    nfft = 1 << (m - 1).bit_length()
    return np.fft.irfft(np.fft.rfft(x, nfft) * np.fft.rfft(h, nfft), nfft)[:n]


def reverb(x, rng, t60=1.5, wet=0.3, dry=1.0, damp_hz=3500.0, predelay=0.012, circ=False):
    """Convolve with a synthetic room/outdoor IR and mix."""
    ir = reverb_ir(t60, rng, damp_hz, predelay)
    return dry * x + wet * convolve(x, ir, circ)


def echo(x, delay_s, feedback=0.35, taps=5, lp_hz=2500.0, circ=False):
    """Feedback-style echo (each repeat darker).  Circular version uses
    np.roll so it is loop-safe."""
    out = x.copy()
    d = N(delay_s)
    tap = x
    for k in range(1, taps + 1):
        tap = lp(tap, lp_hz, circ=circ)
        if circ:
            out += (feedback ** k) * np.roll(tap, d * k)
        else:
            out += (feedback ** k) * fit(np.concatenate([np.zeros(d * k), tap]), len(x))
    return out


def vdelay(x: np.ndarray, delay_s: np.ndarray) -> np.ndarray:
    """Variable (fractional) delay line via linear interpolation - used for
    chorus/flange 'wet throat' effects."""
    idx = np.arange(len(x)) - delay_s * SR
    return np.interp(idx, np.arange(len(x)), x, left=0.0)


# =============================================================================
# 4. Instrument / sound-source building blocks
# =============================================================================

def modal(dur, freqs, decays, amps, rng, attack=0.0006) -> np.ndarray:
    """Modal synthesis: sum of exponentially decaying sines.  Inharmonic
    frequency sets give metal, low clustered sets give wood/hulls."""
    n = N(dur)
    t = tvec(n)
    out = np.zeros(n)
    for f, d, a in zip(freqs, decays, amps):
        if f < SR * 0.45:
            out += a * np.sin(TWO_PI * f * t + rng.uniform(0, TWO_PI)) * np.exp(-t / d)
    return out * np.minimum(1.0, t / attack)


def metal_hit(rng, base, dur=0.4, decay_s=0.15, bright=1.0, ratios=None):
    """Small metal object hit: inharmonic partials (free bar / plate ratios)."""
    ratios = ratios or [1.0, 2.32, 4.25, 6.63, 9.38, 13.1]
    freqs = [base * r * rng.uniform(0.985, 1.015) for r in ratios]
    decays = [decay_s / (1 + 0.6 * i) for i in range(len(ratios))]
    amps = [bright ** i / (1 + 0.5 * i) for i in range(len(ratios))]
    n = N(dur)
    tick = bp(white(n, rng), base * 3, 1.5) * decay(n, 0.002) * 0.6
    return modal(dur, freqs, decays, amps, rng) + tick


def ks_pluck(freq, dur, rng, t60=2.0, bright=0.6, pick=0.18, stretch=0.5) -> np.ndarray:
    """Karplus-Strong plucked string (vectorised block-by-block).

    A burst of noise circulates through a delay line of P samples with a
    2-tap averaging low-pass in the loop: y[i] = g*(s*y[i-P] + (1-s)*y[i-P-1]).
    Because every output depends only on samples >= P ago, we can compute a
    whole block of P samples at once with numpy.  The integer delay gives a
    slightly sharp pitch; we fix tuning exactly by resampling afterwards.
      t60    - seconds to decay 60 dB (sets loop gain g)
      bright - 0..1, low-pass on the excitation (dark thumb .. bright pick)
      pick   - pick position (comb notch), 0..0.5
    """
    period = SR / freq
    P = max(2, int(math.floor(period - 0.5)))
    eff_period = P + (1.0 - stretch)          # averaging filter adds delay
    n_out = N(dur)
    n_src = int(n_out * eff_period / period) + P + 4
    g = 10 ** (-3.0 / (t60 * freq))
    exc = rng.uniform(-1, 1, P)
    # excitation colour: one-pole smoothing (dark) mixed with raw (bright)
    sm = lfilter([1 - 0.85], [1, -0.85], exc)
    exc = bright * exc + (1 - bright) * sm * 2.5
    k = int(pick * P)
    if k > 0:
        exc = exc - np.roll(exc, k) * 0.9
    exc -= exc.mean()
    y = np.zeros(n_src)
    y[:P] = exc
    i = P
    while i < n_src:
        j = min(i + P, n_src)
        prev = y[i - P:j - P]
        prev2 = np.concatenate([[0.0], y[0:j - P - 1]]) if i - P - 1 < 0 else y[i - P - 1:j - P - 1]
        y[i:j] = g * (stretch * prev + (1 - stretch) * prev2)
        i = j
    # retune: read the source at rate eff_period/period (<1 => lower pitch)
    pos = np.arange(n_out) * (eff_period / period)
    out = np.interp(pos, np.arange(n_src), y)
    return out / (np.max(np.abs(out)) + 1e-12)


def glide_read(src: np.ndarray, ratio: np.ndarray) -> np.ndarray:
    """Read `src` at a time-varying rate (pitch multiplier per output sample).
    Used to turn a Karplus-Strong note into a slide-guitar note."""
    pos = np.cumsum(ratio) - ratio[0]
    return np.interp(pos, np.arange(len(src)), src, right=0.0)


def bubble(rng, f0, dur=None, rise=None, amp=1.0) -> np.ndarray:
    """Single bubble 'bloop': a decaying sine whose pitch rises as the bubble
    nears the surface (Minnaert resonance).  Lower f0 = bigger bubble."""
    dur = dur or rng.uniform(0.04, 0.12) * (600.0 / f0) ** 0.5
    rise = rise if rise is not None else rng.uniform(0.6, 2.0)
    n = max(N(dur), 8)
    t = tvec(n)
    f = f0 * (1.0 + rise * t / dur)
    e = np.exp(-t / (dur * 0.35)) * np.minimum(1.0, t / 0.002)
    return amp * np.sin(TWO_PI * np.cumsum(f) / SR) * e


def drop_plink(rng, f0=None) -> np.ndarray:
    """Rain drop / droplet hitting water: tiny click + fast rising bubble."""
    f0 = f0 or rng.uniform(1200, 4500)
    b = bubble(rng, f0, dur=rng.uniform(0.012, 0.035), rise=rng.uniform(0.5, 1.5))
    n = len(b)
    click = hp(white(n, rng), 2500) * decay(n, 0.0012) * rng.uniform(0.2, 0.6)
    return b + click


def stick_slip(n, rng, rate, jitter=0.15, sharp=0.002) -> np.ndarray:
    """Friction excitation: a train of little slip-impulses whose rate follows
    `rate` (Hz, array) with random jitter.  Fed into resonators it gives
    creaks (wood) and scrapes/groans (metal hulls)."""
    rate = np.broadcast_to(np.asarray(rate, float), (n,))
    jit = 1.0 + jitter * smooth_rand(n, rng, 30)
    ph = np.cumsum(rate * jit) / SR
    idx = np.nonzero(np.diff(np.floor(ph)) > 0)[0] + 1
    x = np.zeros(n)
    x[idx] = rng.uniform(0.5, 1.0, len(idx)) * np.sign(rng.uniform(-0.3, 1, len(idx)))
    # each slip is a tiny decaying burst rather than a single sample
    k = max(4, N(sharp * 4))
    kern = np.exp(-np.arange(k) / (sharp * SR)) * rng.uniform(-1, 1, k)
    return np.convolve(x, kern)[:n]


def bowed(freq, dur, rng, attack=1.0, release=1.5, vib=0.004, bright=1800.0) -> np.ndarray:
    """Cello-ish bowed tone: band-limited saw with drift + delayed vibrato +
    bow-pressure flutter, through a set of body resonances, plus bow noise."""
    n = N(dur)
    t = tvec(n)
    drift = 1.0 + 0.002 * smooth_rand(n, rng, 0.5)
    vibr = 1.0 + vib * np.sin(TWO_PI * rng.uniform(4.5, 5.5) * t) * np.minimum(1.0, t / 1.5)
    s = saw(freq * drift * vibr, n, rng.uniform())
    s *= 1.0 + 0.1 * smooth_rand(n, rng, 9)
    body = resonators(s, [(280, 2.0, 1.0), (520, 2.5, 0.8), (1100, 2.5, 0.45), (2400, 2.0, 0.2)])
    body += 0.35 * lp(s, bright)
    bow_noise = bp(white(n, rng), min(freq * 6, 6000), 1.2) * 0.04
    return (body + bow_noise) * swell(n, attack, release)


def bowed_metal(dur, base, rng) -> np.ndarray:
    """Bowed sheet-metal / saw screech: inharmonic partials that shimmer with
    slowly varying amplitudes and a raspy friction modulation."""
    n = N(dur)
    t = tvec(n)
    bend = 1.0 + 0.012 * smooth_rand(n, rng, 0.4)
    fric = 1.0 + 0.45 * smooth_rand(n, rng, 22)
    out = np.zeros(n)
    for i, r in enumerate([1.0, 1.47, 2.09, 2.76, 3.83, 5.12]):
        amp = (0.6 + 0.4 * smooth_rand(n, rng, 0.8)) / (1 + 0.7 * i)
        out += amp * np.sin(TWO_PI * np.cumsum(base * r * bend) / SR + rng.uniform(0, TWO_PI))
    out *= fric
    out += 0.05 * hp(white(n, rng), 2500) * fric
    return out * swell(n, dur * 0.35, dur * 0.4)


def taiko(rng, f=70.0, vel=1.0, tau=0.35) -> np.ndarray:
    """Big low drum: pitch-dropping membrane modes + skin slap."""
    n = N(tau * 3.5)
    t = tvec(n)
    fs = f * (1.0 + 0.6 * np.exp(-t / 0.02))
    body = (np.sin(TWO_PI * np.cumsum(fs) / SR) * np.exp(-t / tau)
            + 0.4 * np.sin(TWO_PI * np.cumsum(fs * 1.52) / SR) * np.exp(-t / (tau * 0.4))
            + 0.2 * np.sin(TWO_PI * np.cumsum(fs * 2.31) / SR) * np.exp(-t / (tau * 0.25)))
    skin = lp(white(n, rng), 900) * decay(n, 0.018) * 0.7 + bp(white(n, rng), 250, 1.0) * decay(n, 0.05) * 0.5
    return vel * softclip(body + skin, 1.3)


# ---- creature voice -----------------------------------------------------------

VOWEL_CLOSED = np.array([300.0, 870.0, 2240.0])   # "oo"
VOWEL_OPEN = np.array([730.0, 1090.0, 2440.0])    # "ah"


def creature_voice(n, rng, f0, amp, openness=0.5, rough=0.15, sub=0.5, scale=0.45,
                   breath=0.5, scream=None, scream_f=None, wet=0.4) -> np.ndarray:
    """The Miremaw's voice.  Every argument may be a per-sample array.

    Layers:
      1. glottal source: band-limited saw at f0 with heavy random jitter
         (rough) and period-doubling subharmonics (sub) - the 'gravel'.
      2. vocal tract: 3 formant band-passes morphing between "oo" and "ah"
         (openness), scaled down by `scale` for a gigantic throat, plus a chest
         resonance.
      3. breath: pink noise through the same formants.
      4. scream: a higher saw with vibrato through high formants, distorted -
         the 'pitched-down scream' that makes it disturbing.
      5. wetness: gurgling amplitude modulation + a modulated short delay
         (flanged, liquid throat) + bubbles.
    """
    t = tvec(n)
    f0 = np.broadcast_to(np.asarray(f0, float), (n,))
    amp = np.broadcast_to(np.asarray(amp, float), (n,))
    openness = np.broadcast_to(np.asarray(openness, float), (n,))
    f = f0 * (1 + rough * smooth_rand(n, rng, 35)) * (1 + 0.5 * rough * smooth_rand(n, rng, 6))
    src = saw(f, n)
    half = np.sign(np.sin(np.pi * np.cumsum(f) / SR))          # f0/2 square
    src *= 1.0 + sub * 0.6 * half                               # subharmonic
    src *= 1.0 + 0.7 * rough * smooth_rand(n, rng, 55)          # vocal fry rattle
    fr = VOWEL_CLOSED[None, :] + openness[:, None] * (VOWEL_OPEN - VOWEL_CLOSED)[None, :]
    fr *= scale
    breath_src = colored(n, rng, -1.0)
    voice = 0.5 * lp(src, 150)                                  # chest
    for k, (q, g) in enumerate([(4.0, 1.0), (5.0, 0.6), (6.0, 0.3)]):
        voice += g * tv_filter(src, "bp", fr[:, k], q)
        voice += breath * g * 0.8 * tv_filter(breath_src, "bp", fr[:, k], 2.0)
    voice = softclip(voice / (np.std(voice) + 1e-9) * 0.6, 1.8)  # throat distortion
    if scream is not None:
        sf = np.broadcast_to(np.asarray(scream_f, float), (n,))
        sf = sf * (1 + 0.02 * np.sin(TWO_PI * 6.5 * t) + 0.04 * smooth_rand(n, rng, 20))
        sc = saw(sf, n) * (1 + 0.5 * smooth_rand(n, rng, 40))
        sc = resonators(sc, [(sf.mean() * 2.1, 5, 1.0), (1500, 6, 0.6), (2800, 6, 0.35), (3900, 5, 0.2)])
        sc = softclip(sc / (np.std(sc) + 1e-9) * 0.8, 3.0)
        voice = voice + np.broadcast_to(np.asarray(scream, float), (n,)) * sc
    # wet throat: gurgle AM + flanged short delay
    gurgle = 1.0 - wet * 0.55 * (0.5 + 0.5 * smooth_rand(n, rng, 13)) ** 2
    voice = voice * gurgle
    voice = voice + 0.6 * wet * vdelay(voice, 0.004 + 0.003 * smooth_rand(n, rng, 3))
    out = voice * amp
    # bubbles in the throat while it is loud
    nb = int(wet * n / SR * 18)
    for _ in range(nb):
        i = rng.integers(0, n)
        if amp[i] > 0.15:
            place(out, bubble(rng, rng.uniform(90, 420)), i / SR, gain=0.5 * wet * amp[i])
    return out


# =============================================================================
# 5. Reusable ambience layers (all loop-safe: periodic over n samples)
# =============================================================================

def layer_wind(n, rng, strength=1.0) -> np.ndarray:
    """Soft wind through trees: two pink-noise bands faded by slow gusts, plus
    a leaf rustle that only shows up on the stronger gusts."""
    gust = (0.5 + 0.5 * smooth_rand(n, rng, 0.12)) ** 1.5
    base = colored(n, rng, -1.0)
    low = lp(base, 320, circ=True)
    mid = bp(base, 750, 0.8, circ=True)
    leaves = hp(white(n, rng), 2800, circ=True) * (0.5 + 0.5 * smooth_rand(n, rng, 9)) ** 2
    out = low * (0.35 + 0.65 * gust) + 0.6 * mid * gust ** 2 + 0.25 * leaves * gust ** 3
    return strength * out


def bird_call(rng) -> np.ndarray:
    """One random bird vocalisation: whistle, trill, chip, warble or a dove-like coo."""
    kind = rng.choice(["whistle", "whistle", "trill", "trill", "chip", "warble", "coo"])
    parts = []
    if kind == "whistle":
        fb = rng.uniform(2000, 3800)
        for _ in range(rng.integers(2, 5)):
            d = rng.uniform(0.12, 0.32)
            n = N(d)
            t = tvec(n)
            f0 = fb * rng.uniform(0.85, 1.2)
            f1 = f0 * rng.uniform(0.75, 1.3)
            f = (f0 + (f1 - f0) * (t / d) ** rng.uniform(0.5, 2.0)) * (1 + 0.01 * np.sin(TWO_PI * 30 * t))
            parts += [(sine(f, n) + 0.12 * sine(2 * f, n)) * np.sin(np.pi * t / d) ** 1.5,
                      np.zeros(N(rng.uniform(0.04, 0.15)))]
        return np.concatenate(parts)
    if kind == "trill":
        cnt, rate = rng.integers(8, 22), rng.uniform(12, 22)
        fh = rng.uniform(3500, 6000)
        fl = fh * rng.uniform(0.6, 0.8)
        buf = np.zeros(N(cnt / rate + 0.06))
        for k in range(cnt):
            d = 0.035
            n = N(d)
            t = tvec(n)
            ch = sine(fh + (fl - fh) * t / d, n) * np.sin(np.pi * t / d) ** 2
            place(buf, ch, k / rate, gain=np.sin(np.pi * (k + 0.5) / cnt) ** 0.5)
        return buf
    if kind == "chip":
        for _ in range(rng.integers(1, 4)):
            d = rng.uniform(0.04, 0.06)
            n = N(d)
            t = tvec(n)
            f0 = rng.uniform(4500, 6500)
            parts += [sine(f0 * (1 - 0.4 * t / d), n) * np.sin(np.pi * t / d), np.zeros(N(rng.uniform(0.15, 0.3)))]
        return np.concatenate(parts)
    if kind == "warble":
        d = rng.uniform(0.5, 0.9)
        n = N(d)
        t = tvec(n)
        f = rng.uniform(2500, 3500) + 400 * np.sin(TWO_PI * rng.uniform(18, 30) * t) + 300 * smooth_rand(n, rng, 10)
        return sine(f, n) * np.sin(np.pi * t / d) ** 0.8
    # coo: dove/owl-like low soft hoots
    fb = rng.uniform(500, 650)
    for k in range(rng.integers(3, 5)):
        d = rng.uniform(0.3, 0.55)
        n = N(d)
        t = tvec(n)
        f = fb * (1 + 0.06 * np.sin(np.pi * t / d) - 0.05 * (t / d) ** 2)
        s = sine(f, n) + 0.25 * sine(2 * f, n) + 0.08 * sine(3 * f, n)
        parts += [s * swell(n, 0.06, 0.15), np.zeros(N(rng.uniform(0.12, 0.35)))]
    return np.concatenate(parts) * 0.8


def layer_birds(n, rng, count) -> np.ndarray:
    """Sparse distant birds placed randomly around the loop, each with its own
    distance (gain + low-pass), then given some forest reverb."""
    out = np.zeros(n)
    for _ in range(count):
        c = bird_call(rng)
        dist = rng.uniform(0.0, 1.0)
        c = lp(c, 9000 - 5500 * dist)
        place(out, c, rng.uniform(0, n / SR), gain=0.5 * (1 - 0.75 * dist), wrap=True)
    return reverb(out, rng, t60=1.6, wet=0.5, damp_hz=3000, circ=True)


def layer_cicadas(n, rng, voices=6) -> np.ndarray:
    """Cicada chorus: band-limited noise gated by a fast pulse train (the
    tymbal buzz) and slowly swelling in and out - the characteristic pulsing."""
    dur = n / SR
    t = tvec(n)
    out = np.zeros(n)
    for _ in range(voices):
        fc = rng.uniform(3800, 7000)
        nz = band_noise(n, rng, fc * 0.82, fc * 1.22)
        rate = qf(rng.uniform(70, 180), dur)
        pulses = (0.5 + 0.5 * np.sin(TWO_PI * rate * t + rng.uniform(0, TWO_PI))) ** rng.uniform(3, 8)
        sw = (0.5 + 0.5 * np.sin(TWO_PI * qf(rng.uniform(0.1, 0.3), dur) * t + rng.uniform(0, TWO_PI))) ** 2
        sw = 0.12 + 0.88 * sw
        flutter = 1.0 + 0.2 * smooth_rand(n, rng, 6)
        out += nz * pulses * sw * flutter * rng.uniform(0.4, 1.0)
    hum = band_noise(n, rng, 4800, 6400) * (1 + 0.15 * smooth_rand(n, rng, 2))   # dense far background
    return out + 0.25 * hum


def layer_crickets(n, rng, count=10) -> np.ndarray:
    """Field crickets: each one repeats a short chirp (3-5 pure-tone pulses) at
    its own steady interval; the interval is chosen to fit the loop exactly."""
    dur = n / SR
    out = np.zeros(n)
    for _ in range(count):
        f = rng.uniform(3600, 5200)
        syl, syl_rate = rng.integers(3, 6), rng.uniform(25, 40)
        one = np.zeros(N(syl / syl_rate + 0.02))
        for s in range(syl):
            m = N(0.6 / syl_rate)
            tone = np.sin(TWO_PI * f * tvec(m) + rng.uniform(0, TWO_PI)) * np.hanning(m)
            place(one, tone, s / syl_rate)
        period = dur / max(1, round(dur / rng.uniform(0.35, 0.9)))
        gain = rng.uniform(0.15, 1.0)
        one = lp(one, 9000 - 4000 * (1 - gain))
        start = rng.uniform(0, period)
        k = 0
        while start + k * period < dur:
            place(out, one, start + k * period + rng.normal(0, 0.004),
                  gain=gain * (1 + 0.15 * rng.standard_normal()), wrap=True)
            k += 1
    return out


def frog_bull(rng) -> np.ndarray:
    """Bullfrog 'jug-o-rum': 1-3 low buzzy croaks through throat formants."""
    parts = []
    for _ in range(rng.integers(1, 4)):
        d = rng.uniform(0.35, 0.7)
        n = N(d)
        t = tvec(n)
        f0 = rng.uniform(80, 115) * (1 - 0.12 * t / d) * (1 + 0.04 * smooth_rand(n, rng, 20))
        s = saw(f0, n) * (0.6 + 0.4 * np.abs(np.sin(TWO_PI * rng.uniform(8, 14) * t)))
        s = resonators(s, [(220, 3, 1.0), (480, 5, 0.6), (1000, 4, 0.2)]) + 0.3 * lp(s, 300)
        e = swell(n, 0.05, 0.12) * (0.7 + 0.3 * np.sin(np.pi * t / d))
        parts += [softclip(norm(s) * e, 1.8), np.zeros(N(rng.uniform(0.08, 0.25)))]
    return np.concatenate(parts)


def frog_green(rng) -> np.ndarray:
    """Green frog 'gunk' - like a loose banjo string: a dark low pluck."""
    x = ks_pluck(rng.uniform(170, 280), 0.35, rng, t60=0.25, bright=0.3)
    return bp(x, 420, 1.5) + 0.4 * x


def frog_peeper(rng) -> np.ndarray:
    """Spring peeper: short, rising, piercing whistle."""
    d = rng.uniform(0.08, 0.13)
    n = N(d)
    t = tvec(n)
    f0 = rng.uniform(2500, 2900)
    f = f0 * (1 + 0.14 * (t / d))
    return (sine(f, n) + 0.1 * sine(2 * f, n)) * np.sin(np.pi * t / d) ** 1.2


def frog_trill(rng) -> np.ndarray:
    """Tree-frog trill: a rapid run of short tonal pulses."""
    rate, d = rng.uniform(18, 35), rng.uniform(0.4, 1.0)
    f = rng.uniform(1700, 2400)
    buf = np.zeros(N(d + 0.05))
    m = N(0.015)
    pulse = (np.sin(TWO_PI * f * tvec(m)) + 0.3 * np.sin(TWO_PI * 2 * f * tvec(m))) * np.hanning(m)
    for k in range(int(d * rate)):
        place(buf, pulse, k / rate, gain=0.7 + 0.3 * math.sin(math.pi * k / (d * rate)))
    return buf


def frog_chorus(rng) -> np.ndarray:
    """Chorus frog 'crrreeek' - like running a thumb over a comb: accelerating clicks."""
    cnt = rng.integers(12, 20)
    d = rng.uniform(0.4, 0.6)
    buf = np.zeros(N(d + 0.03))
    f = rng.uniform(2200, 3000)
    for k in range(cnt):
        m = N(0.006)
        clk = (np.sin(TWO_PI * f * tvec(m)) + bp(white(m, rng), 2500, 2)) * decay(m, 0.0015)
        place(buf, clk, d * (k / cnt) ** 0.7)
    return buf


def layer_frogs(n, rng, density=1.0, bull=True) -> np.ndarray:
    """Frog chorus: random bullfrogs / green frogs / trills / chorus frogs, plus
    several peepers each repeating at its own rate in on/off bouts."""
    dur = n / SR
    out = np.zeros(n)

    def put(ev, near=0.6):
        dist = rng.uniform(0, 1) * (1 - near * 0.5)
        ev = lp(ev, 8000 - 6000 * dist)
        place(out, ev, rng.uniform(0, dur), gain=1 - 0.8 * dist, wrap=True)

    if bull:
        for _ in range(int(dur * 0.22 * density) + 1):
            put(frog_bull(rng) * 1.1)
    for _ in range(int(dur * 0.15 * density)):
        put(frog_green(rng) * 0.7)
    for _ in range(int(dur * 0.3 * density)):
        put(frog_trill(rng) * 0.35)
    for _ in range(int(dur * 0.2 * density)):
        put(frog_chorus(rng) * 0.4)
    for _ in range(int(5 * density)):           # peepers
        period = rng.uniform(0.7, 1.4)
        bout_rate = qf(rng.uniform(0.05, 0.15), dur)
        g = rng.uniform(0.1, 0.35)
        ph = rng.uniform(0, TWO_PI)
        peep = lp(frog_peeper(rng), 7000)
        tt = rng.uniform(0, period)
        while tt < dur:
            bout = max(0.0, math.sin(TWO_PI * bout_rate * tt + ph))
            if bout > 0.05:
                place(out, peep, tt, gain=g * bout, wrap=True)
            tt += period * rng.uniform(0.95, 1.05)
    return out


def owl_hoots(rng) -> np.ndarray:
    """Barred-owl-ish series of 3-5 soft low hoots, last one drooping."""
    parts = []
    f0 = rng.uniform(330, 420)
    cnt = rng.integers(3, 6)
    for k in range(cnt):
        last = k == cnt - 1
        d = rng.uniform(0.25, 0.4) * (1.8 if last else 1.0)
        n = N(d)
        t = tvec(n)
        x = t / d
        f = f0 * (1 + 0.03 * np.sin(np.pi * x) - (0.15 if last else 0.06) * x ** 2)
        s = sine(f, n) + 0.22 * sine(2 * f, n)
        s += 0.15 * bp(white(n, rng), f0, 3)
        parts += [s * swell(n, 0.05, 0.12), np.zeros(N(rng.uniform(0.15, 0.35)))]
    return np.concatenate(parts)


def water_lap_event(rng, size=1.0) -> np.ndarray:
    """One small wave meeting a wooden hull / dock post: a low-passed swell, a
    soft hollow knock, then a little gurgle and trickle."""
    d = rng.uniform(1.4, 2.2)
    n = N(d)
    rise = rng.uniform(0.2, 0.45)
    e = env(n, [(0, 0), (rise, 1.0), (rise + 0.05, 0.8), (d, 0)]) ** 1.5
    swish = tv_filter(colored(n, rng, -1), "lp", 400 + 900 * e, 0.7) * e
    out = swish
    knock_n = N(0.3)
    knock = resonators(white(knock_n, rng) * decay(knock_n, 0.006),
                       [(95, 8, 1.0), (180, 9, 0.6), (330, 7, 0.3)]) * 2.5
    place(out, knock, rise, gain=rng.uniform(0.3, 0.8))
    slap = bp(white(N(0.12), rng), rng.uniform(700, 1400), 1.2) * decay(N(0.12), 0.02)
    place(out, slap, rise, gain=0.6)
    for _ in range(rng.integers(3, 9)):   # gurgle + trickle
        place(out, bubble(rng, rng.uniform(300, 1100)), rise + rng.uniform(0.05, 0.8), gain=rng.uniform(0.05, 0.2))
    for _ in range(rng.integers(2, 6)):
        place(out, drop_plink(rng), rise + rng.uniform(0.1, 1.0), gain=rng.uniform(0.03, 0.1))
    return out * size


def thunder_rumble(rng, dur, crack=False) -> np.ndarray:
    """Rolling thunder: several low-passed brown-noise bursts at random times
    with decreasing strength (different parts of the bolt arriving from
    different distances).  crack=True adds the close-strike ripping crack."""
    n = N(dur)
    out = np.zeros(n)
    brown = colored(n, rng, -1.5)   # a bit brighter than true brown so small speakers hear it
    t0 = 0.15 if crack else rng.uniform(0.1, 0.4)
    times = sorted(t0 + rng.exponential(0.9, rng.integers(6, 11)))
    for k, tt in enumerate(times):
        if tt > dur * 0.7:
            continue
        a, dcy = rng.uniform(0.08, 0.4), rng.uniform(0.5, 1.6)
        e = env(n, [(0, 0), (tt, 0), (tt + a, 1.0), (tt + a + dcy * 3, 0), (dur + 1, 0)]) ** 2
        cut = rng.uniform(250, 700)
        out += lp(brown, cut) * e * (0.85 ** k) * rng.uniform(0.6, 1.0)
    tail = env(n, [(0, 0), (t0, 0), (t0 + 0.5, 0.5), (dur, 0)]) ** 1.5
    out += 0.5 * lp(brown, 160) * tail
    if crack:
        c = np.zeros(n)
        m = N(0.45)
        tt = tvec(m)
        dens = np.exp(-tt / 0.12)
        imp = (rng.uniform(0, 1, m) < dens * 0.08) * rng.uniform(-1, 1, m)
        rip = bp(imp, 2200, 0.6) * 6 + hp(white(m, rng), 600) * decay(m, 0.012) * 3
        place(c, softclip(rip, 2.0), 0.02)
        boom_n = N(1.6)
        bt = tvec(boom_n)
        boom = np.sin(TWO_PI * np.cumsum(50 * np.exp(-bt / 0.6) + 25) / SR) * decay(boom_n, 0.5, 0.004)
        boom += lp(white(boom_n, rng), 150, stages=2) * decay(boom_n, 0.4, 0.01) * 3
        place(c, boom, 0.1)
        out = norm(out) + 0.9 * norm(c)
    return out


# =============================================================================
# 6. The sound registry
# =============================================================================
# Each @sound function receives (n, rng) and returns n samples (it may return a
# different length; it is fit() to n).  `loop=True` marks seamless loops.
# `peak_db` is the normalisation target.  `desc` goes into README.md.

SOUNDS: list[dict] = []


def sound(name, dur, loop=False, peak_db=-1.0, desc=""):
    def deco(fn):
        SOUNDS.append(dict(name=name, dur=dur, loop=loop, peak_db=peak_db, fn=fn, desc=desc))
        return fn
    return deco


# ----------------------------------------------------------------- ambiences --

@sound("amb_swamp_day.wav", 40, loop=True, peak_db=-3,
       desc="Day swamp bed: wind in trees, sparse distant birds, soft insect hum, occasional frogs, gentle water.")
def amb_swamp_day(n, rng):
    wind = layer_wind(n, rng, 1.0)
    birds = layer_birds(n, rng, count=16)
    insects = 0.12 * hp(layer_cicadas(n, rng, voices=3), 3000, circ=True)
    frogs = layer_frogs(n, rng, density=0.25)
    frogs = reverb(lp(frogs, 2500, circ=True), rng, t60=1.5, wet=0.6, circ=True)
    water = lp(colored(n, rng, -1), 450, circ=True) * (0.6 + 0.4 * smooth_rand(n, rng, 0.3))
    laps = np.zeros(n)
    for k in range(10):
        place(laps, water_lap_event(rng, 0.5), k * 4.0 + rng.uniform(0, 2), wrap=True)
    return 0.55 * norm(wind) + 0.5 * norm(birds) + 0.25 * norm(insects) + 0.3 * norm(frogs) \
        + 0.12 * norm(water) + 0.2 * norm(laps)


@sound("amb_swamp_night.wav", 40, loop=True, peak_db=-3,
       desc="Night swamp bed: pulsing cicada/cricket chorus, many frogs, distant owl hoots, faint wind.")
def amb_swamp_night(n, rng):
    cic = layer_cicadas(n, rng, voices=7)
    cri = layer_crickets(n, rng, count=12)
    frogs = layer_frogs(n, rng, density=1.4)
    owls = np.zeros(n)
    for k in range(3):
        o = lp(owl_hoots(rng), 1800)
        place(owls, o, k * 13.0 + rng.uniform(0, 8), gain=rng.uniform(0.5, 1.0), wrap=True)
    owls = reverb(owls, rng, t60=2.5, wet=0.9, dry=0.4, damp_hz=1500, circ=True)
    wind = layer_wind(n, rng, 1.0)
    insects = reverb(0.6 * norm(cic) + 0.5 * norm(cri), rng, t60=1.2, wet=0.35, circ=True)
    frogs = reverb(frogs, rng, t60=1.4, wet=0.35, circ=True)
    return 0.45 * norm(insects) + 0.6 * norm(frogs) + 0.3 * norm(owls) + 0.18 * norm(wind)


@sound("amb_insects.wav", 20, loop=True, peak_db=-3,
       desc="Insect layer alone (cicadas + crickets) - mute it for 'sudden silence'.")
def amb_insects(n, rng):
    cic = layer_cicadas(n, rng, voices=6)
    cri = layer_crickets(n, rng, count=9)
    x = 0.65 * norm(cic) + 0.5 * norm(cri)
    return reverb(x, rng, t60=0.9, wet=0.25, circ=True)


@sound("amb_frogs.wav", 20, loop=True, peak_db=-3,
       desc="Frog chorus alone (bullfrogs, peepers, trills) - mute it for 'sudden silence'.")
def amb_frogs(n, rng):
    return reverb(layer_frogs(n, rng, density=1.6), rng, t60=1.3, wet=0.35, circ=True)


@sound("amb_rain.wav", 20, loop=True, peak_db=-3,
       desc="Steady rain on water and leaves.")
def amb_rain(n, rng):
    dur = n / SR
    sheet = band_noise(n, rng, 500, 9000) * (1 + 0.15 * smooth_rand(n, rng, 0.25))
    sheet = lp(sheet, 6000, circ=True)
    low = lp(colored(n, rng, -2), 300, circ=True)
    drops = np.zeros(n)
    for _ in range(int(dur * 140)):                  # drops on the water surface
        place(drops, drop_plink(rng), rng.uniform(0, dur), gain=rng.uniform(0.05, 0.4) ** 1.5, wrap=True)
    leaves = np.zeros(n)
    m = N(0.02)
    for _ in range(int(dur * 70)):                   # drops on leaves
        tick = bp(white(m, rng), rng.uniform(1200, 4500), 1.5) * decay(m, 0.004)
        place(leaves, tick, rng.uniform(0, dur), gain=rng.uniform(0.05, 0.5), wrap=True)
    for _ in range(int(dur * 1.2)):                  # fat drips from branches
        place(drops, bubble(rng, rng.uniform(500, 1100), rise=1.2), rng.uniform(0, dur), gain=rng.uniform(0.3, 0.6), wrap=True)
    x = 0.5 * norm(sheet) + 0.35 * norm(low) + 0.45 * norm(drops) + 0.3 * norm(leaves)
    return reverb(x, rng, t60=1.0, wet=0.25, circ=True)


@sound("water_lap.wav", 12, loop=True, peak_db=-3,
       desc="Gentle water lapping against a wooden hull / dock.")
def water_lap(n, rng):
    dur = n / SR
    out = 0.12 * lp(colored(n, rng, -1), 500, circ=True)
    tt = rng.uniform(0, 0.5)
    while tt < dur:
        place(out, water_lap_event(rng, rng.uniform(0.6, 1.0)), tt, wrap=True)
        tt += rng.uniform(1.4, 2.3)
    return reverb(out, rng, t60=0.6, wet=0.2, circ=True)


# --------------------------------------------------------------------- boat ----

def engine_pulse(rng, strength=1.0, f_thump=48.0) -> np.ndarray:
    """One diesel cylinder firing: low thump + exhaust puff + bark + knock."""
    n = N(0.18)
    t = tvec(n)
    f = f_thump * (1 + 0.5 * np.exp(-t / 0.01))
    thump = np.sin(TWO_PI * np.cumsum(f) / SR) * decay(n, 0.035, 0.002) * 0.6
    exhaust = lp(white(n, rng), 450, stages=2) * decay(n, 0.03, 0.003) * 1.8
    bark = bp(white(n, rng), 800, 1.0) * decay(n, 0.015) * 0.9
    knock = bp(white(n, rng), rng.uniform(1700, 2300), 5) * decay(n, 0.004) * 1.4
    knock = fit(np.concatenate([np.zeros(N(0.003)), knock]), n)   # combustion knock a hair later
    return strength * (thump + exhaust + bark + knock)


def engine_mechanics(pulses: np.ndarray, rng, n, rate, circ) -> np.ndarray:
    """What turns a puff train into an old engine: sheet-metal panels ringing
    with each firing, valve-train ticks at 2x firing rate, loose rattle."""
    panel = resonators(pulses, [(180, 12, 1.0), (262, 14, 0.8), (410, 12, 0.6),
                                (533, 15, 0.5), (790, 12, 0.35), (1210, 10, 0.2)], circ=circ)
    t = tvec(n)
    rattle_env = (0.5 + 0.5 * np.cos(TWO_PI * rate * t - 0.6)) ** 10
    rattle = bp(white(n, rng), 650, 2, circ=circ) * rattle_env + 0.5 * bp(white(n, rng), 1600, 3, circ=circ) * rattle_env
    return 0.6 * panel + 0.35 * rattle


@sound("boat_engine.wav", 4, loop=True, peak_db=-2,
       desc="Old twin-cylinder diesel idle chug (~10 firings/s) - pitch-shift with throttle.")
def boat_engine(n, rng):
    dur = n / SR
    rate = 10.0
    cnt = int(round(dur * rate))                     # exactly 40 firings per loop
    pulses = np.zeros(n)
    for k in range(cnt):
        s = (1.0 if k % 2 == 0 else 0.78) * rng.uniform(0.9, 1.1)   # uneven twin
        place(pulses, engine_pulse(rng, s), k / rate + rng.normal(0, 0.0015), wrap=True)
    ticks = np.zeros(n)
    for k in range(cnt * 2):
        place(ticks, metal_hit(rng, rng.uniform(2800, 3400), 0.03, 0.004), k / (2 * rate) + 0.027,
              gain=0.08 * rng.uniform(0.6, 1.0), wrap=True)
    x = pulses + engine_mechanics(pulses, rng, n, rate, True) + ticks
    x = softclip(norm(hp(x, 35, circ=True)) * 1.6, 1.0)
    return lp(x, 4500, circ=True)


@sound("boat_engine_start.wav", 2.5, peak_db=-2,
       desc="Diesel engine start: starter crank, two coughs, catch and settle to idle.")
def boat_engine_start(n, rng):
    t = tvec(n)
    out = np.zeros(n)
    # starter motor: whining saw that sags on each compression stroke
    crank_end = 1.3
    comp_rate = 4.5 + 1.0 * t / crank_end
    comp = (0.5 + 0.5 * np.sin(TWO_PI * np.cumsum(comp_rate) / SR)) ** 3
    sf = 115 * (1 - 0.3 * comp) * np.where(t < crank_end, 1.0, np.exp(-(t - crank_end) / 0.08))
    starter = saw(sf, n) + 0.5 * square(sf * 2, n)
    starter = bp(starter, 700, 0.8) + 0.4 * lp(starter, 250)
    st_env = env(n, [(0, 0), (0.05, 1), (crank_end, 1), (crank_end + 0.25, 0)])
    out += 0.45 * starter * st_env * (0.6 + 0.4 * (1 - comp))
    # the heavy crankshaft clunking over each compression
    thud = lp(white(n, rng), 120, stages=2) * comp * st_env
    out += 0.8 * thud
    # coughs: single strong firings + smoky exhaust puff
    for tc, s in [(0.62, 1.2), (1.02, 1.5)]:
        place(out, engine_pulse(rng, s, 44), tc)
        puff = lp(white(N(0.3), rng), 600) * decay(N(0.3), 0.08, 0.005)
        place(out, puff, tc, gain=0.8)
    # catch: firing rate accelerates to 14/s then settles to idle 10/s
    rate = np.interp(t, [0, 1.25, 1.7, 2.3, 2.5], [0, 6, 14, 10, 10])
    ph = np.cumsum(rate) / SR
    fires = np.nonzero(np.diff(np.floor(ph)) > 0)[0] + 1
    pulses = np.zeros(n)
    for k, i in enumerate(fires):
        if t[i] < 1.22:
            continue
        s = (1.0 if k % 2 == 0 else 0.8) * rng.uniform(0.9, 1.1) * (1.4 if t[i] < 1.8 else 1.0)
        place(pulses, engine_pulse(rng, s), t[i])
    out += pulses + engine_mechanics(pulses, rng, n, 10.0, False)
    x = softclip(norm(hp(out, 35)) * 1.6, 1.0)
    return lp(x, 4500)


@sound("boat_horn.wav", 2.2, peak_db=-1,
       desc="Old riverboat air horn: two detuned low tones with a breathy onset.")
def boat_horn(n, rng):
    t = tvec(n)
    hold = 1.55
    onset = smoothstep(t / 0.18)
    sag = np.where(t > hold, 1 - 0.035 * smoothstep((t - hold) / 0.4), 1.0)
    amp = smoothstep(t / 0.12) * np.where(t > hold, np.exp(-(t - hold) / 0.12), 1.0)
    tone = np.zeros(n)
    for f, g in [(98.0, 1.0), (116.54 * 1.006, 0.85), (98.0 * 1.003, 0.4)]:
        f_t = f * (0.92 + 0.08 * onset) * sag * (1 + 0.003 * smooth_rand(n, rng, 5))
        tone += g * (saw(f_t, n, rng.uniform()) + 0.35 * square(f_t, n))
    brass = resonators(tone, [(480, 1.2, 1.0), (1150, 2.0, 0.7), (2300, 2.5, 0.3)]) + 0.4 * lp(tone, 300)
    brass = softclip(norm(brass) * 2.0, 1.0) * amp
    breath = bp(colored(n, rng, -1), 900, 0.7) * env(n, [(0, 0), (0.03, 1), (0.25, 0.25), (hold, 0.15), (hold + 0.2, 0)])
    breath += 0.3 * hp(white(n, rng), 3000) * env(n, [(0, 0), (0.02, 1), (0.15, 0.1), (hold, 0.1), (hold + 0.3, 0)])
    x = norm(brass) + 0.35 * norm(breath)
    x = echo(x, 0.42, 0.3, 3, 1500)                   # slap off the far tree line
    return reverb(x, rng, t60=2.2, wet=0.35, damp_hz=2500)


@sound("wake_splash.wav", 6, loop=True, peak_db=-3,
       desc="Bow water rush / hull moving through water.")
def wake_splash(n, rng):
    dur = n / SR
    base = colored(n, rng, -1)
    turb = 0.6 + 0.4 * smooth_rand(n, rng, 1.5)
    rush = bp(base, 1100, 0.5, circ=True) * turb
    low = lp(colored(n, rng, -2), 250, circ=True) * (0.7 + 0.3 * smooth_rand(n, rng, 0.8))
    spray = hp(white(n, rng), 5000, circ=True) * (0.5 + 0.5 * smooth_rand(n, rng, 3)) ** 2
    grains = np.zeros(n)
    for _ in range(int(dur * 22)):
        m = N(rng.uniform(0.03, 0.09))
        g = bp(white(m, rng), rng.uniform(700, 3000), 1.2) * np.hanning(m)
        place(grains, g, rng.uniform(0, dur), gain=rng.uniform(0.2, 1.0), wrap=True)
    for _ in range(3):                               # bow slaps into small waves
        m = N(0.25)
        slap = lp(white(m, rng), 400) * decay(m, 0.05, 0.005)
        place(grains, slap, rng.uniform(0, dur), gain=2.0, wrap=True)
    x = 0.6 * norm(rush) + 0.5 * norm(low) + 0.2 * norm(spray) + 0.35 * norm(grains)
    return reverb(x, rng, t60=0.5, wet=0.15, circ=True)


@sound("hull_hit.wav", 1.5, peak_db=-1,
       desc="Heavy impact on the steel/wood hull with a creaky metallic groan tail.")
def hull_hit(n, rng):
    out = np.zeros(n)
    t = tvec(n)
    thump = np.sin(TWO_PI * np.cumsum(55 * (1 + 0.8 * np.exp(-t / 0.02))) / SR) * decay(n, 0.22, 0.002)
    out += 1.2 * thump
    out += lp(white(n, rng), 300, stages=2) * decay(n, 0.06, 0.002) * 3
    out += bp(white(n, rng), 1200, 1.0) * decay(n, 0.03) * 0.6                 # wood crack
    modes = [97, 143, 211, 298, 377, 512, 689, 931, 1240, 1610]
    out += 0.5 * modal(1.5, [m * rng.uniform(0.98, 1.02) for m in modes],
                       [rng.uniform(0.2, 1.1) for _ in modes], [1 / (1 + 0.25 * i) for i in range(len(modes))], rng)
    # the groan: stick-slip friction as the hull flexes back
    gn = N(1.2)
    rate = np.interp(tvec(gn), [0, 0.3, 0.7, 1.2], [35, 55, 40, 28])
    grn = resonators(stick_slip(gn, rng, rate, 0.25), [(180, 8, 1.0), (330, 9, 0.8), (520, 8, 0.6), (760, 7, 0.35)])
    grn *= swell(gn, 0.25, 0.5)
    place(out, norm(grn) * 0.45, 0.22)
    out = softclip(norm(out) * 1.5, 1.0)
    return reverb(out, rng, t60=1.2, wet=0.3, damp_hz=2000)


@sound("hull_scrape.wav", 3, peak_db=-1,
       desc="Something large scraping along beneath the hull - low, slow, horrible.")
def hull_scrape(n, rng):
    t = tvec(n)
    rate = 45 + 20 * smooth_rand(n, rng, 1.5) + 10 * smooth_rand(n, rng, 6)
    ex = stick_slip(n, rng, rate, 0.35, 0.003)
    metal = resonators(ex, [(150, 10, 1.0), (240, 12, 0.8), (370, 10, 0.7), (510, 12, 0.5),
                            (880, 10, 0.35), (1300, 9, 0.25), (2100, 8, 0.12)])
    grind = lp(colored(n, rng, -1), 900) * (0.6 + 0.4 * smooth_rand(n, rng, 8))
    rumble = lp(colored(n, rng, -2), 70, stages=2)
    barn = np.zeros(n)                                 # barnacles / scales catching
    for _ in range(60):
        m = N(0.01)
        place(barn, bp(white(m, rng), rng.uniform(1500, 3000), 2) * decay(m, 0.002), rng.uniform(0.2, 2.6),
              gain=rng.uniform(0.2, 1.0))
    e = swell(n, 0.5, 0.7) * (0.75 + 0.25 * smooth_rand(n, rng, 1.2))
    x = (0.8 * norm(metal) + 0.45 * norm(grind) + 0.6 * norm(rumble) + 0.15 * norm(barn)) * e
    x = lp(softclip(x * 1.5, 1.0), 3000)              # heard through the hull
    return reverb(x, rng, t60=0.9, wet=0.3, damp_hz=1500)


# ------------------------------------------------------------------ weapons ----

def gunshot(n, rng, scale=1.0):
    """Shared gunshot recipe.  scale > 1 = heavier/lower/longer."""
    out = np.zeros(n)
    t = tvec(n)
    out += hp(white(n, rng), 1000) * decay(n, 0.0015 * scale, 0.0001) * 2.0          # muzzle crack
    out += lp(white(n, rng), 2500 / scale) * decay(n, 0.02 * scale, 0.0003) * 1.5     # blast
    out += lp(white(n, rng), 600 / scale) * decay(n, 0.06 * scale, 0.0005) * 1.6
    f = (45 / scale) * (1 + 1.5 * np.exp(-t / 0.012))
    out += np.sin(TWO_PI * np.cumsum(f) / SR) * decay(n, 0.05 * scale, 0.001) * 1.2     # body thump
    place(out, metal_hit(rng, 2900 / scale ** 0.5, 0.06, 0.015), 0.03 * scale, gain=0.25)  # bolt
    out = softclip(norm(out) * 2.5, 1.0)
    return reverb(out, rng, t60=0.6 * scale, wet=0.25, damp_hz=3000)


@sound("mg_shot.wav", 0.35, peak_db=-1, desc="Old machine-gun single shot - punchy, short.")
def mg_shot(n, rng):
    return gunshot(n, rng, 1.0)


@sound("hmg_shot.wav", 0.45, peak_db=-1, desc="Heavy machine-gun shot - lower and bigger.")
def hmg_shot(n, rng):
    return gunshot(n, rng, 1.45)


@sound("harpoon_fire.wav", 1.0, peak_db=-1, desc="Harpoon gun: pneumatic thunk, air hiss, cable whizz.")
def harpoon_fire(n, rng):
    t = tvec(n)
    out = np.zeros(n)
    out += lp(white(n, rng), 500) * decay(n, 0.025, 0.001) * 2.5
    out += np.sin(TWO_PI * np.cumsum(90 * (1 + 0.5 * np.exp(-t / 0.02))) / SR) * decay(n, 0.06, 0.001)
    out += 0.4 * modal(1.0, [420, 980, 1650], [0.1, 0.07, 0.05], [1, 0.6, 0.4], rng)
    out += 0.5 * hp(white(n, rng), 2000) * env(n, [(0, 0), (0.002, 1), (0.05, 0.6), (0.3, 0)])     # air
    # cable whizz: falling band of noise (doppler) + whining tone + reel ratchet
    w_env = env(n, [(0, 0), (0.05, 0), (0.12, 1), (0.6, 0.6), (0.95, 0)])
    fc = np.interp(t, [0, 0.1, 0.95], [2600, 2400, 1000])
    whizz = tv_filter(white(n, rng), "bp", fc, 4.0) * w_env
    wf = np.interp(t, [0, 0.1, 0.95], [1500, 1400, 650]) * (1 + 0.01 * np.sin(TWO_PI * 60 * t))
    whine = (sine(wf, n) + 0.3 * sine(2 * wf, n)) * w_env * (0.6 + 0.4 * np.sin(TWO_PI * 60 * t) ** 2)
    ratchet = np.zeros(n)
    rate = np.interp(t, [0, 0.1, 0.95], [60, 55, 22])
    ph = np.cumsum(rate) / SR
    for i in np.nonzero(np.diff(np.floor(ph)) > 0)[0]:
        if t[i] > 0.08:
            place(ratchet, metal_hit(rng, 3000, 0.02, 0.003), t[i], gain=w_env[i])
    x = norm(out) + 0.45 * norm(whizz) + 0.12 * norm(whine) + 0.2 * norm(ratchet)
    return reverb(x, rng, t60=0.5, wet=0.15)


@sound("harpoon_hit.wav", 0.8, peak_db=-1, desc="Harpoon striking flesh - meaty, wet impact.")
def harpoon_hit(n, rng):
    t = tvec(n)
    out = np.zeros(n)
    out += np.sin(TWO_PI * np.cumsum(70 * (1 + 0.6 * np.exp(-t / 0.015))) / SR) * decay(n, 0.08, 0.001) * 0.7
    out += lp(white(n, rng), 300) * decay(n, 0.04, 0.001) * 1.2
    for _ in range(15):                                   # crunch
        m = N(0.005)
        place(out, bp(white(m, rng), rng.uniform(1500, 3000), 2) * decay(m, 0.0012),
              rng.uniform(0.0, 0.06), gain=rng.uniform(0.2, 0.8))
    sq_env = env(n, [(0, 0), (0.03, 1), (0.15, 0.6), (0.45, 0)])
    sq = tv_filter(white(n, rng), "bp", np.interp(t, [0, 0.45], [1800, 300]), 3.0)
    sq *= sq_env * (0.5 + 0.5 * smooth_rand(n, rng, 40)) ** 2
    out += 2.2 * sq
    for _ in range(6):
        place(out, drop_plink(rng, rng.uniform(600, 1500)), rng.uniform(0.08, 0.5), gain=0.2)
    out = softclip(norm(out) * 1.8, 1.0)
    return reverb(out, rng, t60=0.4, wet=0.15)


@sound("flame_loop.wav", 3, loop=True, peak_db=-2, desc="Flamethrower roar (loop).")
def flame_loop(n, rng):
    dur = n / SR
    roar = lp(colored(n, rng, -2), 700, circ=True) * (1 + 0.4 * smooth_rand(n, rng, 12))
    mid = bp(colored(n, rng, -1), 1200, 0.7, circ=True) * (1 + 0.5 * smooth_rand(n, rng, 20))
    hiss = hp(white(n, rng), 4000, circ=True) * (0.8 + 0.2 * smooth_rand(n, rng, 4))
    crackle = np.zeros(n)
    for _ in range(int(dur * 110)):
        m = N(0.004)
        place(crackle, hp(white(m, rng), 2000) * decay(m, 0.0008), rng.uniform(0, dur),
              gain=rng.exponential(0.3), wrap=True)
    x = 0.8 * norm(roar) + 0.45 * norm(mid) + 0.15 * norm(hiss) + 0.25 * norm(crackle)
    return softclip(norm(x) * 1.8, 1.0)


@sound("shock_loop.wav", 2, loop=True, peak_db=-2, desc="Electric arc buzz and crackle (loop).")
def shock_loop(n, rng):
    dur = n / SR
    t = tvec(n)
    f = qf(120.0, dur)
    buzz = saw(f, n) + 0.7 * square(f * 0.5, n)
    flicker = 0.6 + 0.4 * smooth_rand(n, rng, 30)
    buzz = softclip(buzz * 4.0, 1.0) * flicker
    buzz = bp(buzz, 1800, 0.6, circ=True) + 0.4 * lp(buzz, 400, circ=True)
    sizzle = hp(white(n, rng), 3000, circ=True) * (np.abs(np.sin(TWO_PI * f / 2 * t))) ** 4 * flicker
    arcs = np.zeros(n)
    for _ in range(int(dur * 6)):
        m = N(rng.uniform(0.02, 0.12))
        crack = hp(white(m, rng), 1000) * (rng.uniform(0, 1, m) < 0.2) * np.hanning(m)
        crack[:N(0.002)] += hp(white(N(0.002), rng), 2000) * 3      # snap
        place(arcs, crack, rng.uniform(0, dur), gain=rng.uniform(0.4, 1.0), wrap=True)
    return 0.6 * norm(buzz) + 0.3 * norm(sizzle) + 0.5 * norm(arcs)


@sound("cannon_fire.wav", 1.8, peak_db=-1, desc="Deck cannon: big boom with a long outdoor tail.")
def cannon_fire(n, rng):
    t = tvec(n)
    out = hp(white(n, rng), 500) * decay(n, 0.003, 0.0001) * 2
    out += np.sin(TWO_PI * np.cumsum(28 + 45 * np.exp(-t / 0.08)) / SR) * decay(n, 0.35, 0.002) * 2
    out += lp(white(n, rng), 200, stages=2) * decay(n, 0.4, 0.002) * 6
    out += lp(white(n, rng), 1500) * decay(n, 0.08, 0.0005) * 1.5
    out = softclip(norm(out) * 3.0, 1.0)
    out = echo(out, 0.45, 0.25, 2, 800)
    return reverb(out, rng, t60=2.5, wet=0.4, damp_hz=1500)


@sound("explosion.wav", 2.5, peak_db=-1, desc="Explosion with debris and water fall-back.")
def explosion(n, rng):
    t = tvec(n)
    out = lp(white(n, rng), 3000) * decay(n, 0.2, 0.001) * 2
    out += np.sin(TWO_PI * np.cumsum(25 + 30 * np.exp(-t / 0.15)) / SR) * decay(n, 0.6, 0.003) * 2.5
    out += lp(colored(n, rng, -2), 250, stages=2) * decay(n, 1.0, 0.01) * 2.5
    for _ in range(170):                                    # debris + water raining back down
        tt = 0.1 + rng.exponential(0.45)
        if tt > 2.2:
            continue
        m = N(rng.uniform(0.005, 0.05))
        if rng.uniform() < 0.5:
            g = bp(white(m, rng), rng.uniform(1000, 5000), 2) * decay(m, m / SR * 0.2)
        else:
            g = drop_plink(rng, rng.uniform(600, 2500))
        place(out, g, tt, gain=rng.uniform(0.1, 0.5) * math.exp(-tt / 1.2))
    out = softclip(norm(out) * 2.5, 1.0)
    return reverb(out, rng, t60=3.0, wet=0.4, damp_hz=1500)


@sound("overheat.wav", 1.2, peak_db=-2, desc="Weapon overheat: steam hiss and cooling-metal ticks.")
def overheat(n, rng):
    t = tvec(n)
    e = env(n, [(0, 0), (0.01, 1), (0.5, 0.7), (1.1, 0)])
    steam = (hp(white(n, rng), 1500) + 0.8 * bp(white(n, rng), 4200, 1.5)) * e
    whistle = tv_filter(white(n, rng), "bp", np.interp(t, [0, 1.2], [3300, 2900]), 30) * e * 3
    ticks = np.zeros(n)
    tt = 0.15
    while tt < 1.1:
        place(ticks, metal_hit(rng, rng.uniform(4500, 6000), 0.05, 0.008), tt, gain=rng.uniform(0.5, 1.0))
        tt += rng.uniform(0.08, 0.25) * (1 + tt)
    return 0.6 * norm(steam) + 0.2 * norm(whistle) + 0.45 * norm(ticks)


# ----------------------------------------------------------------- creature ----

def roar_core(n, rng, f0_pts, amp_pts, scream_pts=None, scream_f_pts=None,
              open_pts=None, rough=0.18, wet=0.45):
    """Assemble a Miremaw vocalisation from breakpoint curves (time, value),
    including the octave-down 'huge' layer."""
    t = tvec(n)
    pts = lambda p: np.interp(t, [a for a, _ in p], [b for _, b in p])
    f0, amp = pts(f0_pts), pts(amp_pts)
    op = pts(open_pts) if open_pts else 0.5
    sc = pts(scream_pts) if scream_pts else None
    sf = pts(scream_f_pts) if scream_f_pts else None
    main = creature_voice(n, rng, f0, amp, op, rough, 0.5, 0.6, 0.35, sc, sf, wet)
    deep = creature_voice(n, rng, f0 * 0.5, amp, op, rough * 1.3, 0.7, 0.4, 0.3, None, None, wet)
    x = norm(main) + 0.45 * norm(deep)
    x = peq(x, 80, 2, 0.8)                                 # chest weight
    x = peq(peq(x, 700, 5, 0.7), 2200, 4, 1.0)             # presence: snarl + rasp
    x = lp(x, 5000, stages=2)                              # a huge throat has no fizz up top
    return softclip(norm(hp(x, 25)) * 1.6, 1.0)


@sound("creature_roar.wav", 4, peak_db=-1,
       desc="The Miremaw's roar: huge wet guttural growl + pitched-down scream, with reverb.")
def creature_roar(n, rng):
    x = roar_core(n, rng,
                  f0_pts=[(0, 42), (0.5, 62), (0.9, 76), (1.6, 68), (2.2, 74), (2.9, 55), (3.5, 38), (4, 34)],
                  amp_pts=[(0, 0), (0.25, 0.7), (0.9, 1.0), (2.3, 0.95), (3.0, 0.55), (3.5, 0.0), (4, 0)],
                  scream_pts=[(0, 0), (0.4, 0), (1.0, 0.45), (2.2, 0.5), (3.0, 0.15), (3.3, 0), (4, 0)],
                  scream_f_pts=[(0, 260), (1.0, 380), (1.8, 420), (2.6, 330), (3.3, 240)],
                  open_pts=[(0, 0.1), (0.8, 0.9), (2.4, 1.0), (3.2, 0.3), (4, 0.1)])
    return reverb(x, rng, t60=2.2, wet=0.35, damp_hz=2500, predelay=0.02)


@sound("creature_roar_far.wav", 5, peak_db=-4,
       desc="The Miremaw roaring far away across the swamp: muffled, long reverb.")
def creature_roar_far(n, rng):
    v = np.zeros(n)
    core = roar_core(N(3.6), rng,
                     f0_pts=[(0, 40), (0.6, 70), (1.5, 64), (2.3, 72), (3.0, 45), (3.6, 32)],
                     amp_pts=[(0, 0), (0.3, 0.8), (1.0, 1.0), (2.4, 0.9), (3.1, 0.3), (3.6, 0)],
                     scream_pts=[(0, 0), (0.7, 0.4), (2.2, 0.45), (3.0, 0)],
                     scream_f_pts=[(0, 300), (1.5, 400), (3.0, 260)],
                     open_pts=[(0, 0.2), (1.0, 1.0), (3.6, 0.2)])
    place(v, core, 0.05)
    v = lp(v, 550, stages=2) + 0.15 * bp(v, 1200, 1.0)      # air absorption
    v = echo(v, 0.6, 0.3, 3, 400)
    return reverb(v, rng, t60=4.5, wet=0.9, dry=0.3, damp_hz=900, predelay=0.06)


@sound("creature_growl.wav", 3, peak_db=-1, desc="Close, low, wet growl / gurgle.")
def creature_growl(n, rng):
    x = roar_core(n, rng,
                  f0_pts=[(0, 30), (0.4, 40), (1.0, 36), (1.5, 30), (1.8, 34), (2.4, 44), (3, 30)],
                  amp_pts=[(0, 0), (0.3, 0.8), (1.3, 0.9), (1.6, 0.25), (1.85, 0.7), (2.6, 0.8), (3, 0)],
                  open_pts=[(0, 0.0), (1.0, 0.35), (1.6, 0.0), (2.5, 0.4), (3, 0)],
                  rough=0.28, wet=0.9)
    return reverb(x, rng, t60=0.8, wet=0.15)


@sound("creature_bite.wav", 1.2, peak_db=-1, desc="Jaws slamming shut with a crunch.")
def creature_bite(n, rng):
    t = tvec(n)
    out = np.zeros(n)
    w = env(n, [(0, 0), (0.1, 1), (0.13, 0)])                         # jaws whoosh in
    out += 0.5 * tv_filter(white(n, rng), "bp", np.interp(t, [0, 0.13], [400, 1500]), 1.5) * w
    for tt, g in [(0.13, 1.0), (0.165, 0.55)]:                         # slam + teeth meeting
        m = N(0.5)
        mt = tvec(m)
        hit = np.sin(TWO_PI * np.cumsum(35 + 40 * np.exp(-mt / 0.02)) / SR) * decay(m, 0.12, 0.001) * 1.5
        hit += lp(white(m, rng), 400) * decay(m, 0.03, 0.0005) * 2
        hit += modal(0.5, [1100, 1700, 2600, 3900], [0.04, 0.03, 0.02, 0.015], [1, 0.7, 0.5, 0.3], rng)
        place(out, hit, tt, gain=g)
    for _ in range(220):                                              # crunch: bone + splinters
        tt = 0.16 + rng.exponential(0.12)
        m = N(rng.uniform(0.002, 0.008))
        g = bp(white(m, rng), rng.uniform(800, 5000), 2) * decay(m, m / SR * 0.3)
        place(out, g, tt, gain=rng.uniform(0.1, 0.6) * math.exp(-(tt - 0.16) / 0.2))
    sq = tv_filter(white(n, rng), "bp", np.interp(t, [0.15, 0.6], [1500, 400]), 3) \
        * env(n, [(0, 0), (0.15, 0), (0.2, 1), (0.6, 0)]) * (0.5 + 0.5 * smooth_rand(n, rng, 35)) ** 2
    out += 0.8 * sq
    snort = roar_core(N(0.8), rng, [(0, 38), (0.8, 30)], [(0, 0), (0.15, 0.6), (0.8, 0)], rough=0.3, wet=0.8)
    place(out, 0.35 * snort, 0.35)
    out = softclip(norm(out) * 1.8, 1.0)
    return reverb(out, rng, t60=0.7, wet=0.2)


@sound("creature_hurt.wav", 1.5, peak_db=-1, desc="The creature's pained, wet shriek.")
def creature_hurt(n, rng):
    x = roar_core(n, rng,
                  f0_pts=[(0, 110), (0.15, 170), (0.5, 150), (1.0, 90), (1.5, 60)],
                  amp_pts=[(0, 0), (0.04, 1.0), (0.5, 0.9), (1.1, 0.35), (1.45, 0)],
                  scream_pts=[(0, 0), (0.05, 0.9), (0.6, 0.8), (1.1, 0.2), (1.4, 0)],
                  scream_f_pts=[(0, 600), (0.2, 1050), (0.6, 850), (1.2, 480)],
                  open_pts=[(0, 0.6), (0.2, 1.0), (1.5, 0.3)],
                  rough=0.22, wet=0.6)
    return reverb(x, rng, t60=1.5, wet=0.3, predelay=0.015)


@sound("creature_death.wav", 5, peak_db=-1, desc="Long dying roar falling in pitch, ending in a gurgle.")
def creature_death(n, rng):
    t = tvec(n)
    x = roar_core(n, rng,
                  f0_pts=[(0, 60), (0.4, 80), (1.2, 70), (2.2, 52), (3.2, 38), (4.2, 26), (5, 22)],
                  amp_pts=[(0, 0), (0.2, 1.0), (1.3, 0.9), (2.5, 0.65), (3.5, 0.4), (4.3, 0.15), (4.9, 0)],
                  scream_pts=[(0, 0), (0.25, 0.55), (1.2, 0.45), (2.2, 0.05), (2.5, 0), (5, 0)],
                  scream_f_pts=[(0, 420), (1.0, 380), (2.4, 160)],
                  open_pts=[(0, 0.5), (0.5, 1.0), (3.0, 0.6), (5, 0.0)],
                  rough=0.25, wet=0.7)
    # breath falters toward the end
    x *= 1 - 0.6 * smoothstep((t - 2.8) / 1.5) * (0.5 + 0.5 * smooth_rand(n, rng, 7)) ** 2
    bub = np.zeros(n)
    for _ in range(60):                                    # final blood-bubble gurgle
        tt = rng.uniform(3.2, 4.9)
        place(bub, bubble(rng, rng.uniform(80, 350)), tt, gain=rng.uniform(0.3, 1.0))
    exhale = lp(colored(n, rng, -1), 700) * env(n, [(0, 0), (4.0, 0), (4.2, 0.6), (4.95, 0)])
    out = norm(x) + 0.35 * norm(lp(bub, 1500)) + 0.25 * norm(exhale)
    return reverb(out, rng, t60=2.5, wet=0.35, predelay=0.02)


@sound("underwater_rumble.wav", 8, loop=True, peak_db=-2,
       desc="Deep sub rumble + muffled bubbles - something big is beneath the boat.")
def underwater_rumble(n, rng):
    dur = n / SR
    t = tvec(n)
    rum = lp(colored(n, rng, -2), 90, circ=True, stages=2) * (0.6 + 0.4 * smooth_rand(n, rng, 0.25))
    sub = (np.sin(TWO_PI * qf(28, dur) * t) + 0.7 * np.sin(TWO_PI * qf(31.5, dur) * t)) \
        * (0.5 + 0.5 * np.sin(TWO_PI * qf(0.125, dur) * t))
    moan = np.zeros(n)
    m = roar_core(N(3.0), rng, [(0, 30), (1.5, 38), (3, 28)], [(0, 0), (1.2, 0.6), (3, 0)], rough=0.3, wet=0.9)
    place(moan, lp(m, 450, stages=2), rng.uniform(0, dur), wrap=True)
    bub = np.zeros(n)
    for _ in range(30):
        place(bub, bubble(rng, rng.uniform(120, 500)), rng.uniform(0, dur), gain=rng.uniform(0.2, 1.0), wrap=True)
    for _ in range(2):                                     # a bubble stream rising
        t0 = rng.uniform(0, dur)
        for k in range(15):
            place(bub, bubble(rng, rng.uniform(200, 700)), t0 + k * rng.uniform(0.04, 0.09),
                  gain=rng.uniform(0.2, 0.6), wrap=True)
    bub = lp(bub, 900, circ=True)
    mid = bp(colored(n, rng, -1), 180, 0.8, circ=True) * (0.5 + 0.5 * smooth_rand(n, rng, 0.5)) ** 2
    x = 0.8 * norm(rum) + 0.3 * norm(sub) + 0.5 * norm(moan) + 0.35 * norm(bub) + 0.3 * norm(mid)
    return reverb(x, rng, t60=1.8, wet=0.35, damp_hz=600, circ=True)


@sound("bubbles.wav", 2, peak_db=-2, desc="Large bubbles surfacing.")
def bubbles(n, rng):
    out = np.zeros(n)
    tt = 0.03
    while tt < 1.75:
        f0 = rng.uniform(120, 450)
        b = bubble(rng, f0, dur=rng.uniform(0.06, 0.2))
        place(out, b, tt, gain=rng.uniform(0.5, 1.0))
        m = N(0.03)   # surface pop
        pop = bp(white(m, rng), rng.uniform(1000, 2000), 2) * decay(m, 0.004)
        place(out, pop, tt + len(b) / SR * 0.8, gain=0.3)
        tt += rng.uniform(0.05, 0.25)
    gurg = lp(colored(n, rng, -1), 400) * (0.5 + 0.5 * smooth_rand(n, rng, 10)) ** 2 * swell(n, 0.1, 0.4)
    x = norm(out) + 0.3 * norm(gurg)
    return reverb(x, rng, t60=0.6, wet=0.2)


def splash(n, rng, size=1.0):
    """Shared splash recipe: impact, water sheet, rush, droplets, bubbles."""
    t = tvec(n)
    out = np.zeros(n)
    fbase = 60 / size ** 0.5
    out += np.sin(TWO_PI * np.cumsum(fbase * (1 + np.exp(-t / 0.03))) / SR) * decay(n, 0.2 * size, 0.002) * 1.2
    out += lp(white(n, rng), 400 / size ** 0.3) * decay(n, 0.15 * size, 0.002) * 1.5
    body_env = env(n, [(0, 0), (0.02, 1), (0.6 * size, 0.25), (1.2 * size, 0)])
    fc = np.interp(t, [0, 0.12 * size, 0.8 * size], [700, 2500, 900])
    out += tv_filter(colored(n, rng, -0.5), "bp", fc, 0.6) * body_env * 1.5
    out += lp(colored(n, rng, -1), 3000) * env(n, [(0, 0), (0.1, 0.6), (1.2 * size, 0)])
    dur = n / SR
    for _ in range(int(250 * size)):
        tt = rng.uniform(0.25, 0.85) * dur * rng.uniform(0.5, 1.0) + 0.05
        place(out, drop_plink(rng, rng.uniform(800, 3000)), tt, gain=rng.uniform(0.05, 0.3))
    for _ in range(int(15 * size)):
        place(out, bubble(rng, rng.uniform(200, 600) / size ** 0.3), rng.uniform(0.2, 0.7) * dur,
              gain=rng.uniform(0.1, 0.4))
    out = softclip(norm(out) * 1.5, 1.0)
    return reverb(out, rng, t60=1.2 * size ** 0.5, wet=0.25)


@sound("splash_big.wav", 2, peak_db=-1, desc="Something massive breaching or submerging.")
def splash_big(n, rng):
    return splash(n, rng, 1.0)


@sound("splash_small.wav", 0.8, peak_db=-1, desc="Small splash / player falling in.")
def splash_small(n, rng):
    return splash(n, rng, 0.35)


@sound("birds_flee.wav", 2.5, peak_db=-1, desc="Flock taking off: wing flutter + alarm calls.")
def birds_flee(n, rng):
    out = np.zeros(n)
    for _ in range(16):                                   # each bird flapping away
        t0 = rng.exponential(0.15)
        rate = rng.uniform(9, 14)
        fc = rng.uniform(600, 1500)
        flaps = int(rng.uniform(1.0, 2.0) * rate)
        for k in range(flaps):
            tt = t0 + k / rate
            away = k / flaps
            m = N(0.045)
            fl = bp(white(m, rng), fc, 1.2) * decay(m, 0.012, 0.004)
            fl = lp(fl, 6000 - 4500 * away)
            place(out, fl, tt, gain=(1 - 0.85 * away) * rng.uniform(0.6, 1.0))
    calls = np.zeros(n)
    for _ in range(7):                                    # harsh 'kak' alarm calls
        tt = rng.uniform(0.05, 1.6)
        f = rng.uniform(900, 1400)
        for r in range(rng.integers(2, 5)):
            m = N(rng.uniform(0.08, 0.13))
            ff = f * (1 + 0.1 * np.sin(np.pi * tvec(m) / (m / SR))) * (1 + 0.05 * smooth_rand(m, rng, 80))
            c = saw(ff, m) * swell(m, 0.01, 0.04)
            c = resonators(c, [(f * 1.5, 4, 1.0), (2600, 4, 0.5)])
            place(calls, c, tt + r * 0.15, gain=1 - tt / 2.5)
    tt = rng.uniform(0.2, 0.6)                            # one heron 'fraaawnk'
    m = N(0.45)
    ff = 450 * (1 - 0.15 * tvec(m) / 0.45) * (1 + 0.08 * smooth_rand(m, rng, 60))
    her = resonators(saw(ff, m), [(900, 3, 1.0), (1800, 4, 0.5)]) * swell(m, 0.03, 0.15)
    place(calls, her, tt, gain=0.8)
    rustle = hp(white(n, rng), 2500) * env(n, [(0, 0), (0.02, 1), (0.4, 0)]) * (rng.uniform(0, 1, n) < 0.3)
    x = norm(out) + 0.45 * norm(lp(calls, 5000)) + 0.25 * norm(rustle)
    return reverb(x, rng, t60=1.3, wet=0.3)


@sound("thunder.wav", 6, peak_db=-1, desc="Distant rolling thunder.")
def thunder(n, rng):
    x = thunder_rumble(rng, n / SR)
    return reverb(x, rng, t60=4.0, wet=0.5, damp_hz=800)


@sound("thunder_close.wav", 5, peak_db=-1, desc="Close lightning strike: crack, then a heavy roll.")
def thunder_close(n, rng):
    x = thunder_rumble(rng, n / SR, crack=True)
    return reverb(softclip(x * 1.5, 1.0), rng, t60=3.5, wet=0.45, damp_hz=1500)


# --------------------------------------------------------------- footsteps ----

def step_wood(n, rng, creak):
    """Heel + toe on a plank: thud, plank modes, a click, sometimes a creak."""
    out = np.zeros(n)
    for tt, g in [(0.0, 1.0), (rng.uniform(0.035, 0.06), 0.5)]:
        m = N(0.2)
        mt = tvec(m)
        f = rng.uniform(85, 120)
        hit = np.sin(TWO_PI * np.cumsum(f * (1 + 0.5 * np.exp(-mt / 0.01))) / SR) * decay(m, 0.04, 0.001)
        modes = [m_ * rng.uniform(0.93, 1.07) for m_ in [190, 340, 520, 780, 1150]]
        hit += 0.5 * modal(0.2, modes, [rng.uniform(0.03, 0.08) for _ in modes],
                           [rng.uniform(0.4, 1.0) / (1 + 0.4 * i) for i in range(5)], rng)
        hit += bp(white(m, rng), 2200, 1.5) * decay(m, 0.003) * 0.4
        place(out, hit, tt, gain=g)
    if creak:
        cn = N(0.09)
        ck = resonators(stick_slip(cn, rng, rng.uniform(300, 450), 0.1), [(900, 8, 1.0), (1600, 8, 0.5)])
        place(out, norm(ck) * swell(cn, 0.02, 0.04) * 0.15, rng.uniform(0.06, 0.12))
    return reverb(out, rng, t60=0.3, wet=0.12)


def step_mud(n, rng):
    """Squelch: soft thud, suction sweep, a pop as the boot pulls out, drips."""
    t = tvec(n)
    out = lp(white(n, rng), 300) * decay(n, 0.03, 0.002) * 2
    out += np.sin(TWO_PI * 70 * t) * decay(n, 0.04, 0.002)
    t0 = rng.uniform(0.02, 0.04)
    sq_env = env(n, [(0, 0), (t0, 0), (t0 + 0.04, 1), (0.2, 0.3), (0.24, 0)])
    sq = tv_filter(white(n, rng), "bp", np.interp(t, [t0, 0.22], [300, rng.uniform(1200, 1800)]), 4)
    out += 1.3 * sq * sq_env * (0.4 + 0.6 * (0.5 + 0.5 * smooth_rand(n, rng, 60)) ** 2)
    place(out, bubble(rng, rng.uniform(400, 700), 0.03, 1.5), rng.uniform(0.17, 0.23), gain=0.6)
    for _ in range(3):
        place(out, drop_plink(rng, rng.uniform(900, 2000)), rng.uniform(0.1, 0.27), gain=0.12)
    return lp(out, 5000)


for _i in range(1, 5):
    def _mk_wood(i=_i):
        @sound(f"step_wood_{i}.wav", 0.25, peak_db=-3, desc=f"Footstep on wooden planks/deck, variant {i}.")
        def _f(n, rng):
            return step_wood(n, rng, creak=(i % 2 == 0))

    def _mk_mud(i=_i):
        @sound(f"step_mud_{i}.wav", 0.3, peak_db=-3, desc=f"Squelchy mud footstep, variant {i}.")
        def _f(n, rng):
            return step_mud(n, rng)
    _mk_wood()
    _mk_mud()


@sound("swim.wav", 2, loop=True, peak_db=-3, desc="Swimming strokes (loop, 2 strokes).")
def swim(n, rng):
    dur = n / SR
    out = 0.08 * lp(colored(n, rng, -1), 600, circ=True)
    for k in range(2):
        t0 = k * dur / 2
        m = N(0.12)
        place(out, bp(white(m, rng), 1500, 0.8) * decay(m, 0.04, 0.003), t0, gain=0.8, wrap=True)
        m = N(0.6)
        pull = lp(colored(m, rng, -1), 700) * swell(m, 0.15, 0.3)
        place(out, pull, t0 + 0.08, gain=0.9, wrap=True)
        for kk in [0.3, 0.55, 0.75]:
            m = N(0.08)
            place(out, bp(white(m, rng), rng.uniform(900, 2000), 1.0) * decay(m, 0.02, 0.003), t0 + kk,
                  gain=0.35, wrap=True)
        for _ in range(5):
            place(out, bubble(rng, rng.uniform(300, 900)), t0 + rng.uniform(0.1, 0.6), gain=0.12, wrap=True)
    return reverb(out, rng, t60=0.5, wet=0.15, circ=True)


# -------------------------------------------------------------- UI / pickups --

@sound("scrap_pickup.wav", 0.6, peak_db=-2, desc="Satisfying metallic clink-clank scrap pickup.")
def scrap_pickup(n, rng):
    out = np.zeros(n)
    for tt, base, g in [(0.0, 380, 1.0), (0.06, 900, 0.7), (0.13, 1250, 0.6), (0.2, 1600, 0.55)]:
        place(out, metal_hit(rng, base * rng.uniform(0.97, 1.03), 0.4, 0.25 if base < 500 else 0.15, 0.8), tt, gain=g)
    out += lp(white(n, rng), 300) * decay(n, 0.02, 0.001) * 0.6
    return reverb(out, rng, t60=0.4, wet=0.15)


@sound("item_pickup.wav", 0.8, peak_db=-3, desc="Quest item pickup: soft chime + rustle.")
def item_pickup(n, rng):
    out = np.zeros(n)
    for tt, f in [(0.0, 880.0), (0.09, 1318.5)]:
        bell = modal(0.7, [f, f * 2.0, f * 3.0, f * 4.07, f * 5.4], [0.5, 0.3, 0.2, 0.12, 0.08],
                     [1, 0.4, 0.25, 0.12, 0.06], rng, attack=0.003)
        place(out, bell, tt)
    out += 0.15 * np.sin(TWO_PI * 440 * tvec(n)) * swell(n, 0.05, 0.6)
    rustle = hp(white(n, rng), 3000) * env(n, [(0, 0), (0.01, 1), (0.25, 0)]) * (0.5 + 0.5 * smooth_rand(n, rng, 50))
    out += 0.12 * rustle
    return reverb(out, rng, t60=1.0, wet=0.3)


@sound("quest_complete.wav", 2.5, peak_db=-2, desc="Quest complete sting: low plucked arpeggio over a soft, slightly eerie pad.")
def quest_complete(n, rng):
    out = np.zeros(n)
    notes = [(0.00, 38), (0.12, 45), (0.24, 50), (0.36, 53), (0.48, 57), (0.66, 64), (0.9, 66)]  # D A D F A E F#
    for tt, m in notes:
        p = ks_pluck(mtof(m), 2.4, rng, t60=1.8 if m < 50 else 1.4, bright=0.45, pick=0.15)
        place(out, p, tt, gain=0.9 if m < 50 else 0.7)
    pad = np.zeros(n)
    for m in [50, 57, 66, 69]:                                  # D A F# A: resolves to major
        f = mtof(m)
        for det in (-0.004, 0.004):
            pad += saw(f * (1 + det), n, rng.uniform())
    pad = lp(pad, 1100) * env(n, [(0, 0), (0.3, 0), (1.0, 1), (2.5, 0)])
    out = norm(out) + 0.18 * norm(pad)
    out += 0.3 * resonators(out, [(100, 2, 1), (220, 2, 0.6)])  # guitar body
    return reverb(out, rng, t60=2.0, wet=0.35)


@sound("upgrade.wav", 1.5, peak_db=-2, desc="Upgrade: wrench ratchet strokes + heavy metallic clunk.")
def upgrade(n, rng):
    out = np.zeros(n)
    for a, b in [(0.0, 0.35), (0.45, 0.8)]:
        tt = a
        while tt < b:
            click = metal_hit(rng, rng.uniform(2000, 2300), 0.04, 0.006, 0.7) + \
                0.3 * bp(white(N(0.04), rng), 800, 2) * decay(N(0.04), 0.004)
            place(out, click, tt, gain=rng.uniform(0.5, 0.8))
            tt += 1 / rng.uniform(15, 18)
    m = N(0.55)
    clunk = metal_hit(rng, 210, 0.55, 0.35, 0.8, ratios=[1, 1.57, 2.71, 4.24, 6.5])
    clunk += np.sin(TWO_PI * 80 * tvec(m)) * decay(m, 0.06, 0.001) * 1.5
    clunk += lp(white(m, rng), 600) * decay(m, 0.02, 0.0005) * 1.2
    place(out, clunk, 0.95, gain=1.6)
    return reverb(out, rng, t60=0.6, wet=0.2)


@sound("ui_click.wav", 0.08, peak_db=-6, desc="UI click.")
def ui_click(n, rng):
    t = tvec(n)
    out = bp(white(n, rng), 3000, 2) * decay(n, 0.0015, 0.0002) * 0.6
    out += np.sin(TWO_PI * np.cumsum(1500 - 300 * t / t[-1]) / SR) * decay(n, 0.012, 0.0005)
    out += 0.5 * np.sin(TWO_PI * 400 * t) * decay(n, 0.015, 0.001)
    return out


@sound("dialogue_blip.wav", 0.06, peak_db=-8, desc="Soft blip for subtitle text reveal.")
def dialogue_blip(n, rng):
    t = tvec(n)
    x = (np.sin(TWO_PI * 880 * t) + 0.15 * np.sin(TWO_PI * 1760 * t)) * decay(n, 0.012, 0.003)
    return lp(x, 4000)


@sound("door_creak.wav", 1.5, peak_db=-2, desc="Old wooden door creaking open.")
def door_creak(n, rng):
    t = tvec(n)
    rate = np.interp(t, [0, 0.2, 0.5, 0.8, 1.1, 1.3, 1.5], [40, 160, 230, 150, 260, 110, 80])
    rate = rate * (1 + 0.1 * smooth_rand(n, rng, 4))
    ex = stick_slip(n, rng, rate, 0.08)
    x = resonators(ex, [(420, 8, 1.0), (780, 10, 0.8), (1350, 9, 0.6), (2300, 6, 0.3)]) + 0.3 * lp(ex, 300)
    x *= env(n, [(0, 0), (0.1, 0.8), (0.5, 1.0), (0.9, 0.6), (1.15, 1.0), (1.35, 0.3), (1.45, 0)])
    x *= 0.7 + 0.3 * smooth_rand(n, rng, 12)
    thud = lp(white(N(0.15), rng), 250) * decay(N(0.15), 0.03, 0.001)
    place(x, thud, 1.38, gain=0.15 * np.max(np.abs(x)) / (np.max(np.abs(thud)) + 1e-9))
    return reverb(x, rng, t60=0.8, wet=0.25)


@sound("heartbeat.wav", 2, loop=True, peak_db=-2, desc="Slow, heavy heartbeat (lub-dub, 60 bpm, loop).")
def heartbeat(n, rng):
    out = np.zeros(n)
    for k in range(2):
        for off, f, g in [(0.0, 55, 1.0), (0.28, 68, 0.65)]:
            m = N(0.4)
            mt = tvec(m)
            b = np.sin(TWO_PI * np.cumsum(f * (1 - 0.25 * mt / 0.4)) / SR) * decay(m, 0.08, 0.008)
            b += lp(white(m, rng), 120, stages=2) * decay(m, 0.05, 0.005) * 3
            place(out, b, k * 1.0 + off + 0.05, gain=g, wrap=True)
    out = lp(softclip(norm(out) * 1.5, 1.0), 220, circ=True)
    return reverb(out, rng, t60=0.6, wet=0.15, circ=True)


# -------------------------------------------------------------------- music ----

@sound("music_tension.wav", 32, loop=True, peak_db=-3,
       desc="Tension music: sparse dread drone, low bowed dissonant clusters, bowed-metal screeches, slow pulse.")
def music_tension(n, rng):
    dur = n / SR
    t = tvec(n)
    out = np.zeros(n)
    # (start s, midi note, length s, gain) - dissonant low clusters drifting in/out
    plan = [(0, 36, 12, 1.0), (3, 42, 9, 0.7), (8, 37, 10, 0.8), (13, 31, 11, 0.9),
            (17, 42, 8, 0.6), (21, 36, 12, 0.9), (24, 35, 9, 0.7), (27, 53, 5, 0.25)]
    for st, m, L, g in plan:
        place(out, bowed(mtof(m), L, rng, attack=L * 0.35, release=L * 0.4, vib=0.003), st, gain=g, wrap=True)
    metal = np.zeros(n)
    for st in [5.0, 15.5, 26.0]:
        place(metal, bowed_metal(rng.uniform(3, 5), rng.uniform(700, 1400), rng), st + rng.uniform(-1, 1), wrap=True)
    pulse = np.zeros(n)
    for k in range(16):                                   # slow pulse, a few beats missing
        if k in (5, 11, 14):
            continue
        place(pulse, taiko(rng, 45, 0.6 if k % 4 else 0.9, 0.5), k * 2.0, wrap=True)
    sub = np.sin(TWO_PI * qf(32.7, dur) * t) * (0.5 + 0.5 * np.sin(TWO_PI * qf(1 / 16, dur) * t))
    air = band_noise(n, rng, 1800, 4000) * (0.5 + 0.5 * smooth_rand(n, rng, 0.2)) ** 2
    x = 0.7 * norm(out) + 0.25 * norm(metal) + 0.35 * norm(lp(pulse, 600, circ=True)) + 0.12 * norm(sub) + 0.06 * norm(air)
    return reverb(x, rng, t60=4.0, wet=0.45, damp_hz=2500, circ=True)


@sound("music_chase.wav", 24, loop=True, peak_db=-2,
       desc="Chase music: driving taiko toms, pulsing 140 bpm bass ostinato, screeching dissonant strings.")
def music_chase(n, rng):
    beat = 60 / 140.0                      # 24 s = 56 beats = 14 bars exactly
    six = beat / 4
    bars = 14
    drums = np.zeros(n)
    for b in range(bars):
        t0 = b * 4 * beat
        for s in [0, 3, 6, 8, 11, 14]:
            place(drums, taiko(rng, 62, 1.0 if s in (0, 8) else 0.75, 0.35), t0 + s * six, wrap=True)
        for s in [2, 10]:
            place(drums, taiko(rng, 110, 0.5, 0.2), t0 + s * six, wrap=True)
        if b % 4 == 3:                                         # fill
            for s in range(12, 16):
                place(drums, taiko(rng, 95 - 6 * (s - 12), 0.7, 0.2), t0 + s * six, wrap=True)
        place(drums, metal_hit(rng, 640, 0.3, 0.12, 0.7), t0 + 4 * six, gain=0.15, wrap=True)
        place(drums, metal_hit(rng, 640, 0.3, 0.12, 0.7), t0 + 12 * six, gain=0.15, wrap=True)
    bass = np.zeros(n)
    pattern = [40, 40, 52, 40, 41, 40, 52, 46]                # E2 E2 E3 E2 F2 E2 E3 Bb2 (+sub octave)
    for b in range(bars):
        shift = 1 if b in (6, 7, 12, 13) else 0               # climb a half-step for tension
        for k, m in enumerate(pattern):
            L = N(beat / 2 * 0.95)
            f = mtof(m + shift)
            tone = saw(f, L) + 0.6 * square(f * 0.5, L)
            cut = 180 + 1400 * np.exp(-tvec(L) / 0.06)
            tone = tv_filter(tone, "lp", cut, 1.2) * swell(L, 0.003, 0.03)
            place(bass, softclip(tone * 1.5, 1.0), b * 4 * beat + k * beat / 2, wrap=True)
    strings = np.zeros(n)
    tl = tvec(n)
    trem = (0.5 + 0.5 * np.sin(TWO_PI * (4 / beat) * tl)) ** 2      # 16th tremolo
    for m in [76, 77, 82]:                                    # E5 F5 Bb5 cluster
        f = mtof(m) * (1 + 0.004 * smooth_rand(n, rng, 0.5))
        strings += saw(f, n, rng.uniform())
    win = np.zeros(n)
    for st, L in [(3 * 4 * beat, 3 * 4 * beat), (10 * 4 * beat, 4 * 4 * beat)]:
        place(win, swell(N(L), L * 0.4, L * 0.3), st, wrap=True)
    strings = bp(strings, 2600, 0.8, circ=True) * trem * win
    gl = np.zeros(n)                                          # screeching glissando
    gL = 2 * 4 * beat
    gm = N(gL)
    gf = mtof(76) * 2 ** (np.linspace(0, 1, gm) ** 2)
    g_ = bp(saw(gf, gm) + saw(gf * 1.01, gm), 3000, 0.7) * swell(gm, 0.5, 0.4)
    place(gl, g_, 6 * 4 * beat, wrap=True)
    stabs = np.zeros(n)
    for b in range(0, bars, 2):
        for m in [40, 41, 46]:
            place(stabs, bowed(mtof(m), 0.35, rng, 0.01, 0.15, 0.0), b * 4 * beat, gain=0.6, wrap=True)
    hats = np.zeros(n)                                        # driving 16th ticks
    for k in range(bars * 16):
        m = N(0.05)
        h = hp(white(m, rng), 6000) * decay(m, 0.012 if k % 4 == 2 else 0.005, 0.0005)
        place(hats, h, k * six + rng.normal(0, 0.002), gain=(1.0 if k % 2 else 0.5) * rng.uniform(0.7, 1.0), wrap=True)
    drums = hp(drums, 40, circ=True)
    x = 0.75 * norm(drums) + 0.5 * norm(bass) + 0.35 * norm(strings) + 0.25 * norm(gl) + 0.4 * norm(stabs)         + 0.12 * norm(hats)
    return reverb(softclip(x, 1.2), rng, t60=1.8, wet=0.25, circ=True)


@sound("music_relief.wav", 40, loop=True, peak_db=-3,
       desc="Settlement music: slow, warm, slightly melancholy fingerpicked strings (D dorian) over a soft pad.")
def music_relief(n, rng):
    beat = 60 / 72.0                      # 40 s = 48 beats = 12 bars exactly
    eighth = beat / 2
    # (bass root, bass fifth, [3 treble notes]) per chord, each chord lasts 2 bars
    chords = [(38, 45, [53, 57, 62]),    # Dm
              (43, 50, [59, 62, 67]),    # G  (dorian major IV - the warm bit)
              (38, 45, [53, 57, 62]),    # Dm
              (36, 43, [55, 60, 64]),    # C
              (41, 48, [57, 60, 65]),    # F
              (45, 40, [57, 60, 64])]    # Am
    melody = [69, 67, 71, 69, 69, 65, 67, 64, 65, 72, 64, 62]   # one sustained note per bar
    gtr = np.zeros(n)
    pad = np.zeros(n)
    for b in range(12):
        root, fifth, tre = chords[b // 2]
        t0 = b * 4 * beat
        seq = [root, tre[1], fifth, tre[2], root, tre[0], fifth, tre[1]]
        for k, m in enumerate(seq):
            is_bass = k % 2 == 0
            p = ks_pluck(mtof(m), 3.0, rng, t60=2.5 if is_bass else 1.6,
                         bright=0.35 if is_bass else 0.5, pick=0.2)
            place(gtr, p, t0 + k * eighth + rng.normal(0, 0.008),
                  gain=(0.75 if is_bass else 0.5) * rng.uniform(0.85, 1.1), wrap=True)
        if b % 3 != 2:
            p = ks_pluck(mtof(melody[b]), 3.5, rng, t60=3.0, bright=0.6, pick=0.12)
            place(gtr, p, t0 + rng.normal(0, 0.01) + (beat if b % 2 else 0), gain=0.55, wrap=True)
        if b % 2 == 0:
            L = 2 * 4 * beat + 1.5
            m_ = N(L)
            ch = np.zeros(m_)
            for m in tre:
                for det in (-0.003, 0.003):
                    ch += saw(mtof(m - 12) * (1 + det), m_, rng.uniform())
            place(pad, lp(ch, 700) * swell(m_, 1.2, 1.5), t0, wrap=True)
    gtr = gtr + 0.35 * resonators(gtr, [(98, 2.0, 1.0), (205, 2.0, 0.7), (410, 2.0, 0.3)], circ=True)
    x = norm(gtr) + 0.22 * norm(lp(pad, 900, circ=True))
    return reverb(x, rng, t60=2.0, wet=0.3, circ=True)


@sound("music_title.wav", 48, loop=True, peak_db=-3,
       desc="Main theme: brooding swampy slide-guitar over a low drone and distant thunder.")
def music_title(n, rng):
    dur = n / SR
    t = tvec(n)
    # drone: D1 + D2 + A2 saws, low-passed, with a slow 'breathing' filter
    drone = np.zeros(n)
    for m, g in [(26, 1.0), (38, 0.6), (45, 0.35)]:
        drone += g * saw(qf(mtof(m), dur), n, rng.uniform())
    breathe = 180 + 140 * (0.5 + 0.5 * np.sin(TWO_PI * qf(1 / 12, dur) * t))
    drone = tv_filter(drone, "lp", breathe, 1.0, circ=True) * (0.7 + 0.3 * np.sin(TWO_PI * qf(1 / 24, dur) * t))
    # slide guitar: (beat, midi, length beats, slide-from offset semitones); 60 bpm => beat = 1 s
    phrase = [(2, 50, 2, -2), (4, 53, 1.5, -1), (5.5, 52, 0.5, 0), (6, 50, 2, 2), (8, 45, 3, -3),
              (11, 48, 1, -2), (12, 50, 4, -2), (16, 57, 2, -2), (18, 55, 1, 0), (19, 53, 1, 0),
              (20, 52, 2, -1), (22, 53, 1, -1), (23, 52, 1, 0), (24, 50, 3, -2), (28, 46, 2, -2),
              (30, 45, 2, 1), (32, 62, 2, -3), (34, 60, 1, 0), (35, 57, 1, 0), (36, 58, 1.5, -1),
              (37.5, 57, 2.5, 0), (40, 53, 2, -2), (42, 52, 2, -1), (44, 50, 3.5, -2)]
    slide = np.zeros(n)
    for st, m, L, off in phrase:
        Lt = L + 1.2                                          # ring past the note a little
        mm = N(Lt)
        src = ks_pluck(mtof(m), Lt * 1.3, rng, t60=4.0, bright=0.55, pick=0.15)
        tt = tvec(mm)
        semis = off * (1 - smoothstep(tt / 0.2)) + 0.12 * np.sin(TWO_PI * 5 * tt) * smoothstep((tt - 0.4) / 0.5)
        note = glide_read(src, 2.0 ** (semis / 12.0))
        note *= np.where(tt > L, np.exp(-(tt - L) / 0.3), 1.0)
        place(slide, note, st + rng.normal(0, 0.01), wrap=True)
    slide = lp(softclip(slide * 2.0, 1.0), 3500, circ=True)
    slide = echo(slide, 0.375, 0.3, 4, 2000, circ=True)
    # distant thunder texture
    thun = np.zeros(n)
    for st in [13.0, 37.0]:
        place(thun, lp(thunder_rumble(rng, 6.0), 300), st, wrap=True)
    # soft low drum once per bar from bar 5 on
    drum = np.zeros(n)
    for b in range(4, 12):
        place(drum, taiko(rng, 48, 0.5, 0.6), b * 4.0, wrap=True)
    cello = np.zeros(n)
    for st, m, L in [(0, 38, 16), (24, 33, 16)]:
        place(cello, bowed(mtof(m), L, rng, 5, 6, 0.003), st, wrap=True)
    x = 0.45 * norm(drone) + 0.8 * norm(slide) + 0.3 * norm(thun) + 0.25 * norm(lp(drum, 300, circ=True)) \
        + 0.25 * norm(cello)
    return reverb(x, rng, t60=3.5, wet=0.4, damp_hz=3000, circ=True)


# =============================================================================
# 7. Mastering, checks, file writing
# =============================================================================

def master(x: np.ndarray, peak_db: float, loop: bool) -> np.ndarray:
    """DC/sub-sonic cleanup, click-safe edges for one-shots, peak normalise."""
    x = np.nan_to_num(np.asarray(x, float))
    n = len(x)
    if loop:
        x = hp(x - x.mean(), 18, circ=True)
    else:
        x = hp(x, 18)
        fi = min(N(0.0008), n // 8)                              # tiny fade-in
        x[:fi] *= np.linspace(0, 1, fi)
        fo = min(N(0.3), n // 5)                                 # fade-out so tails end at 0
        x[n - fo:] *= (0.5 + 0.5 * np.cos(np.linspace(0, np.pi, fo)))
    target = 10 ** (peak_db / 20)
    return norm(x) * target


def write_wav(path: Path, x: np.ndarray):
    pcm = np.clip(np.round(x * 32767), -32768, 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def seam_metric(x: np.ndarray):
    """Loop seam check: the jump from last sample to first, compared to the
    99.9th percentile of ordinary sample-to-sample steps.  ratio <= 1 means
    the seam is indistinguishable from any other point in the file."""
    jump = abs(x[0] - x[-1])
    typical = np.percentile(np.abs(np.diff(x)), 99.9) + 1e-12
    return jump, jump / typical


README_MARK = "<!-- make_audio.py: generated list -->"


def update_readme(rows):
    path = OUT_DIR / "README.md"
    lines = [README_MARK, "## Synthesized placeholder audio", "",
             "All files below are **synthesized placeholders** generated by `tools/make_audio.py` "
             "(16-bit PCM mono WAV, 44.1 kHz, deterministic seeds). Tom can replace any of them with a "
             "real recording **using the same file name** - the game only references names. "
             "Files marked (loop) are seamless loops.", ""]
    for s in SOUNDS:
        lines.append(f"- `{s['name']}`{' (loop)' if s['loop'] else ''} - {s['dur']:g} s - {s['desc']}")
    block = "\n".join(lines) + "\n"
    old = path.read_text(encoding="utf-8") if path.exists() else ""
    if README_MARK in old:                       # re-run: replace our own block only
        old = old[:old.index(README_MARK)].rstrip() + "\n\n" if old[:old.index(README_MARK)].strip() else ""
    elif old and not old.endswith("\n"):
        old += "\n"
    if old:
        old += "\n"
    path.write_text(old + block, encoding="utf-8")


def main(argv):
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    wanted = [a.replace(".wav", "") for a in argv]
    todo = [s for s in SOUNDS if not wanted or any(s["name"].startswith(w) for w in wanted)]
    print(f"scipy: {'yes' if HAVE_SCIPY else 'NO (slow pure-python filters)'};  rendering {len(todo)} sounds -> {OUT_DIR}")
    t_all = time.time()
    rows = []
    for s in todo:
        t0 = time.time()
        rng = np.random.default_rng(BASE_SEED + zlib.crc32(s["name"].encode()))
        n = N(s["dur"])
        x = fit(np.asarray(s["fn"](n, rng), float), n)
        bad = int(np.count_nonzero(~np.isfinite(x)))
        x = master(x, s["peak_db"], s["loop"])
        write_wav(OUT_DIR / s["name"], x)
        peak = 20 * np.log10(np.max(np.abs(x)) + 1e-12)
        rms = 20 * np.log10(np.sqrt(np.mean(x ** 2)) + 1e-12)
        seam = seam_metric(x) if s["loop"] else None
        rows.append((s, peak, rms, seam, bad))
        seam_txt = f"seam ratio {seam[1]:.2f}" if seam else ""
        print(f"  {s['name']:26s} {s['dur']:5.2f}s  peak {peak:6.1f} dBFS  rms {rms:6.1f} dBFS  "
              f"{'NaN!' if bad else ''}{seam_txt}  ({time.time() - t0:.1f}s)")
    if not wanted:
        update_readme(rows)
    total = sum((OUT_DIR / s["name"]).stat().st_size for s in SOUNDS if (OUT_DIR / s["name"]).exists())
    print(f"done in {time.time() - t_all:.1f}s; Assets/Audio total WAV size {total / 1e6:.1f} MB")


if __name__ == "__main__":
    main(sys.argv[1:])
