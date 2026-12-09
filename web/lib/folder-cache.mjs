// The cache of decoded sample folders of the browser: bounded by the bytes the decoded samples hold (not by the number of folders), and one load per key at a time.
// @ample:folder-cache

/** The bytes the decoded samples of a folder hold (Int16 samples, left and right). */
export function dataBytes(data) {
  let total = 0;
  for (const f of data?.files ?? []) total += (f.samples?.byteLength ?? 0) + (f.right?.byteLength ?? 0);
  return total;
}

/**
 * @param {number} maxBytes The most the kept folders may hold together; the newest folder is always kept, however large.
 * @param {number} maxFolders The most folders kept.
 */
export function makeFolderCache(maxBytes, maxFolders) {
  const kept = new Map(), loading = new Map();
  let bytes = 0;
  function trim() {
    while (kept.size > 1 && (bytes > maxBytes || kept.size > maxFolders)) {
      const [oldest, value] = kept.entries().next().value;
      kept.delete(oldest);
      bytes -= value.bytes;
    }
  }
  return {
    /** The data for key: kept, or made once by make() however many callers ask while it is made (a failed load is not kept). */
    async get(key, make) {
      const hit = kept.get(key);
      if (hit) { kept.delete(key); kept.set(key, hit); return hit.data; }   // the most recently used goes last
      if (!loading.has(key)) {
        loading.set(key, (async () => {
          const data = await make();
          const size = dataBytes(data);
          kept.set(key, { data, bytes: size });
          bytes += size;
          trim();
          return data;
        })().finally(() => loading.delete(key)));
      }
      return loading.get(key);
    },
    get size() { return kept.size; },
    get bytes() { return bytes; },
  };
}
