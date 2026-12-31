#!/usr/bin/env bash
set -euo pipefail

# Older Node versions (the CI runner's) do not know --test-isolation: pass it only when this Node lists it (as check-all.ps1).
node_isolation=()
if node --help | grep -q -- '--test-isolation'; then node_isolation=(--test-isolation=none); fi

full=0
skip_tests=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --full) full=1 ;;
    --skip-tests) skip_tests=1 ;;   # build, format and the node and spec checks only: the test projects and the browser tests run in the public CI
    *) echo "usage: $(basename "$0") [--full] [--skip-tests]" >&2; exit 2 ;;
  esac
  shift
done

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
solution="$repository_root/Ample.sln"
echo "check-all: repository root $repository_root"
source_revision="${GITHUB_SHA:-unknown}"

# dotnet picks its SDK from the folder it runs in: run inside the repository, where global.json pins the SDK (see check-all.ps1)
cd "$repository_root"

# A run is evidence only for the tree it ran on, so the first and the last line name the commit and say whether the files are the ones of that commit. The last line
# also names what this run left out; without that line the run did not pass.
tree_state() {
  local commit changed
  if ! commit="$(git rev-parse HEAD 2>/dev/null)"; then echo 'no commit (not a git checkout)'; return; fi
  changed="$(git status --porcelain | wc -l | tr -d ' ')"
  if [[ "$changed" -eq 0 ]]; then echo "commit $commit, clean"; else echo "commit $commit with $changed changed or new file(s)"; fi
}
# What the files hold, not only how many are changed: a file that was changed already and changes again gives the same number.
tree_content() {
  git rev-parse HEAD 2>/dev/null || return 0
  { git diff HEAD --binary --no-ext-diff; git ls-files --others --exclude-standard; git ls-files --others --exclude-standard -z | xargs -0 -r git hash-object --no-filters --; } | git hash-object --stdin
}
left_out=''
leave_out() { echo "$1 skipped$2."; left_out="$left_out; $1"; }
tree_at_start="$(tree_state)"
content_at_start="$(tree_content)"
echo "check-all: $tree_at_start"
dotnet restore "$solution"
dotnet build "$solution" --no-restore -warnaserror -p:SourceRevisionId="$source_revision"
# Serendipity (the native Studio) is in the solution without Experimental (since 2026-12-15): build it with warnings as errors too (Experimental, so Perform and the demos
# are compiled; EnableWindowsTargeting lets Linux build the Windows project). Serendipity only and incremental: a few seconds when nothing changed.
if [[ -f "$repository_root/src/Ample.Serendipity/Ample.Serendipity.csproj" ]]; then
  dotnet build "$repository_root/src/Ample.Serendipity/Ample.Serendipity.csproj" -warnaserror -p:Experimental=true -p:EnableWindowsTargeting=true -p:SourceRevisionId="$source_revision"
fi
if [[ "$skip_tests" -eq 1 ]]; then
  leave_out 'test projects' ' (--skip-tests)'
elif [[ "$full" -eq 1 ]]; then
  dotnet test "$solution" --no-build -p:SourceRevisionId="$source_revision"
else
  dotnet test "$solution" --no-build --filter '(Category!=Performance)&(Category!=Chaos)' -p:SourceRevisionId="$source_revision"
  leave_out 'performance and chaos suites' ' (rerun with --full when needed)'
fi
leave_out 'Studio tests (Serendipity)' ' (tools/check-all.ps1 runs them on Windows)'
dotnet format "$solution" --no-restore --verify-no-changes
# #2832: the solution-wide check misses the WPF projects on Linux and their tests everywhere, so each is checked here. Experimental, as the tests build the
# Studio: without it Performance/ is not compiled, and a using of it looks unnecessary while the tests need it. The build above made the code of the XAML.
for wpf_project in src/Ample.Serendipity tests/Ample.Serendipity.Tests tests/Ample.Serendipity.UiTests; do
  wpf_file="$repository_root/$wpf_project/$(basename "$wpf_project").csproj"
  [[ -f "$wpf_file" ]] || continue
  for part in whitespace style; do   # the analyzers already ran in the build
    EnableWindowsTargeting=true Experimental=true dotnet format "$part" "$wpf_file" --verify-no-changes
  done
done
# The parity matrix and its sketch are internal documents: the public tree has neither the tool nor the matrix, so this check runs only where they are.
if [[ -f "$repository_root/tools/parity-report.mjs" && -f "$repository_root/docs/parity-matrix.md" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/parity-report.test.mjs"
  node "$repository_root/tools/parity-report.mjs" --check
fi
# AMPLE Metrics (metrics.ample-koda.dev) is internal, like the parity matrix: the public tree has no metrics/. Its node tools and site are
# checked here; the benchmark runner reads /proc and cgroups, so it is built, tested and format-checked on Linux only (not in check-all.ps1).
if [[ -d "$repository_root/metrics/test" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root"/metrics/test/*.test.mjs
  if [[ "$(uname -s)" == "Linux" ]]; then
    dotnet build "$repository_root/metrics/runner/AmpleBench.Tests/AmpleBench.Tests.csproj" -warnaserror
    # the probe is in no solution and no test project: only this build says that it still fits the engine
    dotnet build "$repository_root/metrics/runner/PulseProbe/PulseProbe.csproj" -warnaserror
    dotnet build "$repository_root/metrics/runner/JamProbe/JamProbe.csproj" -warnaserror
    if [[ "$skip_tests" -eq 0 ]]; then
      dotnet test "$repository_root/metrics/runner/AmpleBench.Tests/AmpleBench.Tests.csproj" --no-build
    fi
    dotnet format "$repository_root/metrics/runner/AmpleBench.Tests/AmpleBench.Tests.csproj" --no-restore --verify-no-changes
  fi
fi
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/validate-spec.test.mjs"
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-all.test.mjs"
# these two test tools that a public tree does not have
if [[ -f "$repository_root/tools/quick-checks.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/quick-checks.test.mjs"
fi
if [[ -f "$repository_root/tools/build.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/build.test.mjs"
fi
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/quarantine-failed.test.mjs"
# a public project builds only when every project it refers to is public too; the guard and the list are private, so it runs where they are
if [[ -f "$repository_root/tools/release-paths-references.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/release-paths-references.test.mjs"
fi
# #2522: every container job that runs fetch-gm-soundfont.mjs installs the programs it starts (unzip); the guard ships with the tool (release-paths.txt)
if [[ -f "$repository_root/tools/fetch-gm-soundfont.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/fetch-gm-soundfont.test.mjs"
fi
# #2523: the skip report of the CI test runs
for pack_test in pack-tips check-pack-mirror gen-sbom tracker-colours; do
  if [[ -f "$repository_root/tools/$pack_test.test.mjs" ]]; then
    node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/$pack_test.test.mjs"
  fi
done
if [[ -f "$repository_root/tools/test-skips.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/test-skips.test.mjs"
fi
if [[ -f "$repository_root/tools/slow-tests.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/slow-tests.test.mjs"
fi
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/issue-sync/sync.test.mjs"
if [[ -d "$repository_root/tools/code-stats" ]]; then   # internal, not in a public tree
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/code-stats/rules.test.mjs" "$repository_root/tools/code-stats/figures.test.mjs"
fi
# finding 180: the nginx sites find a route as AMPLE does, whatever its capitals (the scripts are not in a public tree)
if [[ -f "$repository_root/tools/remote/nginx-routes.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/remote/nginx-routes.test.mjs"
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/remote/launcher-bind.test.mjs"
fi
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/install/install-claims.test.mjs"
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/faer/server.test.mjs" "$repository_root/faer/gpu-manager.test.mjs"
node "$repository_root/tools/validate-spec.mjs"
node "$repository_root/tools/spec-marker.mjs" --check
# the patterns that caused security findings (plan/security-findings.md): the tool is in the repository, a public tree gets it with the fixes
if [[ -f "$repository_root/tools/check-security-patterns.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-security-patterns.test.mjs"
  node "$repository_root/tools/check-security-patterns.mjs"
fi
# the test and async patterns of the owner's review rules (AGENTS.md, Review rules): only new places fail, the baseline only shrinks
if [[ -f "$repository_root/tools/check-test-patterns.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-test-patterns.test.mjs"
  node "$repository_root/tools/check-test-patterns.mjs"
fi
# a reader that keeps "inside a text" by itself asks the one rule for an escaped quote (Quotes.Escape, web/lib/quotes.mjs)
if [[ -f "$repository_root/tools/check-user-folder.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-user-folder.test.mjs"
  node "$repository_root/tools/check-user-folder.mjs"
fi
if [[ -f "$repository_root/tools/check-quotes.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-quotes.test.mjs"
  node "$repository_root/tools/check-quotes.mjs"
fi
# two rules on the source of the Studio that only its Windows tests check, read without Windows
if [[ -f "$repository_root/tools/check-studio-source.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-studio-source.test.mjs"
  node "$repository_root/tools/check-studio-source.mjs"
fi
# a deepEqual of two takes prints a diff of the whole array when it fails (one run grew to 9 GB): web tests use sameSamples
if [[ -f "$repository_root/tools/check-sample-asserts.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-sample-asserts.test.mjs"
  node "$repository_root/tools/check-sample-asserts.mjs"
fi
# the rules that exist twice, in C# (Serendipity) and in JavaScript (web): the node side of the shared vectors, and no twin without them
if [[ -f "$repository_root/web/lib/test/twin-vectors.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/web/lib/test/twin-vectors.test.mjs"
fi
if [[ -f "$repository_root/tools/check-twin-vectors.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-twin-vectors.test.mjs"
  node "$repository_root/tools/check-twin-vectors.mjs"
fi
# a clip can hide bars at its start (offset -2bars): every place that reads the notes of a clip is in a table, so a new one cannot forget them
if [[ -f "$repository_root/tools/check-clip-note-readers.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-clip-note-readers.test.mjs"
  node "$repository_root/tools/check-clip-note-readers.mjs"
fi
# #2515: an older lesson (plan/lessons-older.md) names its guard; a named guard that is gone, or a new lesson without a Guard: sentence, fails
if [[ -f "$repository_root/tools/check-lesson-guards.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-lesson-guards.test.mjs"
  node "$repository_root/tools/check-lesson-guards.mjs"
fi
# what is not in every tree has a guard of its own; a tree without them has no such file
for private_guard in "$repository_root"/tools/*-private.test.mjs; do
  if [[ -f "$private_guard" ]]; then node --test ${node_isolation[@]+"${node_isolation[@]}"} "$private_guard"; fi
done
# CLAUDE.md is read whole into every session: at most 40,000 characters, and no lesson in it (owner, 2026-12-28)
if [[ -f "$repository_root/tools/check-claude-md.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-claude-md.test.mjs"
  node "$repository_root/tools/check-claude-md.mjs"
fi
# the lessons of plan/lessons: each one complete, with a guard that exists; it also prints the lessons that belong to the changed files
if [[ -f "$repository_root/tools/lessons.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/lessons.test.mjs"
  node "$repository_root/tools/lessons.mjs" check
fi
# the pictures of the device screens (M25): both runtimes are held to them
if [[ -f "$repository_root/tools/gen-device-screens.mjs" ]]; then
  node "$repository_root/tools/gen-device-screens.mjs" --check
fi
# a name that a web page uses and nothing defines: node --check accepts it, and the page stops there (plan/lessons, 2026-12-23)
if [[ -f "$repository_root/tools/check-undefined-names.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-undefined-names.test.mjs"
  node "$repository_root/tools/check-undefined-names.mjs"
fi
# #2515: no new platform Math.Pow/Sin/Cos/Exp/Log in the engine (CLAUDE.md, lesson of 2026-11-21); the baseline only shrinks
if [[ -f "$repository_root/tools/check-sample-math.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-sample-math.test.mjs"
  node "$repository_root/tools/check-sample-math.mjs"
fi
# #2744, #3193: nothing in the live worklets makes garbage; the gates measure it on the Node of the day, this reads the source
if [[ -f "$repository_root/tools/check-worklet-garbage.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-worklet-garbage.test.mjs"
  node "$repository_root/tools/check-worklet-garbage.mjs"
fi
# #2515: the same for the browser twins (web/lib, the preview of the studio, the workers): a twin under math exact uses the block's maths
if [[ -f "$repository_root/tools/check-sample-math-js.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-sample-math-js.test.mjs"
  node "$repository_root/tools/check-sample-math-js.mjs"
fi
# every security finding has one row and one section with the same score (the register is private: without it the check has nothing to read)
if [[ -f "$repository_root/tools/check-security-findings.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-security-findings.test.mjs"
  node "$repository_root/tools/check-security-findings.mjs"
fi
# every id of the test matrix of the tracker has a test (the plan is private: without it the check has nothing to read)
if [[ -f "$repository_root/tools/check-tracker-matrix.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-tracker-matrix.test.mjs"
  node "$repository_root/tools/check-tracker-matrix.mjs"
fi
# the tempo of the composition line is the tempo of bar 1 (ample 4 can change it): blocks never read it, elsewhere the counts only shrink
if [[ -f "$repository_root/tools/check-song-clock.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/check-song-clock.test.mjs"
  node "$repository_root/tools/check-song-clock.mjs"
fi
# #2515: the rules of the public scan (tools/publish/scan.mjs) are tested here too, not only when promote.mjs runs; the tool stays private
if [[ -f "$repository_root/tools/publish/scan.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/publish/scan.test.mjs"
fi
# #2515: the file-list rule and the scan of `promote.mjs verify-tree <dir>` (the check of a checked-out public tree)
if [[ -f "$repository_root/tools/publish/verify-tree.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/publish/verify-tree.test.mjs"
fi
# a private word or path in a file that goes public stops the next release sync: it shows here first (2026-12-27)
if [[ -f "$repository_root/tools/publish/promote.mjs" ]]; then
  node "$repository_root/tools/publish/promote.mjs" scan
fi
# every generator that has a --check (spec-marker above, gen-editor-assets and the guide below): a merge that takes one side of a generated
# file does not make it again (7851ebaf0, #2485), so check-all is where a stale one shows. tools/check-all.test.mjs keeps this list complete.
for generator in gen-prng-vectors gen-drum-kits gen-effect-sections gen-synth-sections gen-block-units gen-curve-parameters gen-builtin-components \
    gen-highlighting gen-instrument-tables gen-live-coverage gen-marbles-corpus gen-note-catalog gen-parameter-coverage gen-sbom gen-tracker-tables gen-tracker-tempo-vectors \
    gen-float-take-vectors gen-menu-plan; do
  if [[ -f "$repository_root/tools/$generator.mjs" ]]; then node "$repository_root/tools/$generator.mjs" --check; fi
done
# a stale hash of the vectors is a note in the private repository (vectors.yml renews them after the merge) and a failure in the public tree
node "$repository_root/tools/vectors-sync.mjs" --check --pending-ok
if [[ -f "$repository_root/tools/vectors-report.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/vectors-report.test.mjs"
fi
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/web/lib/test/stable-rng.test.mjs" "$repository_root/web/lib/test/geometry.test.mjs" "$repository_root/web/lib/test/history.test.mjs" "$repository_root/web/lib/test/lyrics.test.mjs" "$repository_root/web/lib/test/pluginui.test.mjs" "$repository_root/web/lib/test/stepseq.test.mjs" "$repository_root/web/lib/test/numfield.test.mjs"
# #2709: the guard of the Lite allowlist (a module the Lite page imports must be on it) ran only in `npm run test:web-lib`
if [[ -f "$repository_root/web/lib/test/lite-allowlist.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/web/lib/test/lite-allowlist.test.mjs"
fi

node "$repository_root/tools/gen-editor-assets.mjs" --check
# #2799: the committed CodeMirror bundle is the build of its source (pinned to package-lock.json); it needs the packages of npm ci
if [[ -f "$repository_root/tools/build-codemirror.test.mjs" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/build-codemirror.test.mjs"
fi
if [[ -d "$repository_root/node_modules/esbuild" ]]; then
  node "$repository_root/tools/build-codemirror.mjs" --check
  # how the web editor and VS Code colour a set of songs (spec-tests/highlighting); HighlightCorpusTests does the C# editors
  if [[ -f "$repository_root/tools/highlight-corpus.test.mjs" ]]; then
    node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/highlight-corpus.test.mjs"
  fi
  # the token table: its words are coloured, the web lexer is the one of the C# editors and the VS Code grammar gives the same colours
  if [[ -f "$repository_root/tools/highlighting.test.mjs" ]]; then
    node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/highlighting.test.mjs"
  fi
elif [[ "$full" -eq 1 ]]; then
  echo 'Full check requires npm ci in the repository for the CodeMirror bundle check.' >&2
  exit 1
else
  leave_out 'CodeMirror bundle and highlighting checks' ' (run npm ci in the repository to enable them)'
fi
if [ -f "$repository_root/tools/guide/build.mjs" ]; then node "$repository_root/tools/guide/build.mjs" --check; fi
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/editors/vscode/test/commands.test.mjs"
if [[ -d "$repository_root/node_modules/vscode-textmate" ]]; then
  node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/editors/vscode/test/grammar.test.mjs"
elif [[ "$full" -eq 1 ]]; then
  echo 'Full check requires npm install in the repository for the VS Code grammar tests.' >&2
  exit 1
else
  leave_out 'VS Code grammar tests' ' (run npm ci in the repository to enable them)'
fi

# Browser parity tests need "npm install" in ample/ and "npx playwright install chromium"; they run when installed.
if [[ "$skip_tests" -eq 1 ]]; then
  leave_out 'Playwright parity tests' ' (--skip-tests)'
elif [[ -d "$repository_root/node_modules/@playwright" ]]; then
  (cd "$repository_root" && npx playwright test --project=chromium --project=phone)
elif [[ "$full" -eq 1 ]]; then
  echo 'Full check requires npm install in the repository and a Playwright browser for browser parity tests.' >&2
  exit 1
else
  leave_out 'Playwright parity tests' ' (run npm ci in the repository to enable them)'
fi

# the mobile app (mobile/ is not in the solution and not in a public tree): its builds, its tests and its engine probe, without an Android SDK
if [[ -f "$repository_root/mobile/tools/check.mjs" ]]; then
  mobile_args=()
  if [[ "$skip_tests" -eq 1 ]]; then
    mobile_args=(--skip-tests)
    leave_out 'mobile app tests' ' (--skip-tests)'
  fi
  node "$repository_root/mobile/tools/check.mjs" ${mobile_args[@]+"${mobile_args[@]}"}
fi

# the old-song corpus (#2518): every song renders as the release that read it (the solution was built above)
if [[ "$skip_tests" -eq 1 ]]; then
  leave_out 'old-song corpus' ' (--skip-tests)'
else
  node "$repository_root/tools/old-songs.mjs" --check
fi
# the voice clone installs only what its lists name, each with a sha256 (security finding 177)
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/plugins/test/voice-clone-locks.test.mjs"
# the exact-song corpus (#2519): every `math exact` song gives the one recorded PCM, on every platform (about 20 s: 36 renders, four at a time)
node --test ${node_isolation[@]+"${node_isolation[@]}"} "$repository_root/tools/exact-songs.test.mjs"
if [[ "$skip_tests" -eq 1 ]]; then
  leave_out 'exact-song corpus' ' (--skip-tests)'
else
  node "$repository_root/tools/exact-songs.mjs" --check
fi

# (O-01 of the tracker: the help pages are those of the sources)
if [[ -f "$repository_root/spec/.docs-check-enabled" ]]; then
  dotnet run --project "$repository_root/src/Ample.Cli/Ample.Cli.csproj" --no-build -- docs check --app "$repository_root"
else
  echo 'AMPLE docs check is not available until chunk 12.'
fi

tree_at_end="$(tree_state)"
if [[ "$tree_at_end" != "$tree_at_start" || "$(tree_content)" != "$content_at_start" ]]; then
  echo "check-all: the files changed during the run, so this is no result for them. It started on $tree_at_start and ended on $tree_at_end; run it again" >&2
  exit 1
fi
echo "check-all: passed on $tree_at_end; left out: ${left_out:2}"
