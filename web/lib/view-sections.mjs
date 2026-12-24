// The sections of a song (the `section "Drop" at 33 for 32` lines of the view block) as the pages ask about them, pure and tested without a DOM. The rules and the edits
// of a section are in src/Ample.Language/SongEdits/SongSections.cs (docs/song-edits.md). @ample:view-sections

/** A name for a new section that no other section has: Section 1, Section 2, ... */
export function freshName(list) {
  const names = new Set(list.map((s) => s.name));
  for (let n = list.length + 1; ; n++) if (!names.has(`Section ${n}`)) return `Section ${n}`;
}

/** The section that holds a bar, or -1. */
export const sectionAt = (list, bar) => list.findIndex((s) => bar >= s.at && bar < s.at + s.length);
