# History parity scenario

1. Save work on garage, create a checkpoint and a locked tag, then peek at an older revision.
2. Expect peek to be read-only and Go to change the active revision explicitly.
3. Save away from a tip and expect an automatic fork; dropping a line archives it for later cleanup.
4. Open a project in which a merge or a promote was cut off (the program stopped in the middle): expect it to be said at the open, with "I have seen this" to end it (web: `history-cut-off.spec.ts`; the Windows Studio follows).
