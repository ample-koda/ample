// Reads a WAV file at full depth (twin of FloatWavReader.cs): PCM of 16, 24 or 32 bits and 32-bit float, one or two channels.

const ascii = (bytes, at, length) => String.fromCharCode(...bytes.subarray(at, at + length));

// what the head of a WAV says, or null when it is not a WAV this reader handles
function headOf(bytes) {
  if (bytes.length < 44 || ascii(bytes, 0, 4) !== 'RIFF' || ascii(bytes, 8, 4) !== 'WAVE') return null;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  let at = 12, format = 0, channels = 0, rate = 0, bits = 0, dataAt = -1, dataLength = 0;
  while (at + 8 <= bytes.length) {
    const id = ascii(bytes, at, 4), size = view.getInt32(at + 4, true);
    if (size < 0) return null;
    if (id === 'fmt ' && at + 24 <= bytes.length) {
      format = view.getUint16(at + 8, true); channels = view.getUint16(at + 10, true); rate = view.getInt32(at + 12, true); bits = view.getUint16(at + 22, true);
      if (format === 0xfffe) {
        if (size < 26 || at + 8 + size > bytes.length) return null;   // the subtype lies at +32: the declared chunk must hold it
        format = view.getUint16(at + 32, true);
      }
    } else if (id === 'data') {
      dataAt = at + 8; dataLength = Math.min(size, bytes.length - dataAt);
      break;
    }
    at += 8 + size + (size & 1);
  }
  const isFloat = format === 3 && bits === 32, isPcm = format === 1 && (bits === 16 || bits === 24 || bits === 32);
  if (dataAt < 0 || channels < 1 || channels > 2 || rate <= 0 || (!isFloat && !isPcm)) return null;
  return { view, isFloat, channels, rate, bits, dataAt, dataLength };
}

/** Whether a WAV has 24 bits or more (or floats) at this rate: what the build plays at full depth (ImportAudioRenderer.FloatPlaced). Reads the head of the file only. */
export function isDeepWav(bytes, rate) {
  const head = headOf(bytes);
  return Boolean(head) && head.rate === rate && head.bits >= 24;
}

/** Gives { left, right (or null), rate, bits } (bits 33 stands for 32-bit float), or null when the file is not a WAV this reader handles. */
export function readWavFloat(bytes) {
  const head = headOf(bytes);
  if (!head) return null;
  const { view, isFloat, channels, rate, bits, dataAt, dataLength } = head;
  const width = bits / 8, frames = Math.floor(dataLength / (width * channels));
  const left = new Float32Array(frames), right = channels === 2 ? new Float32Array(frames) : null;
  for (let i = 0; i < frames; i++) {
    for (let c = 0; c < channels; c++) {
      const p = dataAt + (i * channels + c) * width;
      let v;
      if (bits === 16) v = view.getInt16(p, true) / 32768;
      else if (bits === 24) v = (((bytes[p + 2] << 24) | (bytes[p + 1] << 16) | (bytes[p] << 8)) >> 8) / 8388608;
      else if (isFloat) v = view.getFloat32(p, true);
      else v = view.getInt32(p, true) / 2147483648;
      (c === 0 ? left : right)[i] = v;
    }
  }
  return { left, right, rate, bits: isFloat ? 33 : bits };
}
