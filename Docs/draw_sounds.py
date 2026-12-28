# The two sounds of drawing a route: Resources/Sounds/draw_pen.wav (goes round without a seam while the line is drawn) and
# draw_done.wav (the pling when the line has reached the control and the green tick comes).
#   python3 Docs/draw_sounds.py <pencil_write.ogg>
# The pen is cut from "Pencil Sounds" by AntumDeluge (opengameart.org/content/pencil-sounds, CC0): short pieces of its
# strokes laid over each other into an even sound, the highest notes taken down so it sounds like a soft pen on a board.
import subprocess, sys, wave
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


def pen(source):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", source, "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"],
                         capture_output=True, check=True).stdout
    x = np.frombuffer(raw, "<f4").astype(float)
    grain = int(0.11 * RATE)
    hop = grain // 4
    window = np.hanning(grain)
    # The places where the pen is on the paper
    starts = np.arange(0, len(x) - grain, 64)
    level = np.array([np.sqrt(np.mean(x[s:s + grain] ** 2)) for s in starts])
    good = starts[(level > np.percentile(level, 45)) & (starts < 1.1 * RATE)]
    rng = np.random.default_rng(4)
    n = 3 * RATE // hop * hop
    out = np.zeros(n)
    breath = 1 + 0.18 * np.interp(np.arange(n), np.linspace(0, n, 25), np.append(r := rng.uniform(-1, 1, 24), r[0]))
    for at in range(0, n, hop):
        s = rng.choice(good)
        g = x[s:s + grain] * window
        np.add.at(out, (at + np.arange(grain)) % n, g / np.sqrt(np.mean(g ** 2)))
    # Round the clip, so its end meets its start
    f = np.fft.rfftfreq(n, 1 / RATE)
    shape = 1 / (1 + (250 / np.maximum(f, 1)) ** 4) / np.sqrt(1 + (f / 5200) ** 4)
    out = np.fft.irfft(np.fft.rfft(out) * shape, n)
    save("draw_pen", out * breath, 0.7)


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


pen(sys.argv[1])
pling()
