> Status (2026-12-18): partly built. The operations behind `ample history`, `checkpoint`, `tag`, `fork`, `go`, `peek`, `promote`, `drop` and `cleanup` and the history views of the web UI are built; this page works the design out into a data model, operations, screens and scenarios, and not every screen or operation below exists. [History v1](history.md) holds the decisions (lines, studio and garage, promote, tags, checkpoints, drop and cleanup).

# AMPLE Flux: history management (detail)

![AMPLE FLUX — Try anything, keep everything.](brand/flux/flux-lockup-dark.svg)

**AMPLE Flux** is the name of the source control of AMPLE: the checkpoints, branches, tags, comparisons and merges of a project that this page describes.
Its line is *Try anything, keep everything.* The name is on the start page of the panel, in the list of systems of the wizard, in the web Studio, in the help and in `ample flux`; the menus, the panel,
the status bar and the switches of Serendipity say *source control*, because they also serve a system that is not AMPLE's own; what is stored, the API (`/api/history/*`) and the
commands (`ample checkpoint`, `ample fork`, ...) are as they were. **AMPLE Redux** ([Journal](journal.md)) is another thing: it records every edit by itself,
for undo and recovery. Flux is what you do on purpose: keep a state, try a branch, go back. The words "source control" stay where they explain what Flux is.
The marks and the wordmarks are in `docs/brand/flux` and `docs/brand/redux`.

## 1. Principles
1. **Nothing is lost silently.** Every move is a pointer move recorded in the operation log; only `cleanup` and `purge` remove data, and both are dangerous acts with a dry run, a backup suggestion and typed acceptance.
2. **Everything stays reachable** until it is deliberately removed: any revision, any line (also archived ones), any earlier arrangement of the lines.
3. **Revisions are immutable** and tamper-evident (their id is a hash of content and parent).
4. **A merge goes block by block** (section 16) and never mixes two versions of one block. Lines diverge; one is promoted, or its changes are merged.
5. **Natural navigation is by line, leaf, checkpoint and tag**; hashes are the exception.
6. **Two audiences, one model:** a simple view that shows what matters, an advanced view that shows everything.

## 2. Data model (SQLite in `.ample/history.db`)
```
revision   id (hash of content+parent), parent, line_at_creation, author, time, message,
           kind (save | auto | adopt | migration), content_ref, summary_json
content    id (hash), sources_tree_hash, lock_hash, settings_hash, cuts_json, baked_refs_json, modules_json
line       name, tip, forked_from (revision), role (studio | garage | fork), state (live | archived), created, renamed_from
tag        name, target, type (normal | release | frozen), created_by, created_at          + tag_history(name, target, op, by, at, reason)
checkpoint name, target, auto (0|1), created_at
arrangement id, taken_at, studio_tip, lines_json   one row per promote and fork: where every line stood (so "restore the tree as it was" works)
operation  id, time, by, kind, args_json, before_json, after_json, danger (0..3), reason     the operation log (undo and redo walk this)
tombstone  op_id, scope, what_was_removed_json, size, backup_ref                              what cleanup/purge removed
release    id, tag, revision, sealed_hash, kind (recipe-exact | data-exact), lineage_json
```
- A **revision id** is `hash(parent id + content id + author + time + message)`, so history cannot be rewritten without changing ids; with the `signing` module the id is also signed.
- **Content** is separate from the revision so identical states share rows; sources are stored as a tree of file hashes (a snapshot), not as diffs.
- **Takes and baked data** are not in the database; revisions reference them by hash (take bank, see [Bake](bake.md)).
- **Secrets are never in history;** a revision records only which credential name and version it needed (see section 9).

## 3. What a revision contains
| In the revision | Not in the revision |
| --- | --- |
| Sources (`.amplet`, lyrics, MIDI, chords, packs list), `ample.lock`, cuts, which baked blocks are used, the enabled modules, the layout of the block graph | Credentials, machine-local settings, the cache and scratch, the take bank files themselves (referenced by hash), unsaved drafts, `.ample/project.json` (see below) |

**The rules of the project are those of now.** `.ample/project.json` is no part of a revision. An older song that you look at, compare or bring back has its own text, component
files and other files of that moment, and is checked with the capabilities, limits, `strict`, `experimental` and `observation` settings of the project as they are now: they say what this
project allows today, not what the song meant. They add or take away a problem in the list. A song without such a problem plays the same notes and finds the same takes as before (a refused capability is always an error, a helper cannot catch it).
When an older song shows a problem it did not have then, look at the project settings first.

**Layout-only changes** (moving a block on the canvas) are saved but marked `layout` in the summary, so they do not look like musical changes in the history and can be hidden by a filter.

## 4. Operations (what each does, how risky)
| Operation | Effect on pointers | Undo | Danger |
| --- | --- | --- | --- |
| `save` | new revision on the line you are on (forks by itself if you are not on a tip) | undo | 0 |
| `checkpoint` | adds a light label (renamable, movable, removable) | undo | 0 |
| `tag` | adds a locked label | undo | 0 |
| `go` | moves **here**; if the target studio differs from now, asks "replace studio too?" (default no) | undo | 0 |
| `go --peek` | read-only checkout; rebuilds go to `scratch/` | leave | 0 |
| `fork` | new line from a revision | undo | 0 |
| `promote` | moves **studio**; old tip kept as `archive/studio-N`; no merge | undo | 1 |
| `merge` | brings the changes of a branch into the open one, as a new revision | undo | 1 |
| `drop` | marks a leaf archived | unarchive / undo | 1 |
| `rename line` | renames, keeps `renamed_from` | undo | 1 |
| `re-tag` / `unlock tag` | moves a locked tag; old target in `tag_history` | undo | 2 (typed name and reason) |
| `cleanup` | removes archived leaves and unreferenced data for real | **no** (only from a backup) | 2 (dry run, backup suggestion, typed scope, tombstone) |
| `purge` | removes chosen revisions or credential versions for real | **no** | 3 (like cleanup, stronger for anything holding a sealed release) |
| `undo` / `redo` | steps through the operation log (does not undo cleanup/purge) | redo | 0 |
**Unsaved work** is never a revision. When you move away from unsaved changes, AMPLE takes an automatic checkpoint (a draft revision of kind `auto`, hidden by default) first, so nothing is lost; a crash leaves a draft that is offered back on the next open.

## 5. The History screen (anatomy)
```
┌ toolbar: [Save] [Checkpoint] [Promote] [Fork]  search [___________]  filters ▾   view: (•) Simple ( ) Advanced   [Compare] [Export] [Cleanup]
├ graph (lanes: studio, garage, forks)         ┬ detail of the selected revision
│  ★ = studio   ◯ = here   ⚑ checkpoint   🏷 tag  │  message, author, time, line, tags, checkpoints
│  faded = archived                             │  changed blocks, layout-only flag, takes used
│                                               │  buttons: Go · Look only · Make studio · Fork · Checkpoint · Tag · Compare
├ leaves list (ample leaves)                    ┴
└ status line: here r12 (garage, tip) · studio r9 · 3 unsaved changes · last backup 2 days ago
```
- **Simple view:** the recent revisions plus everything that matters (tips, studio, here, tags, user checkpoints), compressed with "... 14 older" markers. Archived lines and automatic checkpoints are hidden.
- **Advanced view:** every revision, archived lines (faded), automatic checkpoints, ids and parent links, tools and baked counts.
- **Filters:** text (message, block name), author, line, "touched block ...", tag or checkpoint only, date range, kind (save, auto), layout-only on/off.
- **Keyboard:** arrows move along a line and between lines at forks, Enter = go, Space = look only, P = promote, F = fork, C = checkpoint, T = tag, / = search.
- **Everywhere else:** the header always shows the line you are on and the studio revision; the Structure browser (left) is the same data as a tree.

### The branch tree and the "branch laid out" view
- **Structure panel (left), simple view:** only the **path from the root to the branch you are on** plus its **direct leaves** (branches forked from it), and a **+ New leaf under <branch>** button that forks from where you are. Recent revisions of the active branch sit in a collapsed list. This replaces long revision lists in the tree.
- **Structure panel, advanced view:** the whole branch tree (parent to children), archived branches faded.
- **Clicking a branch name** opens the **Branches** tab: one row laid out left to right: the root (`studio`) on the left, an **arrow** to each branch on the path, the focused branch highlighted as **THIS BRANCH**, and its direct leaves stacked on the right. The row scrolls sideways and **starts centred on the focused branch**. Each branch is a box with its tip message, where it forked from, a strip of revision dots (the dot where the next branch forks is outlined, the dot you are on is ringed) and buttons Go, Look, + Leaf, Drop or Unarchive. Clicking another box refocuses the row.
- **Branch manager (dedicated view):** a switch above the canvas replaces the block view with the **whole hierarchy** as a scrollable tree (root left, siblings stacked, any number of leaves per branch and leaves of leaves). Focusing a branch there also centres it in the Branches tab; you can fold subtrees, search, show archived, rename, go, look, add a leaf and drop. The Branches tab under the canvas deliberately shows only the direct line.
- **Parent of a branch** is derived, not stored: the line of the revision its first revision was forked from. Promote only moves `studio`; it does not change who is whose parent.

## 6. Compare
Pick two revisions (or a revision and "now"). The result is **structural**, not a text diff:
- **Blocks:** added, removed, renamed (detected by stable block id), moved (layout only), changed.
- **Parameters:** old to new per block, with the node seed unchanged or changed.
- **Links:** added and removed connections.
- **Takes:** same take hash, different take hash, or baked versus recipe. A changed dynamic block offers **Listen A/B** (plays the two takes, aligned).
- **Text:** the `.amplet` diff as a secondary tab.
- **Verdict line:** "audio probably changed in: chorus_vox, mixer, master" (derived from which blocks and their downstream changed), "nothing audible changed: layout only".

## 7. Search
An index over messages, authors, touched block ids and parameter names (kept in SQLite). Queries like "where did chorus_vox's seed change", "all revisions by alex in October", "everything tagged release". Results open in the graph with the matches highlighted.

## 8. Going back, forking and restoring the tree (worked scenarios)
1. **Go back 5, save, then 1 back and 5 up.** `go ~5` moves here. `save` from a non-tip forks a new line automatically (named from the fork point). `go ~1` then `go +5` follow the path you walked (like a browser's back and forward); at a fork the arrow keys choose a line.
2. **Promote.** garage tip r12 becomes studio. The old studio tip r9 is kept as `archive/studio-r9`. A second garage forked from the new studio and promoted later makes the first garage unreachable in the daily view (still in the graph through "show archived" and in advanced).
3. **Restore the tree as it was.** `go r7` asks: "Should studio be replaced too?" **No (default):** only garage (and other children of studio) come back, as children of the current studio. **Yes:** studio also moves back to what it was at r7, the old studio goes to the archive, `undo` reverses it. This uses the `arrangement` rows.
4. **Experiment that went nowhere.** `drop` the leaf (archived, undoable). Weeks later `cleanup` lists archived leaves with their size and impact; you choose which to remove for real, after the backup suggestion.
5. **Rebuild an old release.** `go v1.0 --peek` opens it read-only; Build runs into `scratch/`; compare the rebuilt hash with the sealed release; leave and everything is as before.

## 9. Credentials have their own timeline
Credentials are not part of revisions. The vault has its own numbered timeline (added, rotated, revoked, by whom) with sealed values. A revision records *which* credential and version it needed; `verify` reports "needs weather_api v2, current is v3". Going back in the project never restores or exposes an old secret. Old credential versions can be purged on their own (dangerous act). See [Backup](backup.md) for how the vault travels.

## 10. Releases in the history
A release is a **locked tag** plus a **sealed release record** (hash, recipe-exact or data-exact, lineage `based on` / `remix of`). It can sit on any line, recommended on `studio`. The history screen marks releases, and the lineage view shows how releases derive from each other (also across projects, by uuid). A sealed release's tag cannot be force-moved; a new revision means a new release and a new tag. Tag protection layers are in [History v1](history.md).

## 11. Storage and size
- Revisions are small (hashes and JSON); the size is the **take bank** and **baked data**.
- `ample size` reports by line and by revision: how much each line uniquely holds, so cleanup choices are informed ("verse-redo holds 1.2 GB that nothing else uses").
- Cleanup candidates: archived leaves, takes referenced by no revision, tag or checkpoint, old `auto` checkpoints beyond a policy (manual for now), scratch and cache.
- Never a candidate without extra confirmation: anything a sealed release, a tag or a user checkpoint refers to.

## 12. Integrity
- Single writer per project (instance lock); SQLite WAL; every operation is one transaction.
- `ample verify-history` recomputes revision ids and checks parents; `ample doctor` includes it (quick: recent revisions; full: all).
- With `signing`, tags and releases are signed; a move made outside AMPLE (editing the database) shows up as "not set by the owner".
- A rolling daily copy of `history.db` protects against corruption.

## 13. Export and mirror
- **Export a slice** (`ample export --scope line:garage` or `tag:v1.0` or `checkpoint:"chorus works"`) as a `.ample` file with chosen contents; opening it creates a new project or, later, imports the line into an existing one (see Future ideas: pull and push).
- **Git mirror** (module): one-way mirror of lines and tags with the release hash in annotated tags; conversions both ways keep raw git objects for a lossless round trip.

## 14. CLI twins
```
ample log [--all] [--tree]        ample leaves [--all]        ample go <line|leaf|~N|+N|checkpoint|tag|hash> [--peek] [--with-studio]
ample save -m "..."               ample checkpoint ["name"]   ample checkpoints      ample tag <name> [<rev>]   ample tag --history <name>
ample fork [<name>]               ample promote [<rev>]       ample drop <leaf>       ample unarchive <leaf>     ample cleanup
ample compare <a> <b>             ample undo / redo           ample ops               ample size              ample verify-history
ample export --scope <line|tag|checkpoint> --contents sources,baked,takes,history
```

## 15. Open questions
1. Should a **timeline scrubber** (drag through revisions with a quick audio preview of the master) be part of v1 or a later nicety?
2. How long are **auto drafts** kept, and when are they thinned (manual for now; propose a gentle default later)?
3. Do **layout-only** changes get their own revisions, or are they folded into the next real change?
4. Should compare show **sound** differences measured on the rendered takes (loudness, spectral change) next to the structural ones?
5. Is the **operation log** shown to the user as a full panel, or only through undo and redo and the Log tab?

## 16. The acts in Serendipity (as built)
With source control on (section 18), the desktop app does every act of the history itself, on the project that is open; no AMPLE server is needed. A project that is a copy of one on a server
keeps its history there: Serendipity says so and does nothing here. Every act is a step in AMPLE Redux.

| Act | What it does | What it asks |
| --- | --- | --- |
| Checkpoint | Keeps the source files as they are now, on the branch you are on. | A name, and what goes in: all work (open files with changes and recovery drafts are saved first; the state on the disk can be kept first as a checkpoint of its own) or the saved files only. When nothing changed it offers a tag on the newest checkpoint. |
| Checkpoint in the Source Control panel | The same, of the files that are ticked in the list. The others stay as they are and stay in the list. All open files are saved first. The first checkpoint of a project always holds everything. | Nothing: the message is typed in the panel. |
| Restore this checkpoint | All files as they are in that checkpoint, as a new checkpoint on the branch you are on. A module that the checkpoint does not hold stays. | Whether to do it, and what to do with work that is not saved. What is on the disk and not in a checkpoint yet is kept in one first. |
| Discard all changes | Every changed file as it is in the newest checkpoint, also a removed one. New files stay. *Undo discard* in the panel brings the changes back until the project is closed; a file that changed since is left alone and named. The button is there while there is something it can bring back. | The list of files. |
| Rename a branch | Another name for the branch; its checkpoints and tags stay. studio and garage keep their names. | The name. |
| Go here, go to a branch | Puts the files of that branch into the project. A checkpoint where no branch ends gets a new branch. | What to do with work that is not saved, and which branch when several end there. |
| New branch from here | A new branch at that checkpoint, with or without going there. | The name. |
| Tag | A locked name on a checkpoint. | The name and, if you like, why. |
| Make a branch the main branch | studio gets a new checkpoint with the files of that branch: the one you chose, or the open one. On studio itself it asks which branch. No merge. | Shows three parts, each only when it holds something: *Leaves the song* (the checkpoints that only studio has and, with studio open, what is saved without a checkpoint or not saved; Enter then cancels), *Files that change*, and *Not included* (with the branch itself open: its work that is not in a checkpoint). If the branch got another checkpoint in the meantime, it stops and nothing changes. A dropped branch is refused, and nothing is made when both hold the same files. |
| Drop a branch | Puts the branch away; its checkpoints stay. The branch that is open and studio cannot be dropped. | Nothing: the notice that says it has *Undo*. |
| Bring back | Undoes the drop of a branch, also later. | Nothing. |
| Move or remove a tag, clean up the history | Dangerous acts. | The dialog below. |

The message of a checkpoint cannot be changed: the id of a checkpoint is computed from its message too, and `history.db` refuses a change of a checkpoint. A tag adds words to it.

**Work that is not saved.** Before other files come into the project, Serendipity names every open file with changes and every recovery draft, also of files that
are not open. *Save first* writes them all, *Discard them* leaves them behind (their text stays in AMPLE Redux), *Cancel* changes nothing. A draft of a file
that was changed in the meantime is never written over it without a question. When a file cannot be saved, nothing is switched.

**Automatic checkpoints.** Work that is saved but in no checkpoint gets an automatic one before the switch, on the branch you leave, and the message says so. The normal view of
History leaves these out, unless a branch ends there, a tag is on it or you are there; *Advanced view* shows them.

**The open files follow.** After a switch every open tab shows the text of its file. That is one step of Undo: Undo brings your text back as a change that is not
saved. The tab of a file that the branch does not have closes, and the status line names it.

**One dialog for every dangerous act**, also for removing old backups and restoring a backup into this project:
- It lists what will change and what it says about a backup, with the age of the last one.
- *Make a backup now* is there when a backup folder was chosen on this computer (**Project > Backups**).
- *Do it* stays off until the text is typed exactly and a reason is given. AMPLE never fills these in. The reason is kept in AMPLE Redux.
- If the project changed since the dialog showed it, the act is refused, the new list is shown and must be accepted again.
- When the project asks for an automatic backup before dangerous acts, it is made first and a backup that fails stops the act. It only goes into the folder you
  chose on this computer: a project file can never name another folder, and the dialog says so when the two differ.

## 17. The history views in Serendipity (as built)
The menu **Source Control**, the command palette and the shortcuts below open the views while source control is on (section 18); each one is a tab beside the songs. They show the same history as the web
Studio and follow it: a checkpoint or a new branch is in every view at once, also when another program made it and you open the view again.

| View | Keys | What it shows |
| --- | --- | --- |
| Source Control | Ctrl+Alt+G | The panel for the daily work: the branch, the changed files, a checkpoint with its message, and the newest checkpoints. |
| Branches | Ctrl+Alt+B | Every branch as a box in a tree: what it was forked from, the message of its tip and its latest checkpoints as dots. |
| History | Ctrl+Alt+H | Every checkpoint, with a lane per branch, or as a list with the newest first. A thin line runs from a merged branch to the checkpoint of the merge. |
| Compare | Ctrl+Alt+D | Two states next to each other: the files that differ with how many lines do, and the lines of the chosen file. One side can be the project as it is now. |
| Checkpoint | Ctrl+Alt+S | The act of section 16. |

**Branches.** A click chooses a branch and marks its path to the root; a double click or Enter goes to its tip. The arrow keys walk through the tree: left folds
a branch and then steps out, right unfolds and then steps in. The search looks at the names and at the message of the tip. *Show dropped* adds the branches that
were put away; *Bring back* returns one. A branch whose newest checkpoint was merged says into which branch, until it gets a new checkpoint. It names a branch that holds that work now: when the branch that
merged it went back to before the merge, and a branch that was made after the merge kept it, that one is named. The line of the merge stays in History either way. A click on a dot shows that checkpoint in History.

**History.** The normal view shows the recent checkpoints and what matters (tips, studio, where you are, tags); a dashed line runs over checkpoints that are left out.
*Advanced view* shows all of them, also of dropped branches, with their ids. Beside the graph is the chosen checkpoint: its branch, tags and time, its AMPLE Redux
record, its files and what changed in each since the checkpoint before. The choice stays when the history changes; when it is where the project is, it goes along,
and after a restore it is the checkpoint that was made. A double click on a file, or *Changes* for all of them, opens Compare with the checkpoint before it
on the left. A right click on a file has *Compare with now* too, where the file can be put back.

**A checkpoint and AMPLE Redux.** It leads to the record that made it (*Show AR-12*). In AMPLE Redux a chosen step leads back to the checkpoint it made, or else
to the first checkpoint that was made after it; the button says which of the two it is.

**Compare.** Each side is a branch (its newest checkpoint), a tag, a checkpoint or *Now*: the open text, also when it is not saved, and otherwise the file on the disk. A
binary file is named as one, and a file of which only the line ends differ says so. When you choose again while the first answer is still being read, only the newest
choice is shown. *Compare B with now* keeps the state on the right and puts now beside it. *Files and restore...* in the menu of a checkpoint, a branch or a tag opens Compare
with now; for a branch and a tag the picker has all of its checkpoints.

*Restore this file...* is there while one side is *Now*. It asks first, with the older text on the left, and puts the text into the open file as one change that Undo takes
back. A file that was removed is made again. The comparison reads *Now* again after it, after a save and when the tab comes to the front.

**The lines of a comparison** (in Compare, the Source Control panel, AMPLE Redux and the questions that show two texts). The old text is on the left. Both sides scroll
together, and a grey gap stands where only the other side has a line. In a line that changed the characters that differ are marked stronger, and the view opens at the first
one, also when it is far to the right. F7 and Shift+F7, or the two arrows, go to the next and the previous change. A line that changed counts as one changed line.
*Unified* shows both texts below each other.

**The Outline** lists the branches and tags too: a click shows one in Branches or in History, a double click goes there, a right click opens the same menu.

### Search in the history
The box at the top of History searches every checkpoint: its message, its branch, its tags, its id and the paths of the files it changed. Every word must match, in any order. The checkpoints that match
are shown as a list, newest first, also the ones that the simple view leaves out. A checkpoint that is asked for from elsewhere clears the search when it does not match.

### The Source Control panel, the status bar and the marks
The panels left of the open files (Project, Source Control, Toolbox, Templates and Outline) have their tabs in one strip on the left edge, read from top to
bottom as in Visual Studio. When the window is too low for all the names, the strip gets a second column. The arrow keys go along the tabs. A panel can be dragged to any
side: a group on the left has the strip, a group on the right or below has its tabs in a row. A layout you saved before gets Source Control right after Project.

While source control is off the panel is a start page that says what source control is, with
**Turn on source control…**. While it is on it shows, from the top:
- the **branch**, a list to switch to another one (it asks about work that is not saved first) and a button for a new branch;
- the **message** and **Checkpoint** (Ctrl+Enter in the message). A checkpoint saves the open files first. *Checkpoint and tag* gives the new checkpoint a name too;
- the **changes** since the newest checkpoint, each with a letter: A is new, M is changed, D is removed. An open file with changes that are not saved is in the list
  as well. A double click or Enter compares the file with the newest checkpoint, as a tab that follows the file while you work; a new file opens. The right-click
  menu has *Open*, *Compare with the newest checkpoint*, *Discard changes…* and *Copy path in the project*;
- the **latest checkpoints**, with *Show all checkpoints* for the whole history, and links to Branches and Compare.

*Discard changes* asks first and shows both texts. It puts the file back as it is in the newest checkpoint and saves it; Undo in the open file brings your changes back.
A removed file is made again. A new file has no older version, so it stays.

The **status bar** shows the branch and the number of changed files at the right; a click opens a menu with the branches, the panel and the history. While source control
is off it says *Add to source control*. The **Project** panel has the same letters beside the changed files. The list is read again after a save, after an act, when
a file changes on the disk and when the window comes to the front.

The menu, the palette and the shortcuts follow the state. While it is off the menu has only *Turn on source control…*, and a shortcut of a view changes nothing: it says why
and shows the panel. A project where it is off gets one line about it under the toolbar, each time you open it, until you
click *Don't show again* (kept per project, on this computer) or have turned source control on there once.

### Samples
A checkpoint keeps the texts of the project, and the **name and checksum** of every sample those texts name: audio, SoundFonts, modules, SFZ maps and what a map, a
folder or a tracker brings along. The samples themselves are not copied.

After going to a branch, restoring a checkpoint or making a branch the main one, the Studio says which samples are missing or are another file now. *Look only* says
it in its bar, and `ample go` and `ample peek` write a line for each.
- A sample that changed while no text changed makes no new checkpoint.
- Not covered: sounds of a pack, files outside the project, and a sample that could not be read when the checkpoint was made.
- A checkpoint from before AMPLE kept this says nothing about its samples.

### Merging a branch
*Merge into garage...* in the menu of a branch, or *Merge a branch into the open one* in the menu, brings the changes of that branch into the open one. AMPLE compares both with the
checkpoint where they parted:
- A block that only one of the two changed, added or removed is taken from that one. A block is taken as a whole, with the comment right above it. The composition line and helpers count as blocks.
- A block that both changed in another way is a choice: *What differs* shows both, and no side is chosen beforehand. A block that got another name counts as removed and added.
- In the Studio each side has a Play button. You hear the whole song with that side and with the other choices as you made them; a choice that is still open sounds as on the
  open branch. Hearing a side does not choose it. *Play the result* plays the song after the merge, and next to it the open branch as it is now. Switching goes on at the
  same bar, and a choice you make while the result plays is heard at once. A version is built the first time it is heard; no file of the project changes before *Merge*.
- Where a block is on the board is never asked: the open branch keeps its places, new blocks bring theirs.
- Another file than a song (`.amplec`, `.txt` and so on) is taken as a whole.
- An error that a song has only after the merge, such as a link to a block that is gone or an import of a file that the other branch removed, is shown before anything is written.

The result is a new checkpoint. Saved work without a checkpoint gets an automatic one first, and the other branch stays as it is. A later merge starts from this one, so a choice is not asked twice.
Two branches that each merged an older state of the other have no single place where they parted. AMPLE then shows everything in which the two differ: a choice
where both have the block, and as something that comes along where only the other branch has it (also a block that the open branch removed).
The command line has `ample merge <branch>`: it shows the same, `--take` and `--keep` name the blocks, and `--yes` does it.
When the merged song has errors that neither branch had, `--yes` alone merges nothing and ends with exit code 1; `--with-errors` merges all the same.
The web Studio has no merge.

### Look only
*Look only* opens an older checkpoint read-only in a tab of its own, with a bar that says what you are looking at. The bar has *Then* and *Now*, a list of the texts
of that state and *Exit preview*.
- Everything you see is of that state: the views, the properties, the modules and components it imports and its `ample.lock`. Files that the project has now but
  not then are not found.
- *Play* builds the older song and plays it. *Then* and *Now* switch between that song and the song as it is now, also what is not saved, at the same bar. Both are built in a
  temporary folder, so no file of the project changes; the takes go into the takebank, and a second time they are there already.
- The samples are those that the project has now: a checkpoint does not keep samples. The bar names the ones that are missing or are another file.
- *Play* always builds the whole song here, also when Fuse or Pulse is chosen. A block on its own is not played.
- Building, saving, checkpoints, promoting, new branches from the menu and every change of the song are off. An act that goes somewhere (*Switch to*, *Create a
  branch here and switch*) leaves the preview first and then asks about work that is not saved.
- Your open files stay open behind it. *Exit preview*, the shortcut to close a tab, or opening another project ends the preview, and your files are there again
  exactly as they were, with the text that was not saved, the caret and every step of Undo.

## 18. Source control is a choice in Serendipity (as built)
In Serendipity source control starts **off** in every project, also in one that has a history already. The web Studio and the server are not changed: they keep
the history as always.

**Off** means that Serendipity makes and reads no history: no checkpoint on Save all, no first checkpoint, no act. Undo, AMPLE Redux and backups are not source control
and go on as always. A history that exists stays in the project untouched.
The assistant sees no saved points either; it can still search AMPLE Redux. The file `.ample/history.db` can be there while source control is off: AMPLE keeps the
takes of your builds in the same file.

**Turning it on** is a wizard of four steps, and nothing changes before its last button:
1. *What it does*, and the system (with one system it is shown, not asked).
2. *This project*: the folder, the files that are kept, what is not kept, and the history when there is one ("23 checkpoints, branches garage and studio"). Without a
   history you name the first checkpoint.
3. *Preferences*: a checkpoint on Save all (on), a backup folder (may stay empty), and whether projects you make from now on start with it (off).
4. *Summary*, and **Turn on**. When something fails the reason is shown and it stays off. Closing the window while it works stops the work first.

The preferences are also in **Project > Project settings**, with the button to turn it off. Turning it off keeps the history; when you turn it on again you go on from there.

**Where the choice is kept.** In the project itself, in `.ample/source-control.json` next to the history, as `.git` does it. When you move or copy the folder, on or off
goes along. A project where nobody turned it on is off, also one with a history.

```json
{
  "format": 1,
  "provider": "ample"
}
```

`provider` is `ample` or `off`. The file can come from someone else, so AMPLE trusts nothing in it:
- It reads at most 4096 bytes, and only the format number and the name of a system it has itself. Anything else in the file is not looked at. There is no path, program
  or command in it.
- A file that is broken or names an unknown system means off, and Serendipity says so. Turning source control on again writes a good one. A file of a newer AMPLE also
  means off, and is not written over. A link in its place, or in the place of `.ample`, is not followed.
- Opening a project that is on writes nothing in its history and runs nothing: no checkpoint, no first checkpoint, no repair. When the project has no history yet, the first
  checkpoint you make starts it. A history an older AMPLE made, or one a crash left half-written, is only repaired by an act of yours.

**What stays on this computer**, in `settings.json` of your AMPLE folder (`%LOCALAPPDATA%\ample` on Windows, or `AMPLE_HOME`):

| Name | Where | Values | Starts as |
| --- | --- | --- | --- |
| `sourceControl.checkpointOnSaveAll` | `projects`, under the full path of the project folder, or `defaults` for every project without its own choice | `on`, `off` | `on` |
| `sourceControl.confirmed` | `projects`, the same | the system you turned on here | nothing |
| `sourceControl.newProjects` | `defaults` | `off`, `ample` | `off` |

These are [system-user settings](system-user-settings.md). When that file cannot be read, Save all makes no checkpoint, and Serendipity never writes over it. A copy of a project on a server cannot have source control: the
history is there.

**What takes on or off along:**

| When you | On or off |
| --- | --- |
| move or copy the project folder | goes along |
| make a backup and restore it, in a new folder or in place | goes along: it is as it was when the backup was made |
| export the project as an `.ample` archive and import it | goes along |
| export or import an `.ampletx` package | stays behind, like the history. An import that names the file is refused |
| open a project of a server (the local copy) | stays behind: the server sends nothing of `.ample` |
| make a new project or a song from a template | does not apply: a new project starts as you chose for new projects |

### What another system must supply
The window and the session only know `ISourceControlProvider` and `ISourceControl` (`src/Ample.Serendipity/SourceControl.cs`). AMPLE's own history is the only system
that ships. The tests have a second one with other features, which shows that nothing else has to change. A system such as git must supply:
- a name for the state file (small letters, digits and dashes, at most 32), a name and a description for the wizard, and the reason when it cannot be used (the program is not installed, the folder is part of
  another repository);
- a plan that changes nothing (files kept and not kept, the branch, the history that exists) and a set-up that never changes a history that exists;
- the reads: branches with their checkpoints, the files of a checkpoint, the differences between two states, the changed files on the disk, and the saved text of one file;
- the general acts: checkpoint, new branch, go to a branch;
- its `SourceControlFeatures`, with the interface of each one: promote, drop and bring back, clean up, tags, a checkpoint of some files. The session refuses an act of a
  feature that is not there, and the views hide it.

**A yes per computer.** Only `ample` is on because a project says so. Any other system is off until you turn it on for that project on this computer
(`sourceControl.confirmed`), also when the folder says it is on and after you moved it. The session asks this before it opens the system, so a new one cannot forget it. Its
`Unavailable` runs only after that yes, except in the wizard, where you are choosing it.

**Running git needs its own security review before it ships.** At least: the path of the program comes from this computer and never from the project; every argument is
its own item in an argument list and never part of a command text; the configuration and hooks of a repository from someone else are not followed (a repository can
name programs in them); and the environment it gets holds no secrets.
