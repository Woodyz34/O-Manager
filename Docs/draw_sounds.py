# The two sounds of drawing a route: Resources/Sounds/draw_pen.wav (goes round without a seam while the line is drawn) and
# draw_done.wav (the pling when the line has reached the control and the green tick comes).
#   python3 Docs/draw_sounds.py
# Both are made here. The pen is a soft felt pen on a whiteboard: smooth noise without a single scratch in it. (Until
# 2026-12-31 it was cut from a recorded pencil; Anders got shivers from the scratching.)
import wave
import numpy as np

RATE = 44100
OUT = "Assets/Resources/Sounds/"


def save(name, x, peak):
    x = np.asarray(x) / np.max(np.abs(x)) * peak
    with wave.open(OUT + name + ".wav", "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes((x * 32767).astype("<i2").tobytes())


def soft_noise(rng, n, body, width, top, steep):
    """Even noise that goes round: a hump round `body` Hz and nothing sharp over `top` Hz."""
    f = np.maximum(np.fft.rfftfreq(n, 1 / RATE), 1)
    shape = np.exp(-0.5 * (np.log2(f / body) / width) ** 2) / np.sqrt(1 + (f / top) ** steep) / (1 + (170 / f) ** 4)
    x = np.fft.irfft(shape * np.exp(2j * np.pi * rng.uniform(0, 1, len(f))), n)
    return x / np.sqrt(np.mean(x ** 2))


def slow(rng, n, points):
    """A slow, smooth swing between about -1 and 1 that goes round."""
    f = np.zeros(n // 2 + 1, complex)
    f[1:points] = np.exp(2j * np.pi * rng.uniform(0, 1, points - 1))
    x = np.fft.irfft(f, n)
    return x / np.max(np.abs(x))


# The pens Anders could listen to (2026-12-31). The first is the one in the game
PENS = {
    "whiteboard": dict(body=750, width=1.05, top=2400, steep=6),
    "warm": dict(body=430, width=0.95, top=1500, steep=6),
    "airy": dict(body=1250, width=1.1, top=3600, steep=5),
}


def pen(body, width, top, steep):
    rng = np.random.default_rng(4)
    n = 4 * RATE
    felt = soft_noise(rng, n, body, width, top, steep) * (1 + 0.14 * slow(rng, n, 28))
    # The board under the pen: a low, soft rub that swings on its own
    board = soft_noise(rng, n, body * 0.45, 0.6, body * 1.2, 6) * (0.45 + 0.15 * slow(rng, n, 16))
    x = felt + board
    return x / np.sqrt(np.mean(x ** 2))


def pling():
    t = np.arange(int(0.9 * RATE)) / RATE
    x = np.zeros(len(t))
    # A small bell: two notes close after each other, the second one higher
    for at, note, loud in ((0, 1318.5, 0.75), (0.075, 1975.5, 1.0)):
        u = np.maximum(t - at, 0)
        on = (t >= at) * np.minimum(u / 0.003, 1)
        for times, much, fade in ((1, 1, 0.2), (2.0, 0.22, 0.12), (3.01, 0.12, 0.06), (5.4, 0.05, 0.025)):
            x += loud * much * on * np.exp(-u / fade) * np.sin(2 * np.pi * note * times * u)
    x *= np.minimum(1, (t[-1] - t) / 0.05)
    save("draw_done", x, 0.8)


if __name__ == "__main__":
    save("draw_pen", pen(**PENS["whiteboard"]), 0.6)
    pling()
