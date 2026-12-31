// Starts the app: token, project, panels, header buttons, event stream. @ample:layout

import { extensionOf, AUDIO_EXTENSIONS, MIDI_EXTENSIONS, SEQUENCE_EXTENSIONS, LYRICS_EXTENSIONS, MODULE_EXTENSIONS, TEXT_EXTENSIONS, TRACKER_EXTENSIONS } from '../lib/file-types.mjs';
import { $, el, showMenu, toast } from './ui.js';
import { api, connectEvents, initToken } from './api.js';
import { S, bakeDynamicHelpers, changeWhileEditing, quiet, redo, build, dirty, flat, graphBroken, loadHistory, loadProject, notify, onBlockProgress, onBuildProgress, openDoc, readOnly, refreshInputs, reloadDoc, save, select, stopBuild, subscribe, subscribeSelection, undo, errors } from './store.js';
import { applyView, initCanvas, paintSelection, renderGraph } from './canvas.js';
import { initKeymap, keyHint, onKeys, registerSongCommands, runCommand } from './keymap.js';
import { initMixerView } from './mixer-view.js';
import { initBuildProgress } from './build-progress.js';
import { refreshMounts, renderBottom, renderFiles, renderLib, renderPlugins, renderProps, renderStructure, setBottomTab } from './panels.js';
import { initLayout } from './layout.js';
import { initMenuBar } from './menubar.js';
import { initStatusBar } from './statusbar.js';
import { initPlaces } from './places.js';
import { loadBlockWaves } from './block-waves.js';
import { checkOutputDevice } from './audio-setup.js';
import { initNectarLayout, startLanes } from './nectar-layout.js';
import { loadProjectWorkflow } from './project-workflow.js';
import { initCanvasHint } from './canvas-hint.js';
import { initHistory, renderBranches, renderDetail, renderEditHistory, renderHistory, renderHistoryHeader } from './history.js';
import { renderVariants } from './variants.js';
import { initArrangement, previewSong, renderArrangement } from './arrangement.js';
import { initPlayLights } from './play-fx.js';
import { stopTranscription } from './transcription.js';
import { V, initViews, setView, updateBanner } from './views.js';
import { initTabs, openedElsewhere, beginTabOpen, isTabReactivation, leaveTab } from './tabs.js';
import { initSource, openProjectTextFile, resetSourceFile, confirmLeaveTextFile } from './source.js';
import { initProjectPanel, refreshProjectPanel, revealInProject } from './projectpanel.js';
import { createSaveControl } from './savecontrol.js';
import { mountStudioGallery } from './studio/index.js';
import { initLyrics, openLyrics } from './lyrics.js';
import { initPluginUi } from './pluginui.js';
import { askPluginApprovals } from './plugin-approvals.js';
import { askStorageFolders } from './storage-folders.js';
import { initPatternView } from './patternview.js';
import { initSequencer } from './sequencer.js';
import { initTracker } from './tracker.js';
import { initLibraryUi, refreshLibrary } from './libraryui.js';
import { initBranchManager, renderBranchManager } from './branchmgr.js';
import { initProjects } from './projects.js';
import { onPlayer, pause, play, playerState, playProjectFile, setLoop, stop, toggle } from './player.js';
import { initVolumeUi } from './volume-ui.js';
import { onWay, wayToPlay } from './play-way.js';
import { initTransportBar, othersPlay, playPause, registerPlayer, stopAll } from './transport-bar.js';
import { onLoopPlayer } from './loopplayer.js';
import { initPatternPlayer } from './pattern-player.js';
import { songBarNow } from './play-fx.js';
import { onStartBar, startBar, startSeconds } from './start-place.js';
import { behaviour, onBehaviour } from './workflow.js';
import { initHelpMenu } from './about.js';
import { initSelectionGuard } from './selection-guard.js';
import { initMobile, initMobileCanvas } from './mobile.js';
import { renderMidiPropertyTools } from './midi-editors.js';
import { renderTemplates } from './templates.js';
import { initKoda, toggleKoda } from './koda.js';
import { initKeysDock } from './keys-dock.js';
import { initKeysLive } from './keys-live.js';
import { initLaunchkey } from './launchkey.js';
import { initSimulator } from './display-simulator.js';
import { initMidiTransport } from './midi-commands.js';
import { blockedReason, buildButton, failedBadge, masterTakeOf, playButton, playingLabel, runningText, songState, stopButton } from '../lib/transport-model.mjs';
import { liveActive, onLiveChange, stopLive } from './component-live.js';
import './live-chain-ui.js';   // the bar of the Fuse chain (the chain itself starts from the Studio window of an effect)
import { buildAndPlayClientPreview, cancelClientPreview, clientPreviewProgress, clientPreviewRunning, subscribePreviewProgress } from './clientside-preview.js';
import { announcement, buildState, percentOf } from '../lib/build-status.mjs';
import { missingPacks, offerPacks } from './packs-card.js';
import { missingLabel } from '../lib/packs-card.mjs';

const masterTake = () => masterTakeOf(S.build.takes || {}, flat().nodes.map((n) => n.id), flat().nodes);

const songStatus = () => songState(flat().nodes, S.build.takes || {}, S.build.status || {});
const transportContext = () => ({ hasDoc: !!S.doc, peek: !!S.peek && !S.peek.ai, errors: S.doc ? S.doc.diagnostics.filter((d) => d.severity === 'error').length : 0,
  building: !!S.build.running || clientPreviewRunning(), live: wayToPlay() === 'live' });

const PLAY_GLYPH = '<svg class="glyph" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M7 4.5v15l12-7.5z"/></svg>';
const STOP_GLYPH = '<svg class="glyph" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><rect x="6" y="6" width="12" height="12" rx="1.5"/></svg>';

// the one Stop button (cancels a build, otherwise stops the audio), the Play button and the line that says what plays
let lastPlaybackKey = '';
function renderPlaybackState(state = playerState()) {
  const button = $('#btn-stop');
  if (!button) return;
  // the player calls this every frame while a song plays: write the header only when what it shows changed
  const others = othersPlay(), waits = startBar() > 1;   // standing still behind bar 1: Stop goes back to bar 1
  const key = [others, waits, state.playing, state.songPreview, state.loading, state.take, state.source, state.auditionBlock, state.loop, !!S.aiPlaying, liveActive(),
    !!S.build.running, clientPreviewRunning(), masterTake(), Object.keys(S.build.takes || {}).length].join('|');
  if (key === lastPlaybackKey && button.isConnected) return;
  lastPlaybackKey = key;
  // a live preview of a component is something Stop ends too, and a playback that is still being fetched
  const hearing = state.playing || !!state.loading || !!S.aiPlaying || liveActive() || others;
  const clientBuilding = clientPreviewRunning() && !S.build.running;
  const stopper = stopButton({ building: !!S.build.running || clientPreviewRunning(), playing: hearing });
  // always the SVG square (issue 134): what a press does is in the name and the tooltip, and the colour of the state
  if (!button.querySelector('.glyph')) button.innerHTML = STOP_GLYPH;
  button.setAttribute('aria-label', clientBuilding ? 'Cancel client preview' : stopper.label.replace('■ ', ''));
  button.title = clientBuilding ? 'Cancel the client-side preview currently being prepared.' : stopper.title;
  button.disabled = stopper.disabled && !waits;
  if (stopper.disabled && waits) button.title = 'Back to bar 1.';
  button.dataset.mode = stopper.mode;
  button.classList.toggle('playing', hearing);
  button.setAttribute('aria-pressed', String(hearing));
  const loop = $('#btn-loop');
  loop.classList.toggle('on', state.loop);
  loop.setAttribute('aria-pressed', String(state.loop));
  loop.setAttribute('aria-checked', String(state.loop));
  loop.textContent = `${state.loop ? '✓ ' : ''}⟳ Loop`;
  const text = playingLabel(state, S.build.takes || {}, masterTake());
  const label = $('#b-playing');
  const shown = text || (S.aiPlaying ? '▶ the AI proposal' : others ? '▶ the pattern' : '');
  label.style.visibility = shown ? '' : 'hidden';   // it keeps its room: Stop does not move when the badge appears (issue 132)
  label.textContent = shown;
}

function renderTransport() {
  const ctx = transportContext(), state = songStatus();
  const b = buildButton(ctx);
  $('#btn-build').disabled = b.disabled;
  $('#btn-build').title = `${b.title}${keyHint('build')}`;
  const p = playButton(ctx, state, masterTake());
  const play = $('#btn-preview');
  // the button keeps the room of its longest name, so the short one stands beside the glyph instead of leaving it empty
  if (p.label === '▶ Play') play.innerHTML = `${PLAY_GLYPH}<span class="playname">Play</span>`; else play.textContent = p.label;
  play.setAttribute('aria-label', p.label.replace('▶ ', ''));
  play.title = `${p.title}${keyHint('play-pause')}`;
  play.disabled = p.disabled;
  play.dataset.action = p.action;
  const bake = $('#btn-bake-dyn');
  // the command lives in the More menu on a phone and in the menu of the empty canvas on a desktop (the main row keeps Build, Play and Stop): the button stays out of sight and says whether it can be used
  if (bake) bake.disabled = !(!S.peek && !S.build.running && Object.keys(S.build.status || {}).length && S.doc?.bakeableClock);
  const clientPreview = $('#btn-build-play-preview');
  // while a preview runs, a click starts a newer one in its place (a server build still blocks it)
  if (clientPreview) clientPreview.disabled = !!blockedReason({ ...transportContext(), building: !!S.build.running }) || !!S.peek;
  const range = $('#btn-play-range');
  range.style.display = S.range ? '' : 'none';
  if (S.range) {
    const last = S.range.firstBar + S.range.bars - 1;
    range.textContent = `▶ bars ${S.range.firstBar}–${last}`;
    range.title = `Build and play only bars ${S.range.firstBar} to ${last} (the bars chosen in the arrangement ruler).`;
    range.disabled = p.disabled;
  }
  const badge = failedBadge(state);
  const failed = $('#b-failed');
  // a block whose sound pack is not here fails, or plays silence with only a warning (the kit of a drums block): the label says it either way, and opens the card that fetches the pack
  const packs = Object.keys(S.build.status || {}).length ? packsAfterBuild() : [];
  failed.style.display = (badge || packs.length) && !S.build.running ? '' : 'none';
  if (badge || packs.length) {
    failed.textContent = packs.length ? missingLabel(packs) : badge.text;
    failed.title = packs.length ? 'A sound pack this song plays is not on this computer, so blocks fail or are silent. Click to get it.' : badge.title;
  }
}

// which packs the last build missed: asked once per build, and the header is drawn again when the answer is there
let packsFor = null, packsMissed = [];
function packsAfterBuild() {
  if (S.build.running) return [];
  if (packsFor !== S.build) {
    packsFor = S.build; packsMissed = [];
    const asked = S.build;
    missingPacks().then((packs) => { if (S.build === asked && packs.length) { packsMissed = packs; renderTransport(); } });
  }
  return packsMissed;
}

/** Play the built song, or build what is out of date first and then play it (the Play button and the space bar). */
async function playSong() {
  // Nectar: Space and Play play what there is while a build runs, and leave the build alone; AMPLE says that a build runs, as it always did
  if (S.build.running && behaviour('transport.modes') === 'pattern-song' && masterTake()) { try { await play(masterTake(), startSeconds()); } catch (e) { if (!e.toasted) toast(e.message); } return; }
  const p = playButton(transportContext(), songStatus(), masterTake());
  if (p.disabled) { toast(p.title); return; }
  if (p.action === 'play') { try { await (paused && paused === masterTake() ? resumeSong() : play(masterTake(), startSeconds())); } catch (e) { if (!e.toasted) toast(e.message); } return; }
  if (wayToPlay() === 'live') { await buildAndPlayClientPreview({ from: S.range ? 0 : startSeconds() }); return; }
  await previewSong();
}

// a pause of the song: the take that waits. Only where Play is also Pause (transport.modes); else Space and Stop end the song as they always did
let paused = null;
const resumeSong = () => { const take = paused; paused = null; return toggle(take); };
const songPlayer = {
  id: 'song', front: () => true, play: () => playSong(), stop: () => { paused = null; return stopSomething(); }, bar: () => (playerState().playing ? songBarNow() : null),
  playing: () => playerState().playing || !!S.aiPlaying || liveActive(), busy: () => !!playerState().loading || !!S.build.running || clientPreviewRunning(),
  get pause() { return behaviour('transport.modes') === 'pattern-song' && playerState().playing && playerState().take === masterTake() ? () => { paused = masterTake(); pause(); } : undefined; },
};

/** Stop: cancel the build when one runs, otherwise stop the audio. */
function stopSomething() {
  stopLive();   // a live preview of a component (it has no take in the player)
  import('./ai.js').then((m) => m.stopPreview()).catch(() => {});   // the audio of an AI proposal comes through its own player
  cancelClientPreview();
  if (S.build.running) { stopBuild(); return; }
  stop(); stopTranscription();
}

function renderHeader() {
  const noSong = !S.path;   // no song loaded: the source editor is closed and the empty canvas gets its own pattern
  $('#vs-source').disabled = noSong;
  $('#vs-source').title = noSong ? 'Open a song first: there is no source to edit yet' : '';
  $('#canvaswrap').classList.toggle('nosong', noSong);
  if (noSong && V.mode === 'src') setView('blocks', true);
  $('#b-dirty').style.display = dirty() && !S.peek ? '' : 'none';
  $('#btn-undo').disabled = !S.undo.length || !!S.peek;
  $('#btn-redo').disabled = !S.redo.length || !!S.peek;
  $('#btn-save').disabled = !dirty() || !!S.peek;
  renderTransport();
  renderPlaybackState();
  ['btn-cp', 'btn-promote', 'btn-fork'].forEach((id) => { $(`#${id}`).disabled = !!S.peek || !S.history; });
  $('#ro-file').textContent = S.peek?.ai ? `Proposal · ${S.peek.targetPath || S.path || 'The song'}` : S.modulePath || S.path || 'The song';
  updateBanner();
  renderBuildProgress();
  renderHistoryHeader();
}

/** The progress bar and its text; the preview calls it alone on every block it starts or finishes (subscribePreviewProgress). */
function renderBuildProgress() {
  const done = S.build.completed?.size || 0;
  const total = S.build.queued?.size || 0;
  const preview = clientPreviewRunning() ? clientPreviewProgress() : null;   // the preview shows its own progress also while it waits for a server render
  const server = S.build.running ? total ? `· server render ${done}/${total}${runningText(S.build.live)}`.replace(/^/, ' ') : ' · server render' : '';
  $('#bfill').style.width = preview ? `${Math.round(Math.min(1, preview.done.size / Math.max(preview.total, 1)) * (preview.phase ? 1 : 0.95) * 100)}%` : S.build.running ? `${Math.round((done / Math.max(total, 1)) * 100)}%` : '0';
  $('#btxt').textContent = preview ? (preview.phase ? `preview · ${preview.phase}` : `preview ${Math.min(preview.done.size, preview.total)}/${preview.total}${preview.active.length ? ` · ${preview.active.at(-1)}` : ''}${server}`) : S.build.running ? `building ${done}/${total || '?'}${runningText(S.build.live)}` : clientPreviewRunning() ? 'preparing client preview' : 'idle';
  announceBuildProgress(preview ? percentOfPreview(preview) : percentOf(done, total), $('#btxt').textContent, buildState({
    running: S.build.running, previewRunning: Boolean(preview), failed: Object.values(S.build.status || {}).filter((s) => s?.status === 'failed').length,
  }));
  $('#btxt').title = preview ? (preview.phase ? `Preview: ${preview.phase}` : `Preview: ${preview.done.size} of ${preview.total} blocks ready. Working on: ${preview.active.join(', ') || 'the next block'}${server ? '. A block is being rendered on the server.' : ''}`) : '';
}

/** The progress readout is a progress bar with a value, and a hidden polite status says when a build starts, finishes or fails (not on every tick). */
let announcedState = null;
function announceBuildProgress(percent, text, state) {
  const bar = $('#bprog');
  bar.setAttribute('role', 'progressbar');
  bar.setAttribute('aria-label', 'Build progress');
  bar.setAttribute('aria-valuemin', '0');
  bar.setAttribute('aria-valuemax', '100');
  bar.setAttribute('aria-valuenow', String(percent));
  bar.setAttribute('aria-valuetext', text);
  let status = document.getElementById('build-status');
  if (!status) {
    status = el('div', { id: 'build-status', className: 'sr-only', role: 'status', 'aria-live': 'polite' });
    document.body.append(status);
  }
  const say = announcement(announcedState, state, Object.values(S.build.status || {}).filter((s) => s?.status === 'failed').length);
  if (say) status.textContent = say;
  announcedState = state;
}
const percentOfPreview = (preview) => percentOf(Math.min(preview.done.size, preview.total) * (preview.phase ? 1 : 0.95), preview.total);

function renderAll() {
  renderHeader();
  renderGraph();
  renderProps();
  renderMidiPropertyTools();
  renderBottom();
  renderFiles();
  renderPlugins();
  renderHistory();
  renderEditHistory();
  renderDetail();
  renderBranches();
  renderVariants();
  renderArrangement();
  // the Playlist is a view behind a setting: while it is off nothing of it is loaded
  if (localStorage.getItem('ample.playlist.on') === '1') import('./playlist.js').then((m) => { m.syncTab(); m.renderPlaylist(); }).catch((e) => console.error('playlist', e));
  // the Performance tab is opt-in as well: nothing of it is loaded while the setting is off
  if (localStorage.getItem('ample.performance.enabled') === '1') {
    import('./performance-view.js').then((m) => { m.syncTab(); m.render(); }).catch((e) => console.error('performance', e));
  }
  if (V.mode === 'bm') renderBranchManager();
  if ($('#pane-struct').style.display !== 'none') renderStructure();
}

async function openProjectFile(path, stillWanted) {
  const extension = extensionOf(path);
  const node = flat().nodes.find((item) => item.params?.file === path);
  if (AUDIO_EXTENSIONS.includes(extension)) { await playProjectFile(path); return true; }
  if (MIDI_EXTENSIONS.includes(extension)) {
    const details = await api.get(`/api/midi/info?file=${encodeURIComponent(path)}`);
    if (!stillWanted()) return false;
    if (node) select(node.id);
    toast(`${details.tracks} MIDI tracks · ${Math.round(60_000_000 / details.microsecondsPerQuarter)} BPM · ${details.bars} bars · ${details.lengthTicks} ticks`);
    return true;
  }
  // a sequence file: the sequencer of the block that uses it, or the text of the file when no block uses it yet
  if (SEQUENCE_EXTENSIONS.includes(extension)) { const { getRecoveryDraft } = await import('../lib/recovery-drafts.mjs'); const draft = getRecoveryDraft(localStorage, S.project?.id || '', path); if (draft) return openProjectTextFile(path, stillWanted);   // unsaved text (from Koda, or typed) is shown as text, not hidden behind the sequencer
    // in the Source view a tab of a sequence file shows its text there (switching between the song and its sequence file); elsewhere it opens the sequencer
    if (node?.tpl === 'sequencer' && V.mode !== 'src') { const { openSequencer } = await import('./sequencer.js'); if (!stillWanted()) return false; openSequencer(node.id); return true; } return openProjectTextFile(path, stillWanted); }
  // a tracker file or a module: the tracker editor; in the Source view a tracker text shows its text there
  if (MODULE_EXTENSIONS.includes(extension) || (TRACKER_EXTENSIONS.includes(extension) && V.mode !== 'src')) {
    const { openTracker } = await import('./tracker.js');
    return stillWanted() && Boolean(await openTracker(path));
  }
  if (TRACKER_EXTENSIONS.includes(extension)) return openProjectTextFile(path, stillWanted);
  if (LYRICS_EXTENSIONS.includes(extension) && node?.tpl === 'lyrics') { await openLyrics(node); return true; }
  if (TEXT_EXTENSIONS.includes(extension)) return openProjectTextFile(path, stillWanted);
  toast(`${path} is selected in the Project panel; no editor is registered for this file type.`);
  return false;
}

/** Every open request (an ample:open or ample:open-file event) gets one answer, ample:open-result { path, ok, request }, so the one who asked keeps or takes back its own request (tabs.js). */
const answerOpen = (request, ok) => document.dispatchEvent(new CustomEvent('ample:open-result', { detail: { path: request.detail, ok, request } }));

function wire() {
  $('#btn-save').onclick = save;
  $('#save-ctl-top')?.append(createSaveControl({ compact: true }));
  $('#btn-undo').onclick = undo;
  $('#btn-redo').onclick = redo;
  $('#btn-build').onclick = () => build();
  $('#btn-bake-dyn').onclick = () => bakeDynamicHelpers();
  registerPlayer(songPlayer);
  initPatternPlayer();
  initTransportBar();
  $('#btn-stop').onclick = () => stopAll();
  $('#btn-preview').onclick = () => (behaviour('transport.modes') === 'pattern-song' ? playPause() : playSong());
  $('#btn-loop').onclick = () => { const on = !playerState().loop; setLoop(on); import('./ai.js').then((m) => m.setPreviewLoop(on)); };
  const popup = (button, menu) => {
    const close = () => { menu.hidden = true; button.setAttribute('aria-expanded', 'false'); };
    button.onclick = () => { menu.hidden = !menu.hidden; button.setAttribute('aria-expanded', String(!menu.hidden)); };
    document.addEventListener('pointerdown', (event) => { if (!button.parentElement.contains(event.target)) close(); });
    button.parentElement.addEventListener('keydown', (event) => { if (event.key === 'Escape') { close(); button.focus(); } });
  };
  popup($('#btn-play-options'), $('#play-options'));
  $('#btn-build-play-preview').onclick = () => { $('#play-options').hidden = true; $('#btn-play-options').setAttribute('aria-expanded', 'false'); buildAndPlayClientPreview(); };
  popup($('#btn-volume'), $('#play-volume'));
  initVolumeUi();
  $('#btn-play-range').onclick = () => { if (S.range) previewSong(S.range); };
  const openLog = () => $('#btabs button[data-t="log"]')?.click();
  const openFailed = async () => { if (!(packsAfterBuild().length && await offerPacks({ again: () => previewSong(), play, force: true }))) openLog(); };
  $('#b-failed').onclick = openFailed;
  $('#b-failed').onkeydown = (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); openFailed(); } };
  // the keys of these are in the key sets (web/lib/key-sets.mjs): in the set AMPLE Space plays or stops and Ctrl+B builds (Ctrl+Enter already applies the source editor).
  // Space and Stop go through the transport bar, which knows every player (the song, a pattern, the sequencer that is in front)
  registerSongCommands({
    // Nectar: Space is the button Play, on the player that is in front. AMPLE: Space is the song and nothing else, as it always was
    playOrStop: () => { if (behaviour('transport.modes') === 'pattern-song') return playPause(); if (playerState().playing) return stop(); return playSong(); },
    build: () => { if (!$('#btn-build').disabled) build(); },
    stop: () => stopAll(),
  });
  onWay(renderTransport); onBehaviour(renderTransport);   // the button Play says what it plays
  onKeys(renderTransport);   // the tooltips name the keys that hold
  initHistory();
  initKeymap();
  initMixerView();
  initBuildProgress();
  initHelpMenu();
  initMenuBar();
  initPlaces();
  initStatusBar();
  loadBlockWaves();
  navigator.mediaDevices?.addEventListener?.('devicechange', checkOutputDevice);
  checkOutputDevice();
  $('#btn-new').onclick = () => runCommand('new-song');
  initSelectionGuard();
  initMobile();
  initViews();
  initSource();
  initLyrics();
  initPluginUi();
  initPatternView();
  initSequencer();
  initTracker();
  initLibraryUi();
  initBranchManager();
  initProjects();
  askStorageFolders().then(askPluginApprovals);   // one question at a time
  onPlayer(renderPlaybackState);
  onLiveChange(() => renderPlaybackState());
  onStartBar(() => renderPlaybackState());
  onLoopPlayer(() => renderPlaybackState());   // a pattern that goes round has a player of its own
  async function handleOpen(request) {
    const path = request.detail;
    if (openedElsewhere(path)) return;
    const stillWanted = beginTabOpen(request);
    try {
      if (request.type === 'ample:open-file' && request.asText) { answerOpen(request, await openProjectTextFile(path, stillWanted) !== false); return; }
      if (request.type === 'ample:open-file') {
        answerOpen(request, await openProjectFile(path, stillWanted) !== false);
        return;
      }
      if (!(await confirmLeaveTextFile(path)) || !stillWanted()) { answerOpen(request, false); return; }
      const currentSong = isTabReactivation(request) && path === S.path;
      const opened = currentSong || await openDoc(path, stillWanted);
      if (opened && stillWanted()) resetSourceFile();
      answerOpen(request, opened);
    } catch (error) {
      if (stillWanted()) toast(error.message);
      answerOpen(request, false);
    }
  }
  document.addEventListener('ample:open', handleOpen);
  document.addEventListener('ample:open-file', handleOpen);
  document.addEventListener('ample:reveal-file', (e) => revealInProject(e.detail));
  $('#lib-q').oninput = renderLib;
  document.addEventListener('ample:components-changed', () => { renderLib(); import('./component-library.js').then((m) => m.refreshComponentLibraryIfOpen()).catch(() => {}); });
  document.querySelectorAll('#ltabs button').forEach((b) => {
    b.onclick = () => {
      document.querySelectorAll('#ltabs button').forEach((x) => x.classList.toggle('on', x === b));
      $('#pane-lib').style.display = b.dataset.l === 'lib' ? '' : 'none';
      $('#pane-struct').style.display = b.dataset.l === 'struct' ? '' : 'none';
      $('#pane-tpl').style.display = b.dataset.l === 'tpl' ? '' : 'none';
      $('#pane-clib').style.display = b.dataset.l === 'clib' ? '' : 'none';
      $('#pane-files').style.display = b.dataset.l === 'files' ? '' : 'none';
      document.querySelectorAll('#ltabs button').forEach((x) => x.setAttribute('aria-selected', String(x === b)));
      if (b.dataset.l === 'struct') renderStructure();
      if (b.dataset.l === 'tpl') renderTemplates();
      if (b.dataset.l === 'clib') import('./component-library.js').then((m) => m.renderComponentLibrary()).catch((x) => toast(x.message));
    };
  });
  document.querySelectorAll('#btabs button[data-t]').forEach((b) => { b.onclick = () => {
    if (b.classList.contains('on') && !$('#bottom').classList.contains('min')) { $('#b-min').click(); return; }
    if ($('#bottom').classList.contains('min')) $('#b-min').click();
    setBottomTab(b.dataset.t);
    if (b.dataset.t === 'assistant') import('./ai.js').then((m) => m.renderAssistantPanel());
  }; });
  document.querySelectorAll('[data-later]').forEach((b) => { b.title = `Arrives with ${b.dataset.later}`; });
}

async function start() {
  window.AMPLE_STATE = S;
  window.AMPLE_API = api;
  initToken();
  import('./ai.js').then((m) => m.aiStatus()).catch(() => {});
  mountStudioGallery();
  initLayout();
  initNectarLayout();
  initCanvasHint();
  initKoda();
  $('#btn-koda').onclick = () => toggleKoda();
  initKeysDock();
  initMidiTransport();
  initKeysLive();
  initLaunchkey();
  initSimulator();
  import('./typing-keys.js').then((m) => m.startTypingKeys()).catch((error) => console.warn('typing keys', error));   // the computer keyboard as a piano, when the person has it on
  initCanvas();
  initMobileCanvas();
  initArrangement();
  initPlayLights();
  wire();
  subscribe(renderAll);
  subscribePreviewProgress(renderBuildProgress);
  subscribeSelection(() => { paintSelection(); renderProps(); renderMidiPropertyTools(); if ($('#pane-struct').style.display !== 'none') renderStructure(); });
  connectEvents({
    'build.progress': onBuildProgress,
    'build.block': onBlockProgress,
    'doc.changed': (e) => {
      const version = e.Version ?? e.version;
      if (quiet.edits) changeWhileEditing(e.Path ?? e.path, version);
      if (S.doc && !S.peek && !quiet.edits && version > S.doc.version) reloadDoc().catch(() => {});
      refreshProjectPanel().catch(() => {});
    },
    'files.changed': () => { document.dispatchEvent(new CustomEvent('ample:files-changed')); refreshProjectPanel().catch(() => {}); refreshInputs().catch(() => {}); },
    'history.changed': () => { loadHistory().catch(() => {}); },
    'autosave.refused': (e) => toast(e.message ?? e.Message),
    'library.changed': () => { refreshLibrary().catch(() => {}); refreshMounts(); },
    'plugins.changed': () => { askPluginApprovals(); api.get('/api/plugins').then((p) => { S.plugins = p.plugins || []; notify(); }).catch(() => {}); },
    open: () => { import('./new-version.js').then((m) => m.askNewVersion()).catch(() => {}); if (S.project) { reloadDoc({ ifChanged: true }).catch(() => {}); loadHistory().catch(() => {}); } },
  });
  try {
    loadHistory().catch(() => {});   // the history graph is the slowest answer of the start (seconds on a big project) and nothing on the first screen needs it: it fills in when it arrives
    await Promise.all([loadProject(), loadProjectWorkflow()]);
    initProjectPanel();
    initTabs();
    renderLib();
    refreshMounts();
    if (graphBroken()) {
      setView('src', true);
      toast('This project opened with errors that stop the blocks from being read, so it starts in the code view. Fix them to use the Blocks view.');
    } else startLanes();
    import('./package.js').then((m) => m.askStoppedImports()).catch(() => {});
    setTimeout(() => import('./storage.js').then((m) => m.storageHint()), 4000);
    setTimeout(() => import('./browser-view.js').then((m) => m.watchBrowserView()), 3000);   // the browser of the assistant shows here when it waits for a person (sign-in, a human check)
    api.get('/api/health').then((h) => { if ((h.pendingRegens || []).length || h.pendingRegens > 0) toast('A regeneration is waiting for your decision: select the block and look at its controls. The previous take is still the one in use.'); }).catch(() => {});
  } catch (e) {
    if (e.status !== 401 && e.code !== 'AMP5284') toast(`${e.code ? `${e.code}: ` : ''}${e.message}. Open the address that "ample serve" printed.`);   // a lost session has its own page or box: no second message
  }
  applyView();
  notify();
  document.body.dataset.ready = '1';
  import('./sample-check.js').then((m) => m.initSampleCheck({ again: () => previewSong(), play }));
  hideBoot();
  await runFirstTimeWizard();
}

/** The loading overlay (plain HTML at the top of the page) fades away once the studio is ready for use; a failed start never leaves it standing. */
function hideBoot() {
  const boot = document.getElementById('boot');
  if (!boot || boot.classList.contains('done')) return;
  boot.classList.add('done');
  setTimeout(() => boot.remove(), 500);
}
setTimeout(hideBoot, 20000);

/** Opens a song the way every list does, so that it gets its tab; done when it is open. */
const openAsAsked = (path) => new Promise((resolve) => {
  const request = new CustomEvent('ample:open', { detail: path });
  const answered = (event) => { if (event.detail.request !== request) return; document.removeEventListener('ample:open-result', answered); resolve(event.detail.ok); };
  document.addEventListener('ample:open-result', answered);
  document.dispatchEvent(request);
});

/** The first start of a project (first-run.js): the question how the person likes to work, once; then a new project opens its first song: the Beat, or the demo, which then plays. */
async function runFirstTimeWizard() {
  try {
    const { firstRunState, firstStart } = await import('./first-run.js');
    const state = await firstRunState();
    if (!state?.pending) return;
    const result = await firstStart(state);
    const before = S.path;
    if (result.open) await openAsAsked(result.open);
    if (before && S.path !== before) leaveTab(before);   // the page had opened the demo song before the question: only the first song is meant to be open
    startLanes();   // the workflow was chosen just now: its first view
    if (result.play) playSong().catch((e) => { if (!e.toasted) toast(e.message); });
  } catch (e) { console.error('first-run', e); }
}

start();
