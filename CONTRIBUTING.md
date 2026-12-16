# Contributing

Contributions are welcome, of every kind: bug reports, test runs, listening, testing the algorithms, the Android test and code.
Everything you contribute is under the [MIT License](LICENSE), like the rest of the project.

## Report a bug

Open an [issue](https://github.com/ample-koda/ample/issues) with:

- the version (`ample --version`) and the operating system;
- the song, or the smallest part of it that shows the problem;
- what you heard or saw, and what you expected.

## Run the tests on your machine

AMPLE promises that the same song builds the same sound on every machine. A test run on your machine checks that promise
where our own machines cannot.

```
dotnet test Ample.sln
node --test web/lib/test/
```

Post the result in [Discussions](https://github.com/ample-koda/ample/discussions) (category General, title "Test run: your system"):

- operating system and version, processor, `dotnet --version` and `node --version`;
- the counts of passed, failed and skipped tests;
- for each failed test: its name and its message.

A skipped test names what it needs (a sound pack, a desktop). A test that fails on your machine and passes in our CI is the
report we learn most from.

## Test the algorithms

Compare a block with a reference you trust: another program, a paper, a measurement. Report a difference in an issue with the
numbers, or with both sound files and the song that made ours.

## Listen

Some changes of sound are decided by ear. To join the listening tests, open a discussion in General with the title
"Listening". The A/B files of a test are posted there; you answer which one you prefer, and why.

## Android test

To take part in the test of the Android app, open a discussion in General with the title "Android test". Put no e-mail address
or other personal details in it; how to join is posted there.

## Pull requests

Fork the repository, make the change on a branch and open a pull request. A person reads every pull request before it is merged.
Before you open one, run the tests above and the line-length check below.

## Line length

A diff is read in a narrow column, so a line of several hundred characters is hard to review. These limits apply to the lines a change **adds or edits**. Lines that are already long are left alone; nothing has to be reformatted.

| Files | Guideline | Limit |
|---|---|---|
| `.js` `.mjs` `.cjs` `.ts` `.cs` | 140 | 200 |
| `.css` | 140 | 200 |
| `.html` | 160 | 240 |

- A line over the **guideline** is a warning. A line over the **limit** fails the check.
- A call or object literal with more than three properties goes one property per line. A CSS rule with more than two declarations goes one declaration per line, and a selector list one selector per line.
- A condition that is written twice gets a name (`const busy = a || b;`). A nested ternary or a text longer than about 60 characters goes into a `const` above the line.
- A trailing comment that makes the line too long goes on its own line above it.
- A URL, a `data:` URI and an `import` or `export` line may be long. A table whose rows are meant to be one line each is marked with `long-lines-ok` and the reason, on the line or the line above.
- Generated and third-party files (`vendor/`, `codemirror/`, `docs/help/`, `docs/api/`, `*.min.*`, lock files, `bin/`, `obj/`) are not checked.

Check your change before you open a pull request:

```
node tools/check-long-lines.mjs            # lines added since origin/main
node tools/check-long-lines.mjs --strict   # the guideline fails too
```

Thank you for your interest.
