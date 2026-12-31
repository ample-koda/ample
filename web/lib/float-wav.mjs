// Reads a WAV file at full depth (twin of FloatWavReader.cs): PCM of 16, 24 or 32 bits and 32-bit float, one or two channels.

const ascii = (bytes, at, length) => String.fromCharCode(...bytes.subarray(at, at + length));

/** What the head of a WAV says, without a word about what can be played, or null when it is not a WAV with samples (FloatWavReader.HeadOf). */
export function headOf(bytes) {
  if (bytes.length < 44 || ascii(bytes, 0, 4) !== 'RIFF' || ascii(bytes, 8, 4) !== 'WAVE') return null;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  let at = 12, format = 0, channels = 0, rate = 0, bits = 0, dataAt = -1, dataLength = 0, unfinished = false;
  while (at + 8 <= bytes.length) {
    const id = ascii(bytes, at, 4), size = view.getInt32(at + 4, true);
    if (size < 0 && id !== 'data') return null;
    if (id === 'fmt ' && at + 24 <= bytes.length) {
      format = view.getUint16(at + 8, true); channels = view.getUint16(at + 10, true); rate = view.getInt32(at + 12, true); bits = view.getUint16(at + 22, true);
      if (format === 0xfffe) {
        if (size >= 26 && at + 34 <= bytes.length) format = view.getUint16(at + 32, true);   // the subtype lies at +32: the declared chunk must hold it
      }
    } else if (id === 'data') {
      dataAt = at + 8;
      unfinished = size < 0;   // a program that wrote the file as a stream: the samples go on to the end of the file
      dataLength = unfinished ? bytes.length - dataAt : Math.min(size, bytes.length - dataAt);
      break;
    }
    at += 8 + size + (size & 1);
  }
  return dataAt < 0 ? null : { bytes, view, format, isFloat: format === 3 && bits === 32, channels, rate, bits, dataAt, dataLength, unfinished };
}

/** One sample of a WAV on the scale of a float take (FloatWavReader.Sample); `p` is the place of its first byte. */
export function sampleAt({ bytes, view, bits, isFloat }, p) {
  if (bits === 16) return view.getInt16(p, true) / 32768;
  if (bits === 24) return (((bytes[p + 2] << 24) | (bytes[p + 1] << 16) | (bytes[p] << 8)) >> 8) / 8388608;
  if (bits === 8) return (bytes[p] - 128) / 128;
  return isFloat ? view.getFloat32(p, true) : Math.fround(view.getInt32(p, true) / 2147483648);
}

// the head of a WAV that the float path of ample 3 handles, else null
function deepHead(bytes) {
  const head = headOf(bytes);
  if (!head || head.unfinished || head.channels < 1 || head.channels > 2 || head.rate <= 0) return null;
  return head.isFloat || (head.format === 1 && (head.bits === 16 || head.bits === 24 || head.bits === 32)) ? head : null;
}

/** Whether a WAV has 24 bits or more (or floats) at this rate: what the build plays at full depth (ImportAudioRenderer.FloatPlaced). Reads the head of the file only. */
export function isDeepWav(bytes, rate) {
  const head = deepHead(bytes);
  return Boolean(head) && head.rate === rate && head.bits >= 24;
}

/** Gives { left, right (or null), rate, bits } (bits 33 stands for 32-bit float), or null when the file is not a WAV this reader handles. */
export function readWavFloat(bytes) {
  const head = deepHead(bytes);
  if (!head) return null;
  const { isFloat, channels, rate, bits, dataAt, dataLength } = head;
  const width = bits / 8, frames = Math.floor(dataLength / (width * channels));
  const left = new Float32Array(frames), right = channels === 2 ? new Float32Array(frames) : null;
  for (let i = 0; i < frames; i++) {
    for (let c = 0; c < channels; c++) (c === 0 ? left : right)[i] = sampleAt(head, dataAt + (i * channels + c) * width);
  }
  return { left, right, rate, bits: isFloat ? 33 : bits };
}
