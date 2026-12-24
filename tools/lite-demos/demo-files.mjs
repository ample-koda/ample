// What make-demos.mjs may write: a demo that is in web/remix/demos and was changed there by hand stays as it is, unless its id is named with --over. Pure; web/remix/test/demo-files.test.mjs.

/**
 * demos: [{ id, _files: { name: text }, ... }] as the script makes them; catalog: the entries there are; read(id, file) gives the text that is there, or null; over: ids to write anyway.
 * Gives { write: [[id, file, text]], catalog, kept: [ids that differ and stay] }.
 */
export function planDemos(demos, catalog, read, over = new Set()) {
  const write = [], kept = [], next = catalog.slice();
  let after = -1;   // a new demo comes behind the one before it in the script
  for (const { _files, ...entry } of demos) {
    const at = next.findIndex((d) => d.id === entry.id), files = Object.entries(_files);
    const mine = at < 0 || over.has(entry.id);
    if (mine) for (const [file, text] of files) write.push([entry.id, file, text]);
    else if (JSON.stringify(next[at]) !== JSON.stringify(entry) || files.some(([file, text]) => read(entry.id, file) !== text)) kept.push(entry.id);
    if (at < 0) next.splice(after + 1, 0, entry); else if (mine) next[at] = entry;
    after = next.findIndex((d) => d.id === entry.id);
  }
  return { write, catalog: next, kept };
}
