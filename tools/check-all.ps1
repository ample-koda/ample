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
Push-Location -LiteralPath $repositoryRoot
try {
  dotnet restore $solution
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  dotnet build $solution --no-restore -warnaserror -p:SourceRevisionId=$sourceRevision
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # Serendipity is not in the solution, so the build above never compiled it: build it with warnings as errors too (Experimental, so Perform and Pulse are compiled)
  $serendipityProject = Join-Path $repositoryRoot 'src/Ample.Serendipity/Ample.Serendipity.csproj'
  if (Test-Path -LiteralPath $serendipityProject) {
    dotnet build $serendipityProject -warnaserror -p:Experimental=true -p:EnableWindowsTargeting=true -p:SourceRevisionId=$sourceRevision
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  if ($Full) {
    dotnet test $solution --no-build -p:SourceRevisionId=$sourceRevision
  } else {
    dotnet test $solution --no-build --filter '(Category!=Performance)&(Category!=Chaos)' -p:SourceRevisionId=$sourceRevision
    Write-Host 'Slow performance and chaos suites skipped (rerun with -Full when needed).'
  }
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  # Serendipity (the native Windows Studio) is not in the solution: its tests build it here, so a change it compiles can never go unchecked
  if ($IsWindows -ne $false) {
    dotnet test (Join-Path $repositoryRoot 'tests/Ample.Serendipity.Tests') --filter 'FullyQualifiedName!~Twenty_minutes'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # the release build leaves Perform out: it must compile on its own and must not hold it
    $plain = Join-Path ([IO.Path]::GetTempPath()) ('ample-serendipity-plain-' + [Guid]::NewGuid().ToString('N'))
    try {
      dotnet build (Join-Path $repositoryRoot 'src/Ample.Serendipity/Ample.Serendipity.csproj') -c Release -o $plain -nologo -v q
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
      $bytes = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $plain 'Ample.Serendipity.dll')))
      if ($bytes.Contains('PerformanceWindow')) { Write-Error 'Serendipity still holds Perform.'; exit 1 }
    } finally { Remove-Item -LiteralPath $plain -Recurse -Force -ErrorAction SilentlyContinue }
  }

  dotnet format $solution --no-restore --verify-no-changes
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\parity-report.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  node (Join-Path $repositoryRoot 'tools\parity-report.mjs') --check --require-complete
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\validate-spec.test.mjs')
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-all.test.mjs')
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\quarantine-failed.test.mjs')
  node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\issue-sync\sync.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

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

  # a deepEqual of two takes prints a diff of the whole array when it fails (one run grew to 9 GB): web tests use sameSamples
  if (Test-Path (Join-Path $repositoryRoot 'tools\check-sample-asserts.mjs')) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'tools\check-sample-asserts.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    node (Join-Path $repositoryRoot 'tools\check-sample-asserts.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }

  # every generator that has a --check (gen-editor-assets below): a merge that takes one side of a generated file does not make it again
  # (7851ebaf0, #2485). tools/check-all.test.mjs keeps this list complete and equal to the one of check-all.sh.
  $generators = @('spec-marker', 'gen-prng-vectors', 'gen-drum-kits', 'gen-effect-sections', 'gen-synth-sections', 'gen-block-units',
    'gen-builtin-components', 'gen-instrument-tables', 'gen-live-coverage', 'gen-marbles-corpus', 'gen-note-catalog', 'gen-parameter-coverage', 'vectors-sync', 'guide\build')
  foreach ($generator in $generators) {
    $script = Join-Path $repositoryRoot "tools\$generator.mjs"
    if (Test-Path -LiteralPath $script) {
      node $script --check
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
  }

  node --test @nodeIsolation (Join-Path $repositoryRoot 'web\lib\test\stable-rng.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\geometry.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\history.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\lyrics.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\pluginui.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\stepseq.test.mjs') (Join-Path $repositoryRoot 'web\lib\test\numfield.test.mjs')
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  node (Join-Path $repositoryRoot 'tools\gen-editor-assets.mjs') --check
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  $textMate = Join-Path $repositoryRoot 'node_modules\vscode-textmate'
  if (Test-Path -LiteralPath $textMate) {
    node --test @nodeIsolation (Join-Path $repositoryRoot 'editors\vscode\test\grammar.test.mjs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  } elseif ($Full) {
    throw 'Full check requires npm install in ample/ for the VS Code grammar tests.'
  }

  # Browser parity tests need "npm install" in ample/ and the browser ("npx playwright install chromium"); they run when installed.
  $playwright = Join-Path $repositoryRoot 'node_modules\@playwright'
  if (Test-Path -LiteralPath $playwright) {
    Push-Location -LiteralPath $repositoryRoot
    try {
      npx playwright test --project=chromium
      if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally {
      Pop-Location
    }
  } elseif ($Full) {
    throw 'Full check requires npm install in ample/ and a Playwright browser for browser parity tests.'
  } else {
    Write-Host 'Playwright parity tests skipped (run npm install in ample/ to enable them).'
  }

  if (Test-Path -LiteralPath (Join-Path $repositoryRoot 'spec\.docs-check-enabled')) {
    dotnet run --project (Join-Path $repositoryRoot 'src\Ample.Cli\Ample.Cli.csproj') --no-build -- docs check --app $repositoryRoot
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  } else {
    Write-Host 'AMPLE docs check is not available until chunk 12.'
  }
} finally {
  Pop-Location
}
