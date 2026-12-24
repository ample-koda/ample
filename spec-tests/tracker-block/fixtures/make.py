"""Makes the tracker texts and samples of the product tests (TEST-MATRIX-product.md section 1). Whole numbers only, so every machine writes the same bytes.
Run it from any folder: python3 spec-tests/tracker-block/fixtures/make.py. The files it writes are in git.
Two samples were encoded once with ffmpeg 6.1.1 from sounds of our own, and are not made here, because an encoder does not promise its bytes:
samples/tick.flac holds the very samples of tick.wav; samples/sine.ogg is a sine of 440 Hz of a tenth of a second at 44,100 Hz (Vorbis)."""
import os
import struct

HERE = os.path.dirname(os.path.abspath(__file__))


def wav(name, samples, rate=44100, bits=16):
    data = b"".join(struct.pack("<h", s) for s in samples) if bits == 16 else bytes((s >> 8) + 128 for s in samples)
    align = bits // 8
    head = struct.pack("<4sI4s4sIHHIIHH4sI", b"RIFF", 36 + len(data) + len(data) % 2, b"WAVE", b"fmt ", 16, 1, 1, rate, rate * align, align, bits, b"data", len(data))
    path = os.path.join(HERE, "samples", name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(head + data + b"\0" * (len(data) % 2))


def text(name, lines):
    with open(os.path.join(HERE, name), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def pluck():
    # a triangle of 100 frames that falls to nothing over 2,000 frames
    out = []
    for i in range(2000):
        p = i % 100
        wave = p * 640 - 16000 if p < 50 else (100 - p) * 640 - 16000
        out.append(wave * (2000 - i) // 2000)
    return out


SAMPLES = [
    'sample 1 "pluck" file "samples/pluck.wav" rate 44100 volume 64',
    'sample 2 "saw" file "samples/saw.wav" rate 44100 volume 64 loop 0..200',
    'sample 3 "tick" file "samples/tick.wav" rate 44100 volume 64',
]


def head(title, extra=(), fmt="it"):
    return ["tracker 1", f'title "{title}"', f"format {fmt}", "speed 6  tempo 125", *extra,
            'channel 1 "Lead"', 'channel 2 "Bass"', 'channel 3 "Drum"', 'channel 4 "Empty"', *SAMPLES]


def rows(count, lead="C-5", tempo_at=None):
    out = []
    for r in range(count):
        cells = []
        if r in (0, 4, 8, 12):
            cells.append(f"1 {lead} 01 v64")
        if r == 0:
            cells.append("2 C-4 02 v32")
        if r == 8:
            cells.append("3 C-5 03 v64")
        if r == tempo_at:
            cells = [c + " T96" if c.startswith("1 ") else c for c in cells]
        if cells:
            out.append(f"  {r:2d}  " + " | ".join(cells))
    return out


def pattern(number, name, count, **how):
    return [f'pattern {number} "{name}" rows {count} {{', *rows(count, **how), "}"]


def big():
    # 64 channels and 200 patterns of 64 rows from one fixed seed (the generator of Numerical Recipes, 32 bits)
    seed = 20261222
    notes = ["C-", "D-", "E-", "F-", "G-", "A-", "B-"]

    def draw(n):
        nonlocal seed
        seed = (seed * 1664525 + 1013904223) % 2 ** 32
        return (seed >> 16) % n

    lines = ["tracker 1", 'title "Big"', "format it", "speed 6  tempo 125"]
    lines += [f'channel {c} "c{c}" pan {draw(257)}' for c in range(1, 65)]
    lines += SAMPLES
    for p in range(200):
        lines.append(f"pattern {p} rows 64 {{")
        for r in range(0, 64, 2):
            at = sorted({1 + draw(64) for _ in range(6)})
            cells = [f"{c} {notes[draw(7)]}{3 + draw(4)} {1 + draw(3):02d} v{16 + draw(49):02d}" for c in at]
            lines.append(f"  {r:2d}  " + " | ".join(cells))
        lines.append("}")
    lines.append('sequence 1 "All" { ' + " ".join(str(p) for p in range(200)) + " }")
    return lines


def main():
    wav("pluck.wav", pluck())
    wav("saw.wav", [i * 160 - 16000 for i in range(200)])
    wav("tick.wav", [(12000 if (i * i // 3) % 2 else -12000) * (400 - i) // 400 for i in range(400)])
    wav("kick.wav", [(14000 if i % 200 < 100 else -14000) * (3000 - i) // 3000 for i in range(3000)])
    text("tiny.ampletracker", [*head("Tiny"), *pattern(0, "A", 16), 'sequence 1 "Main" { 0 }'])
    text("two.ampletracker", [*head("Two"), *pattern(0, "A", 16), *pattern(1, "B", 16, lead="D-5"), 'sequence 1 "Main" { 0 1 }'])
    text("odd.ampletracker", [*head("Odd"), *pattern(0, "A", 17), 'sequence 1 "Main" { 0 }'])
    text("subs.ampletracker", [*head("Subs"), *pattern(0, "A", 16), *pattern(1, "B", 16, lead="D-5"), 'sequence 1 "Main" { 0 }', 'sequence 2 "Boss" { 1 1 }'])
    text("same.ampletracker", [*head("Same"), *pattern(0, "A", 16), 'sequence 1 "Main" { 0 }', 'sequence 2 "Boss" { 0 }', 'sequence 3 "Boss" { 0 0 }'])
    text("turns.ampletracker", [*head("Turns"), *pattern(0, "A", 16, tempo_at=8), 'sequence 1 "Main" { 0 }'])
    text("jump.ampletracker", [
        *head("Jump"), 'pattern 0 "A" rows 16 {', *rows(16)[:-1], "  12  1 C-5 01 v64 B00", "}", 'sequence 1 "Main" { 0 }'])
    text("rings.ampletracker", [*head("Rings"), 'pattern 0 "A" rows 16 {', "   0  1 C-5 01 v64 | 2 C-4 02 v32", "}", 'sequence 1 "Main" { 0 }'])
    text("nna.ampletracker", [
        *head("New notes", extra=["flags instruments"]),
        'instrument 1 "Lead" {', "  map C-0..B-9 = 2", "  nna continue  dct none  dca cut  fadeout 32",
        "  volume-envelope on sustain 1..1 { 0:64 20:40 60:0 }", "}",
        'pattern 0 "A" rows 32 {', *[f"  {r:2d}  1 {n} 01 v40" for r, n in zip(range(0, 24, 4), ["C-4", "E-4", "G-4", "C-5", "E-5", "G-5"])], "}",
        'sequence 1 "Main" { 0 }'])
    outside = [s for s in head("Outside", fmt="mptm") if not s.startswith("sample 3")]
    text("ext.ampletracker", [
        *outside, 'sample 3 "kick" external "C:\\\\Users\\\\x\\\\..\\\\kick.wav" rate 44100 volume 64', *pattern(0, "A", 16), 'sequence 1 "Main" { 0 }'])
    text("seven.ampletracker", [
        *head("Seven", extra=["rows-per-beat 4  rows-per-measure 14"]), 'pattern 0 "A" rows 14 {',
        *[f"  {r:2d}  1 C-5 01 v64" for r in range(0, 14, 2)], "}", 'sequence 1 "Main" { 0 0 }'])
    # slot 1 is the test plugin AMPT: instrument 2 plays it on channel 2 from row 1 to row 3, and row 2 sets its parameter 0 to hex 40
    text("plug.ampletracker", [
        *head("Plugin", extra=["flags instruments"]), 'instrument 1 "Pluck" {', "  map C-0..B-9 = 1", "}", 'instrument 2 "Synth" {', "  plugin 1  midi channel 1", "}",
        'pattern 0 "A" rows 16 {', "   0  1 C-5 01 v64", "   1  2 C-5 02 v64", "   2  2 ... .. ... Z40", "   3  2 ===", "}", 'sequence 1 "Main" { 0 }',
        'plugin 1 "Test tone" {', "  id 56737450 414D5054", '  library "ampletest"', "}", "macros {", '  sfx 0 "F0F080z"', "}"])
    text("big.ampletracker", big())


main()
