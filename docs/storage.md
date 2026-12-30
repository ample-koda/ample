# Storage: the takebank, protection and clean-up

> Status (2026-10-11): overview, protection rules, clean-up (UI, CLI, API), soft limit, options, size and time estimate, compressed takes and the data path on another drive are built. Finals are also built; see [Finals](finals.md). Remaining storage plan parts: plan/storage.

Every render is kept as a take in `.ample/data`, so a song never renders twice. Over time that adds up (a dubstep session of a day reached 22 GB). The Storage page (Projects, Storage) and `ample storage` show where the space goes and give it back safely.

## What is never removed
One function decides (`StorageService.Classify`); nothing else does. A take is **protected** when it is:
- **chosen** (the selected take of a block), a **variant** or part of a regeneration decision;
- **baked or pinned**: its id is named in a song or module of the project, or in any history revision (so tags, checkpoints and releases keep their takes);
- the **current take of a block** (the newest), and the takes it was **made from**;
- a **final**;
- **younger than the keep window** (default one hour), so a running build or an open preview is never touched.

Everything else is reclaimable: **superseded** takes (an older take of a block that has a newer one, beyond the "older takes to keep" option) and takes whose **data is already missing**. A removed take is tombstoned (its record and plan stay) and its data is deleted (or moved to the archive folder); when the song needs it again it simply renders again.

Never touched: the `renders/` folder and every other file of yours.

## Dry run, impact, progress
- **Studio:** Projects, Storage: a bar (protected / can be given back), the reasons, the free space of the drive; "See what a clean-up would do…" shows the impact (takes and GB per reason and per block, free space before and after, what stays protected); "Clean up" runs it in the background with a **progress bar** and **Cancel** (it stops between items and leaves a consistent store).
- **CLI:** `ample storage show`, `ample storage clean` (dry run, prints a fingerprint), `ample storage clean --accept <fingerprint>`, `ample storage settings --soft-limit-gb 10 --keep-superseded 1 --archive-path D:\ample-archive --auto-clean on`.
- **API:** `GET /api/storage`, `POST /api/storage/plan`, `POST /api/storage/clean` (the fingerprint of the dry run must still match), `GET /api/storage/status`, `POST /api/storage/cancel`, `POST /api/storage/settings`; progress also goes to the event stream (`storage.progress`, `storage.done`). With `song` (and `withImported`) instead of `reasons`, plan and clean do Build > Clear the takes of this song, for the desktop and the web Studio with one rule; no build of the server runs while the takes go.
- Temporary working files (finished AI tasks, `.ample/tmp`) older than a day are part of the dry run.

## Soft limit
`softLimitGb` (default 10; 0 is off) deletes nothing by itself: when the project is over it, or the drive has less than 5 GB free, the studio shows a hint with the real numbers and the CLI says so.

With `autoClean` on (the default), the native Studio keeps the takebank under the soft limit: after a build that leaves it above, the data of dropped takes goes first, then the oldest takes a clean-up may remove, until it is under again. Protected takes never go. The status line says how many takes went and how much was freed. Turn it off with `ample storage settings --auto-clean off`.

A clean-up of the whole project also removes the data of takes that were dropped before (a clean-up that stopped halfway leaves it); the dry run lists it as `dropped`.

## Options (`.ample/storage.json`, also in the Storage page)
| Option | Default | Meaning |
| --- | --- | --- |
| `softLimitGb` | 10 | size above which a clean-up is suggested |
| `autoClean` | true | after a Studio build over the soft limit, the oldest reclaimable takes go |
| `keepSuperseded` | 0 | older takes of each block that stay besides the current one |
| `keepMinutes` | 15 | the take a block had before its current one stays this long (an open preview may still play it); older takes are not kept by it |
| `archivePath` | none | a clean-up moves the data here instead of deleting it |
| `dataPath` | none | the takebank on another drive |
| `intermediates` | compressed | `compressed` or `wav`: how new WAV takes are stored |
| `silenceRuns` | true | configured in the file; the current renderer does not read this option (F2) |

## Smaller takes
- New WAV takes (64 KB and up) are stored compressed: a lossless container (16 bit byte planes + Brotli). The decoded bytes are exactly the bytes that were rendered, so the content address, plan ids and take ids do not change, and silence and quiet passages shrink to almost nothing; a measured sample of a real project went from 303 MB to 89 MB (29 percent).
- Takes made before this stay plain until you run **Projects, Storage, Compress the existing takes** (or `ample storage compress`): lossless, each file is decoded and rehashed before it replaces the plain one.
- The option `intermediates` (`compressed` default, or `wav`) turns it off for new data. The same data is stored once whatever it is called (content addressing); the overview counts take rows that share data.

## The takebank on another drive
`ample storage move D:\ample-takes\song` (or the Storage page) moves the take data there with progress and sets the `dataPath` option; `ample storage move -` moves it back. New data goes to the new place at once, reads look in both places while it moves, and a stopped move continues when run again. When the folder is not reachable (an unplugged drive) a write says so (AMP5603) and what is missing renders again.

## Writers per disk
A build stores its takes beside the rendering. Each physical disk gets its own writers, so takes for two disks are written at once, and one disk does not get more writes at once than it is set for (1 by default, 1 to 4). Pulse segments go through the same writers, before the takes that wait on that disk.

- `ample storage disks` lists the disk of the take folder (and of the archive folder) with its kind (SSD, HDD, network) and its writers.
- `ample storage disks --disk disk:3 --writers 2` sets a disk; `--disk D:\takes --writers 2` sets a folder (it then counts as a disk of its own); `--writers 2` alone sets the default; `--writers -` removes an entry.
- The Storage page has the same choice for the take disk ("Writers at once on the take disk").
- The setting is per person, in `disks.json` in the AMPLE user folder, not in the project.
- When the disk cannot be told for sure (a volume over several disks, an APFS container on macOS), the key says so; at worst two writers then share one disk.

## Extra take folders on other disks
Takes can also go to folders on other disks, next to the project's own take folder. New data goes to the folder whose disk has the fewest writes running or waiting; reads look in every folder.

- `ample storage roots --add D:\cache --cap-gb 50` adds a folder (a full path) with a cap; `--remove D:\cache` stops using it (its data stays and is no longer read); `ample storage roots` lists them with used and free space.
- Each project gets its own folder inside: `<folder>/<project name>-<12 hex>`, so several projects can share one extra folder.
- A folder gets no new data when it is not there, when its disk has less than 2 GB free, or when it holds its cap (counted every 5 minutes, plus what was written since).
- A folder that is not there (an unplugged drive) is a miss: its takes render again when needed.
- The setting is in the project's `storage.json` (`extraRoots`). The Storage page lists the folders.
- The choice is speed only: a take id is the same whichever folder holds the data.

## Folders outside the project need a yes
A project can come from someone else, and its `storage.json` can name any folder: `dataPath`, `archivePath`, `extraRoots`, `movingFrom`. AMPLE uses such a folder only after you decided about it **on this computer** (security finding SA-05).

- The Studio asks when the project opens: keep the takes in the project (the safe answer, chosen first), use another folder in its place (a project made on another setup), or use the folder as it is.
- Until you decide, nothing outside the project is read or written: the takes stay in `.ample/data`, a clean-up and a move wait (AMP5613), and a build on the command line says so.
- A folder on another computer (`\\server\share`) is not even looked at before you accept it: on Windows, looking signs you in there.
- A system folder, the root of a drive, a private `.ample` folder and a path of another kind of computer (`D:\takes` on Linux) cannot be accepted; use another folder in its place. A whole network share (`\\server\takes`) can; the share of a whole drive (`\\server\C$`) cannot.
- A link inside or outside the project is shown with the place it leads to, and that place follows the same rules. Your answer holds for that place: when the link leads somewhere else later, AMPLE asks again.
- The project's own `.ample`, a folder in it (`.ample/data`, `.ample/takes`) or its database can be a link too. When it leads out of the project, AMPLE does not open the project before you accept it
  (AMP5613): the Studio asks, and on the command line the message gives the line to run. Did you put the takes on another disk with a link of your own? Then accept it once. Otherwise remove the link.
- A folder you set yourself (the Storage page, `ample storage move`, `settings --archive-path`, `roots --add`) counts as accepted. Changing another option never accepts what the project brought.
- The answers are in `accepted-storage-folders.json` in the AMPLE user folder, per project folder. The project's own file does not change. A copy of the project in another folder asks again.
- Change an answer on the Storage page (**Change…**), in the native Studio under Project storage (**Folders…**), or with `ample storage folders --accept <folder>`, `--replace <folder> --with <folder>` and `--in-project <folder>`; without an option it lists them.
- After an update, a project of your own that already uses a folder on another drive asks once too.

## Estimate and disk check before a build
- `GET /api/build/estimate?path=` (and the first line of every full build in the build log) says how many blocks have to render, about how many GB they will store and how long it takes. At first this is an **educated guess** from the length of the song (a stereo WAV per block; light blocks fast, GM, plugin and AI blocks slow); after each finished build the per-type size and render pace are updated with an exponentially weighted average (alpha 0.3) in `.ample/analysis/build-stats.json`, so the next estimate says "from N earlier builds". The stats are per project, not per machine.
- A build of more than 2 GB asks first. A build that does not fit on the drive of the takebank (the estimate plus 20 percent) is refused before anything is written (AMP5604) with what a clean-up could give back; small builds skip the check.
- The build log reports the progress with an estimate of the time to go.

## Errors
A full disk gives AMP5600 ("not enough free space on the drive of the takebank") and an unwritable store AMP5601, with the block named, instead of a bare I/O error.

## Clean-up safety rules (audit 2026-10-20)

- Anything the clean-up cannot read (a source file, a history revision, a file in `.ample`, `storage.json`) stops the plan with AMP5606 and nothing is removed; it never guesses "nothing there".
- Protected as well: take ids written in any file of any history revision (also of dropped lines), in finals, in assistant proposals and sessions under `.ample`, in sources of any size, and every id written anywhere in a plan (inputs).
- The archive folder must be separate from the take data folder (AMP5603). `ample storage move` only moves take data files (64-digit hex names in two-digit folders), refuses a destination inside or around the old folder, verifies each copy byte for byte before deleting the source, and never deletes a file that is its own copy.
- Temporary files: only direct children of `.ample/tmp` and `.ample/ai/work|validate|audio`, untouched for a day (newest file inside counts), never through a link, and never the folder of an AI task that is not yet applied, rejected or cancelled.
- Not protected on purpose: the AMPLE Redux journal (`.ample/blackbox`) is not read; its sources come back through the history revisions. A build running at the same moment is covered by the one-hour window, not by a lock.
