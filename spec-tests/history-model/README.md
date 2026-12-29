# The history model, shared by the web and the native Studio

What the history views draw is worked out twice: in `web/app/history-model.js` (with `web/lib/history-go.mjs`, `web/lib/peek-songs.mjs` and
`web/app/diff.js`) and in `src/Ample.Serendipity/HistoryModel.cs` and `CompareModel.cs`. These vectors hold the two to the same answers.

- `histories.json`: a project history and what follows from it: the order of the lines, the line of every revision, the parent, path and children of
  every line, the revisions of the recent and the advanced view, the choices of Compare, and where "Go here" leads.
- `texts.json`: the short id, the time in a time zone, and the songs Look only offers.
- `diff-counts.json`: the added and removed lines of two texts.

Read by `web/lib/test/history-model.test.mjs` and by `HistoryModelTests` (`tests/Ample.Storage.Tests` on every system,
`tests/Ample.Serendipity.Tests` for the Studio itself). A rule that changes on one side gets its case here first.
