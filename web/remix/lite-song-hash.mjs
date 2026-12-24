/** Whether a location hash carries a song (#song=<base64url>, the links of the docs site): Remix opens it from there when its share is not on the server. */
export const songInHash = (hash) => /[#&]song=[A-Za-z0-9_-]/.test(String(hash ?? ''));

/** The song and title of a hash (#song=<base64url of UTF-8 text>&title=<encoded title>), or null when it carries none. */
export function songFromHash(hash) {
  if (!songInHash(hash)) return null;
  const params = new URLSearchParams(String(hash).replace(/^#/, ''));
  const raw = params.get('song') || '';
  const b64 = raw.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (raw.length % 4)) % 4);
  const text = new TextDecoder().decode(Uint8Array.from(atob(b64), (c) => c.charCodeAt(0)));
  return { text, title: (params.get('title') || '').trim().slice(0, 80) };
}
