# The sounds of drawing a route, in Resources/Sounds: draw_start (the pen is pressed down and gets going), draw_pen (goes round
# without a seam while the line is drawn), draw_end (the pen is lifted) and draw_done (the pling when the line has reached
# the control and the green tick comes). UI/DrawSounds.cs lets the pen follow the hand.
#   python3 Docs/draw_sounds.py <highlighter.mp3>
# The pen is cut from the highlighter sound Anders sent (run-sounds-credits.md). It is a third of a second long, so the part
# that goes on is laid together from pieces of its strong middle. He turned down (2026-12-31): a recorded pencil
# (scratching), pens made in code, and even strokes of this one (no energy).
import subprocess
import sys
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


def at(seconds):
    return int(seconds * RATE)


def highlighter(source):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", source, "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"],
                         capture_output=True, check=True).stdout
    x = np.frombuffer(raw, "<f4").astype(float)
    # The rumble away
    f = np.maximum(np.fft.rfftfreq(len(x), 1 / RATE), 1)
    x = np.fft.irfft(np.fft.rfft(x) / (1 + (300 / f) ** 8), len(x))

    start = x[at(0.055):at(0.335)].copy()
    start[:at(0.008)] *= np.linspace(0, 1, at(0.008))
    save("draw_start", start, 0.9)

    end = x[at(0.215):at(0.335)].copy()
    end[:at(0.012)] *= np.sin(np.linspace(0, np.pi / 2, at(0.012))) ** 2
    save("draw_end", end, 0.9)

    # Its strong part, made as loud all through, in overlapping pieces from anywhere in it
    strong = x[at(0.10):at(0.255)]
    strong = strong / np.sqrt(np.convolve(strong ** 2, np.ones(2600) / 2600, "same"))
    piece = at(0.075)
    hop = piece // 5
    n = 6 * RATE // hop * hop
    rng = np.random.default_rng(11)
    loop = np.zeros(n)
    for t in range(0, n, hop):
        s = rng.integers(0, len(strong) - piece)
        np.add.at(loop, (t + np.arange(piece)) % n, strong[s:s + piece] * np.hanning(piece))
    save("draw_pen", loop, 0.9)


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
    highlighter(sys.argv[1])
    pling()
