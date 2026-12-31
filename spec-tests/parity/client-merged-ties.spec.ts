import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Two clips that both count their ties from 0, merged: which pieces go on with an earlier one (TiedNotes). The preview in the browser reads it from the
// version of the song and the word of the clip, without the steps of the migration; TiedNotesTests has the same songs for the build.
const song = (ample: number, word = '') => `composition "Merged ties" { ample ${ample}  tempo 120  master-seed 3 }

midi-clip low at 1 for 2 {
  notes 1:3:1:60:100;tie=0 2:0:1:60:100;tie=0
}

midi-clip high at 1 for 2 {
  notes 1:2:2:72:100;tie=0 2:0:2:72:100;tie=0
}

midi-clip both at 1 for 2 {
  notes low.notes |> merge(high.notes)
${word}}

midi-clip written at 1 for 2 {
  notes 1:2:2:72:100;tie=0 1:3:1:60:100;tie=0 2:0:1:60:100;tie=0 2:0:2:72:100;tie=0
${word}}

plugin-instrument p {
  plugin "no.such.plugin"
  from both.notes -> notes
}

plugin-instrument q {
  plugin "no.such.plugin"
  from written.notes -> notes
}
`;
const legacy = '  tied-notes ample-legacy-v0.3.2\n', byNumber = [false, true, true, true], byPitch = [false, false, true, true];

for (const [name, text, want] of [
  ['an ample 1 song without the word', song(1), byNumber], ['an ample 3 song without the word', song(3), byNumber],
  ['an ample 4 song', song(4), byPitch], ['an ample 4 song with the word', song(4, legacy), byNumber],
] as const) {
  test.describe(name, () => {
    freshServer({ song: text });
    test('the browser preview reads the ties of merged notes', async ({ page }) => {
      await openApp(page, { reset: false });
      const got = await page.evaluate(async () => {
        const store = await import('/app/store.js' as string), preview = await import('/app/clientside-preview.js' as string);
        const out: Record<string, boolean[]> = {};
        for (const title of ['both', 'written']) {
          const node = store.flat().nodes.find((n: any) => n.title === title), order = (notes: any[]) => notes.map((n) => [n.bar, n.beat, n.pitch, n.tie === true])
            .sort((a, b) => a[0] - b[0] || a[1] - b[1] || b[2] - a[2]);
          const read = order(await preview.fetchClipNotes(node, new AbortController().signal, new Map()));
          out[title] = [read[0], read[1], read.find((n) => n[0] === 2 && n[2] === 60), read.find((n) => n[0] === 2 && n[2] === 72)].map((n) => n![3] as boolean);
        }
        return out;
      });
      expect(got).toEqual({ both: want, written: want});
    });
  });
}
