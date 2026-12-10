// two seconds of percussive hits at 44.1 kHz, mono 16 bit (a fixed noise seed): the drum loop of the transient slice vectors
// node tools/dsp-fixtures/make-hits.cjs tools/dsp-fixtures/hits.wav
const fs = require('fs');
const rate = 44100, n = rate * 2, x = new Float64Array(n);
let seed = 12345;
const noise = () => { seed = (seed * 1103515245 + 12345) % 2147483648; return seed / 1073741824 - 1; };
const hits = [[0, 0.9, 60], [250, 0.5, 200], [500, 0.8, 60], [750, 0.5, 200], [1000, 0.9, 60], [1125, 0.35, 200], [1250, 0.8, 60], [1500, 0.5, 200], [1750, 0.6, 120]];
for (const [ms, level, hz] of hits) {
  const at = Math.round(ms * rate / 1000);
  for (let t = 0; t < rate * 0.2 && at + t < n; t++) {
    const env = Math.exp(-t / (rate * 0.04));
    x[at + t] += level * env * (0.6 * Math.sin(2 * Math.PI * hz * t / rate) + 0.4 * noise());
  }
}
const b = Buffer.alloc(44 + n * 2);
b.write('RIFF', 0); b.writeUInt32LE(36 + n * 2, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22);
b.writeUInt32LE(rate, 24); b.writeUInt32LE(rate * 2, 28); b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(n * 2, 40);
for (let i = 0; i < n; i++) b.writeInt16LE(Math.max(-32768, Math.min(32767, Math.round(x[i] * 32767))), 44 + i * 2);
fs.writeFileSync(process.argv[2], b);
