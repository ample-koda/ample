// The words of the card for a sound pack that is not on this computer. No DOM.
const NUMBERS = ['no', 'one', 'two', 'three', 'four', 'five', 'six'];
const count = (n) => NUMBERS[n] ?? String(n);
const listed = (names) => (names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`);

/** packs: [{ id, title, blocks, known, bytes, license }] as /api/packs/missing gives them. */
export function cardText(packs) {
  const blocks = [...new Set(packs.flatMap((p) => p.blocks))], many = packs.length > 1, titles = listed(packs.map((p) => p.title));
  const unknown = packs.filter((p) => !p.known);
  const size = packs.every((p) => p.known && p.bytes > 0) ? ` (${Math.round(packs.reduce((sum, p) => sum + p.bytes, 0) / 1048576)} MB)` : '';
  const licences = packs.filter((p) => p.known && p.license);   // said before anything is fetched
  const licence = licences.length ? ` ${many ? 'Licences' : 'Licence'}: ${listed(licences.map((p) => (many ? `${p.title} ${p.license}` : p.license)))}.` : '';
  const shown = blocks.length > 4 ? `${blocks.slice(0, 4).join(', ')} and ${blocks.length - 4} more` : listed(blocks);
  const one = blocks.length === 1;
  return {
    title: `This song needs ${count(packs.length)} sound pack${many ? 's' : ''}`,
    body: `The block${one ? '' : 's'} ${shown} play${one ? 's' : ''} ${titles}${size}, and ${many ? 'those packs are' : 'that pack is'} not on this computer yet. All other blocks are ready.${licence}`
      + (unknown.length ? ` ${listed(unknown.map((p) => p.id))} ${unknown.length > 1 ? 'are' : 'is'} not on AMPLE’s own list, so AMPLE does not fetch ${unknown.length > 1 ? 'them' : 'it'}.` : ''),
    get: many ? 'Get the packs and play' : 'Get the pack and play',
    without: `Play without ${one ? 'this one' : `these ${count(blocks.length)}`}`,
  };
}

/** The label at the top of the page: "1 pack missing". */
export const missingLabel = (packs) => `${packs.length} pack${packs.length === 1 ? '' : 's'} missing`;
export const progressText = (job) => (job.percent == null ? job.step || 'Starting...' : `${job.step || 'Downloading'} (${job.percent} %)`);
