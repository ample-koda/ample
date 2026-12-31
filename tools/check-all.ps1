param([switch]$Full)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$solution = Join-Path $repositoryRoot 'Ample.sln'
Write-Host "check-all: repository root $repositoryRoot"
$sourceRevision = if ($env:GITHUB_SHA) { $env:GITHUB_SHA } else { 'unknown' }

# dotnet picks its SDK from the folder it runs in: run it inside the repository, where global.json pins the SDK. From the folder above (no global.json)
# a machine with a newer SDK, such as a GitHub runner, builds with that one (newer compiler and analyzers than the ones this repository is written for).
# Older Node versions (the CI runner's) do not know --test-isolation: pass it only when this Node lists it.
[string[]]$nodeIsolation = if ((node --help | Out-String) -match '--test-isolation') { @('--test-isolation=none') } else { @() }
# A run is evidence only for the tree it ran on: the first and the last line name the commit, whether the files are the ones of that commit and what was left out
# (see check-all.sh). Without the last line the run did not pass.
function Get-TreeState {
  $commit = git rev-parse HEAD 2>$null
  if ($LASTEXITCODE -ne 0) { $global:LASTEXITCODE = 0; return 'no commit (not a git checkout)' }
  $changed = @(git status --porcelain).Count
  if ($changed -eq 0) { "commit $commit, clean" } else { "commit $commit with $changed changed or new file(s)" }
}
# What the files hold, not only how many are changed (see check-all.sh). Each file gets its hash from git, so no text goes through PowerShell.
function Get-TreeContent {
  $commit = git rev-parse HEAD 2>$null
  if ($LASTEXITCODE -ne 0) { $global:LASTEXITCODE = 0; return '' }
  $names = @(git -c core.quotePath=false diff HEAD --name-only --no-renames) + @(git -c core.quotePath=false ls-files --others --exclude-standard)
  $hashes = foreach ($name in $names) { if (Test-Path -LiteralPath $name -PathType Leaf) { "$name $(git hash-object --no-filters -- $name)" } else { "$name gone" } }
  $global:LASTEXITCODE = 0
  (@($commit) + @(git diff HEAD --raw --no-renames --no-abbrev) + @($hashes)) -join "`n"
}
$leftOut = [Collections.Generic.List[string]]::new()
function Skip-Part([string]$What, [string]$Why) { Write-Host "$What skipped$Why."; $leftOut.Add($What) }
Push-Location -LiteralPath $repositoryRoot
try {
  $treeAtStart = Get-TreeState
  $contentAtStart = Get-TreeContent
  Write-Host "check-all: $treeAtStart"
  dotnet restore $solution
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  dotnet build $solution --no-restore -warnaserror -p:SourceRevisionId=$sourceRevision
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # Serendipity is in the solution without Experimental (since 2026-12-15): build it with warnings as errors too (Experimental, so Perform and the demos are compiled)
  $serendipityProject = Join-Path $repositoryRoot 'src/Ample.Serendipity/Ample.Serendipity.csproj'
  if (Test-Path -LiteralPath $serendipityProject) {
    dotnet build $serendipityProject -warnaserror -p:Experimental=true -p:EnableWindowsTargeting=true -p:SourceRevisionId=$sourceRevision
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  if ($Full) {
    dotnet test $solution --no-build -p:SourceRevisionId=$sourceRevision
  } else {
    dotnet test $solution --no-build --filter '(Category!=Performance)&(Category!=Chaos)' -p:SourceRevisionId=$sourceRevision
    Skip-Part 'performance and chaos suites' ' (rerun with -Full when needed)'
  }
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # The Studio tests are not in the solution: they build the Studio here (Experimental), so a change it compiles can never go unchecked
  if ($IsWindows -ne $false) {
    dotnet test (Join-Path $repositoryRoot 'tests/Ample.Serendipity.Tests') --filter 'FullyQualifiedName!~Twenty_minutes'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # the UI tests of the Studio are only built here, never run (they need a desktop): a compile break in them must not go unseen (#2805)
    dotnet build (Join-Path $repositoryRoot 'tests/Ample.Serendipity.UiTests/Ample.Serendipity.UiTests.csproj') -warnaserror -nologo -v q
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # the release build leaves Perform out: it must compile on its own and must not hold it
    $plain = Join-Path ([IO.Path]::GetTempPath()) ('ample-serendipity-plain-' + [Guid]::NewGuid().ToString('N'))
    try {
      dotnet build (Join-Path $repositoryRoot 'src/Ample.Serendipity/Ample.Serendipity.csproj') -c Release -o $plain -nologo -v q
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
      $bytes = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $plain 'Ample.Serendipity.dll')))
      if ($bytes.Contains('PerformanceWindow')) { Write-Error 'Serendipity still holds Perform.'; exit 1 }
    } finally { Remove-Item -LiteralPath $plain -Recurse -Force -ErrorAction SilentlyContinue }
    Skip-Part 'window tests of the Studio' ' (they need a desktop)'
  } else {
    Skip-Part 'Studio tests (Serendipity)' ' (Windows only)'
  }

  dotnet format $solution --no-restore --verify-no-changes
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # #2832: the solution has the Studio without Experimental and not its tests, so each of these projects is checked here, as the tests build the Studio
  $experimentalBefore = $env:Experimental
  $targetingBefore = $env:EnableWindowsTargeting
  try {
    $env:Experimental = 'true'
    $env:EnableWindowsTargeting = 'true'
    foreach ($wpfProject in 'src/Ample.Serendipity', 'tests/Ample.Serendipity.Tests', 'tests/Ample.Serendipity.UiTests') {
      $wpfFile = Join-Path $repositoryRoot "$wpfProject/$(Split-Path $wpfProject -Leaf).csproj"
      if (Test-Path -LiteralPath $wpfFile) {
        foreach ($part in 'whitespace', 'style') {   # the analyzers already ran in the build
          dotnet format $part $wpfFile --verify-no-changes
          if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
      }
    }
  } finally {
    $env:Experimental = $experimentalBefore
    $env:EnableWindowsTargeting = $targetingBefore
  }

  # The parity matrix and its sketch are internal documents: the public tree has neither the tool nor the matrix, so this check runs only where they are.
  if ((Test-Path -LiteralPath (Join-Path $repositoryRoot 'tools\parity-report.mjs')) -and (Test-Path -LiteralPath (Join-Path $repositoryRoot 'docs\parity-matrix.md'))) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\parity-report.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    node (Join-Path $repositoryRoot 'tools\parity-report.mjs') --check
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # AMPLE Metrics is internal (no metrics/ in the public tree). Its node tools and site are checked here; the benchmark runner reads /proc and
  # cgroups, so check-all.sh builds and tests it on Linux only.
  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'metrics\test')) {
    [string[]]$metricsTests = Get-ChildItem -LiteralPath (Join-Path $repositoryRoot 'metrics\test') -Filter '*.test.mjs' | ForEach-Object { $_.FullName }
    node --test @nodeIsolation @metricsTests
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\validate-spec.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-all.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  # these two test tools that a public tree does not have
  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'tools\quick-checks.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\quick-checks.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'tools\build.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\build.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\quarantine-failed.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  # a public project builds only when every project it refers to is public too; the guard and the list are private, so it runs where they are
  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'tools\release-paths-references.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\release-paths-references.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\issue-sync\sync.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  if (Test-Path (Join-Path $repositoryRoot 'tools\code-stats')) { # internal, not in a public tree
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\code-stats\rules.test.mjs') (Join-Path $repositoryRoot 'tools\code-stats\figures.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  # finding 180: the nginx sites find a route as AMPLE does, whatever its capitals (the scripts are not in a public tree)
  if (Test-Path (Join-Path $repositoryRoot 'tools\remote\nginx-routes.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\remote\nginx-routes.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\remote\launcher-bind.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'faer\server.test.mjs') (Join-Path $repositoryRoot 'faer\gpu-manager.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  node (Join-Path $repositoryRoot 'tools\validate-spec.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # the patterns that caused security findings (plan/security-findings.md): a public tree gets the tool with the fixes
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-security-patterns.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-security-patterns.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-security-patterns.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the test and async patterns of the owner's review rules (AGENTS.md, Review rules): only new places fail, the baseline only shrinks
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-test-patterns.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-test-patterns.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-test-patterns.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2522: every container job that runs fetch-gm-soundfont.mjs installs the programs it starts (unzip); the guard ships with the tool (release-paths.txt)
  if (Test-Path (Join-Path $repositoryRoot 'tools\fetch-gm-soundfont.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\fetch-gm-soundfont.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the pack tools: the tips of the catalog and the mirror check (a missing pack manifest skips its test with the reason)
  foreach ($packTest in 'pack-tips', 'check-pack-mirror', 'gen-sbom', 'tracker-colours') {
    if (Test-Path (Join-Path $repositoryRoot "tools\$packTest.test.mjs")) {
      node --test @nodeIsolation (Join-Path $repositoryRoot "tools\$packTest.test.mjs")
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
  }

  # #2523: the skip report of the CI test runs
  if (Test-Path (Join-Path $repositoryRoot 'tools\test-skips.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\test-skips.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  if (Test-Path (Join-Path $repositoryRoot 'tools\slow-tests.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\slow-tests.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # a path goes on the screen of the Studio through UserFolderText
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-user-folder.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-user-folder.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-user-folder.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # a reader that keeps "inside a text" by itself asks the one rule for an escaped quote (Quotes.Escape, web/lib/quotes.mjs)
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-quotes.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-quotes.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-quotes.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # two rules on the source of the Studio that only its Windows tests check, read without Windows
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-studio-source.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-studio-source.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-studio-source.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # a deepEqual of two takes prints a diff of the whole array when it fails (one run grew to 9 GB): web tests use sameSamples
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-sample-asserts.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-sample-asserts.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-sample-asserts.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the rules that exist twice, in C# (Serendipity) and in JavaScript (web): the node side of the shared vectors, and no twin without them
  if (Test-Path (Join-Path $repositoryRoot 'web\lib\test\twin-vectors.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'web\lib\test\twin-vectors.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-twin-vectors.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-twin-vectors.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-twin-vectors.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  # a clip can hide bars at its start (offset -2bars): every place that reads the notes of a clip is in a table, so a new one cannot forget them
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-clip-note-readers.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-clip-note-readers.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-clip-note-readers.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2515: an older lesson (plan/lessons-older.md) names its guard; a named guard that is gone, or a new lesson without a Guard: sentence, fails
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-lesson-guards.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-lesson-guards.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-lesson-guards.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # what is not in every tree has a guard of its own; a tree without them has no such file
  foreach ($privateGuard in Get-ChildItem (Join-Path $repositoryRoot 'tools') -Filter '*-private.test.mjs' -File) {
    node --test @nodeIsolation $privateGuard.FullName
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # CLAUDE.md is read whole into every session: at most 40,000 characters, and no lesson in it (owner, 2026-12-28)
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-claude-md.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-claude-md.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-claude-md.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the lessons of plan/lessons: each one complete, with a guard that exists; it also prints the lessons that belong to the changed files
  if (Test-Path (Join-Path $repositoryRoot 'tools\lessons.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\lessons.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\lessons.mjs') check
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the pictures of the device screens (M25): both runtimes are held to them
  if (Test-Path (Join-Path $repositoryRoot 'tools\gen-device-screens.mjs')) {
    node (Join-Path $repositoryRoot 'tools\gen-device-screens.mjs') --check
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # a name that a web page uses and nothing defines: node --check accepts it, and the page stops there (plan/lessons, 2026-12-23)
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-undefined-names.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-undefined-names.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-undefined-names.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2515: no new platform Math.Pow/Sin/Cos/Exp/Log in the engine (CLAUDE.md, lesson of 2026-11-21); the baseline only shrinks
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-sample-math.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-sample-math.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-sample-math.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2744, #3193: nothing in the live worklets makes garbage; the gates measure it on the Node of the day, this reads the source
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-worklet-garbage.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-worklet-garbage.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-worklet-garbage.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2515: the same for the browser twins (web/lib, the preview of the studio, the workers): a twin under math exact uses the block's maths
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-sample-math-js.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-sample-math-js.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-sample-math-js.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # every security finding has one row and one section with the same score (the register is private: without it the check has nothing to read)
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-security-findings.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-security-findings.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-security-findings.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # every id of the test matrix of the tracker has a test (the plan is private: without it the check has nothing to read)
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-tracker-matrix.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-tracker-matrix.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-tracker-matrix.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the tempo of the composition line is the tempo of bar 1 (ample 4 can change it): blocks never read it, elsewhere the counts only shrink
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-song-clock.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-song-clock.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-song-clock.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2515: the rules of the public scan (tools/publish/scan.mjs) are tested here too, not only when promote.mjs runs; the tool stays private
  if (Test-Path (Join-Path $repositoryRoot 'tools\publish\scan.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\publish\scan.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # #2515: the file-list rule and the scan of `promote.mjs verify-tree <dir>` (the check of a checked-out public tree)
  if (Test-Path (Join-Path $repositoryRoot 'tools\publish\verify-tree.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\publish\verify-tree.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # a private word or path in a file that goes public stops the next release sync: it shows here first (2026-12-27)
  if (Test-Path (Join-Path $repositoryRoot 'tools\publish\promote.mjs')) {
    node (Join-Path $repositoryRoot 'tools\publish\promote.mjs') scan
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # every generator that has a --check (gen-editor-assets below): a merge that takes one side of a generated file does not make it again
  # (7851ebaf0, #2485). tools/check-all.test.mjs keeps this list complete and equal to the one of check-all.sh.
  $generators = @('spec-marker', 'gen-prng-vectors', 'gen-drum-kits', 'gen-effect-sections', 'gen-synth-sections', 'gen-block-units', 'gen-curve-parameters',
    'gen-builtin-components', 'gen-highlighting', 'gen-instrument-tables', 'gen-live-coverage', 'gen-marbles-corpus', 'gen-note-catalog', 'gen-parameter-coverage',
    'gen-sbom', 'gen-tracker-tables', 'gen-tracker-tempo-vectors', 'gen-float-take-vectors', 'gen-menu-plan', 'guide\build')
  foreach ($generator in $generators) {
    $script = Join-Path $repositoryRoot "tools\$generator.mjs"
    if (Test-Path -LiteralPath $script) {
      node $script --check
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
  }
  # a stale hash of the vectors is a note in the private repository (vectors.yml renews them after the merge) and a failure in the public tree
  node (Join-Path $repositoryRoot 'tools\vectors-sync.mjs') --check --pending-ok
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  if (Test-Path (Join-Path $repositoryRoot 'tools\vectors-report.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\vectors-report.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'web\lib\test\stable-rng.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\geometry.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\history.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\lyrics.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\pluginui.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\stepseq.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\numfield.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # #2709: the guard of the Lite allowlist (a module the Lite page imports must be on it) ran only in `npm run test:web-lib`
  if (Test-Path (Join-Path $repositoryRoot 'web\lib\test\lite-allowlist.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'web\lib\test\lite-allowlist.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  node (Join-Path $repositoryRoot 'tools\gen-editor-assets.mjs') --check
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # #2799: the committed CodeMirror bundle is the build of its source (pinned to package-lock.json); it needs the packages of npm ci
  if (Test-Path (Join-Path $repositoryRoot 'tools\build-codemirror.test.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\build-codemirror.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'node_modules\esbuild')) {
    node (Join-Path $repositoryRoot 'tools\build-codemirror.mjs') --check
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    # how the web editor and VS Code colour a set of songs (spec-tests/highlighting); HighlightCorpusTests does the C# editors
    if (Test-Path (Join-Path $repositoryRoot 'tools\highlight-corpus.test.mjs')) {
      node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\highlight-corpus.test.mjs')
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    # the token table: its words are coloured, the web lexer is the one of the C# editors and the VS Code grammar gives the same colours
    if (Test-Path (Join-Path $repositoryRoot 'tools\highlighting.test.mjs')) {
      node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\highlighting.test.mjs')
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
  } elseif ($Full) {
    throw 'Full check requires npm ci in ample/ for the CodeMirror bundle check.'
  } else {
    Skip-Part 'CodeMirror bundle and highlighting checks' ' (run npm ci in the repository to enable them)'
  }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'editors\vscode\test\commands.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  $textMate = Join-Path $repositoryRoot 'node_modules\vscode-textmate'
  if (Test-Path -LiteralPath $textMate) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'editors\vscode\test\grammar.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  } elseif ($Full) {
    throw 'Full check requires npm install in ample/ for the VS Code grammar tests.'
  } else {
    Skip-Part 'VS Code grammar tests' ' (run npm ci in the repository to enable them)'
  }

  # Browser parity tests need "npm install" in ample/ and the browser ("npx playwright install chromium"); they run when installed.
  $playwright = Join-Path $repositoryRoot 'node_modules\@playwright'
  if (Test-Path -LiteralPath $playwright) {
    Push-Location -LiteralPath $repositoryRoot
    try {
      npx playwright test --project=chromium --project=phone
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally {
      Pop-Location
    }
  } elseif ($Full) {
    throw 'Full check requires npm install in ample/ and a Playwright browser for browser parity tests.'
  } else {
    Skip-Part 'Playwright parity tests' ' (run npm ci in the repository to enable them)'
  }

  # the mobile app (mobile/ is not in the solution and not in a public tree): its builds, its tests and its engine probe, without an Android SDK
  if (Test-Path (Join-Path $repositoryRoot 'mobile\tools\check.mjs')) {
    node (Join-Path $repositoryRoot 'mobile\tools\check.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # the old-song corpus (#2518): every song renders as the release that read it (the solution was built above). check-all.sh skips it under --skip-tests;
  # this script has no such switch and always runs the tests, so it always runs this too.
  node (Join-Path $repositoryRoot 'tools\old-songs.mjs') --check
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # the voice clone installs only what its lists name, each with a sha256 (security finding 177)
  node --test @nodeIsolation (Join-Path $repositoryRoot 'plugins\test\voice-clone-locks.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # the exact-song corpus (#2519): every `math exact` song gives the one recorded PCM, on every platform (about 20 s: 36 renders, four at a time)
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\exact-songs.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  node (Join-Path $repositoryRoot 'tools\exact-songs.mjs') --check
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'spec\.docs-check-enabled')) {
    dotnet run --project (Join-Path $repositoryRoot 'src\Ample.Cli\Ample.Cli.csproj') --no-build -- docs check --app $repositoryRoot
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  } else {
    Write-Host 'AMPLE docs check is not available until chunk 12.'
  }

  $treeAtEnd = Get-TreeState
  if ($treeAtEnd -ne $treeAtStart -or (Get-TreeContent) -cne $contentAtStart) {
    Write-Host "check-all: the files changed during the run, so this is no result for them. It started on $treeAtStart and ended on $treeAtEnd; run it again"
    exit 1
  }
  Write-Host "check-all: passed on $treeAtEnd; left out: $(if ($leftOut.Count) { $leftOut -join '; ' } else { 'nothing' })"
} finally {
  Pop-Location
}
