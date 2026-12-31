// What the rows of the menu bar do when they are not a command of keymap.js. Every one goes through the function or the button that the page already has.
import { $, el, ask, toast, THEMES, currentTheme, setTheme } from './ui.js';
import { editWhy, runEdit } from './edit-acts.js';
import { api } from './api.js';
import { S, flat, readOnly, select, notify, leavePeek, enterPeek, stopBuild } from './store.js';
import { V, setView } from './views.js';
import { runCommand, focusLibrarySearch } from './keymap.js';
import { openLeft } from './layout.js';
import { resetPanels } from './layout.js';
import { frame } from './phone-frame.js';
import { resetLanes, showPart, lanesOn, partsInPlace } from './nectar-layout.js';
import { setBottomTab } from './panels.js';
import { histModel, fmtTime, shortId } from './history-model.js';
import { playerState } from './player.js';
import { chooseWay, wayToPlay } from './play-way.js';
import { playMode, noPatternReason, othersPlay, stopAll } from './transport-bar.js';
import { listening, toggleListening } from './listen.js';
import { recordState, metronomeOn, countInOn } from './live-adapter.js';
import { clickDb, setClickDb } from './song-click.js';
import { typingKeysOn, toggleTypingKeys } from './typing-keys.js';
import { openKeysDock, openKeysTab, knobMovesOn, setKnobMoves } from './keys-dock.js';
import { player as keysPlayer } from './keys-play.js';
import { simulatorOpen, showSimulator } from './display-simulator.js';
import { BLOCK_WAVES, blockWaveStyle, chooseBlockWaves } from './block-waves.js';
import { playLightsOn } from './play-fx.js';
import { chooseWorkflow, personWorkflow } from './workflow.js';
import { boardWhy, pasteSpecial } from './board-edit.js';
import { kodaState, toggleKoda, hideKoda, muteKoda, homeKoda, ask as askKoda, currentSubject } from './koda.js';

// a command whose button is not on the page says so; it never does nothing without a word
const click = (selector) => {
  const button = $(selector);
  if (!button) throw new Error('This is not on the page now, so nothing was done.');
  button.click();
};
const noSong = () => (S.path ? null : 'Open a song first.');
const noWrite = () => noSong() ?? (readOnly() ? 'The song is read-only.' : null);
const noHistory = () => (S.history ? null : 'The history of this project is not loaded.');
const noDisabled = (selector, reason) => () => ($(selector)?.disabled ? reason : null);
const chosenNode = () => flat().nodes.find((n) => n.id === S.sel);
const noChosen = () => (chosenNode() ? null : 'Choose a block first.');

const openLeftTab = (tab) => { openLeft(); click(`#ltabs button[data-l="${tab}"]`); };
const openBottom = (tab) => {
  if (!frame()) document.dispatchEvent(new CustomEvent('ample:place'));
  setBottomTab(tab); if (tab === 'assistant') import('./ai.js').then((m) => m.renderAssistantPanel());
};
const openLog = (kind) => { openBottom('log'); click(`#b-log [data-log-tab="${kind}"]`); };
const openHistory = (which) => { openBottom('hist'); click(which === 'edit' ? '#hist-edit-tab' : '#hist-project-tab'); };
const projects = (page) => import('./projects.js').then((m) => m.openProjects(page));

// ---- the view that was there before (View > Back and Forward) --------------------------------------------------------------------------------------------
const past = [], ahead = [];
let shown = 'blocks', going = false;
export function rememberView() {
  shown = V.mode;
  document.addEventListener('ample:view', (event) => {
    if (!going && event.detail !== shown) { past.push(shown); if (past.length > 40) past.shift(); ahead.length = 0; }
    shown = event.detail;
  });
  for (const [name, key] of VIEW_SWITCHES) document.body.classList.toggle(name, stored(key));
}
function travel(from, to) {
  const next = from.pop();
  if (!next) return;
  const now = V.mode;
  going = true;
  try { if (setView(next)) to.push(now); else from.push(next); } finally { going = false; }
}

// ---- switches of the look that are kept in this browser ---------------------------------------------------------------------------------------------------
const VIEW_SWITCHES = [['no-waveforms', 'ample.view.nowaveforms'], ['no-songwave', 'ample.view.nosongwave'], ['bar-labels', 'ample.view.barlabels']];
const stored = (key) => { try { return localStorage.getItem(key) === '1'; } catch { return false; } };
function flip(name, key) {
  const on = !stored(key);
  try { localStorage.setItem(key, on ? '1' : '0'); } catch { /* storage may be blocked: the switch holds until the page is left */ }
  document.body.classList.toggle(name, on);
}

// ---- Edit: every act goes to the editor that is in use (edit-acts.js) ---------------------------------------------------------------------------------------
async function findInSource() {
  if (V.mode !== 'src' && !setView('src')) return;
  const { sourceReady } = await import('./source.js');
  await sourceReady();
  const content = $('#se-cm .cm-content');
  if (!content) return;
  content.focus();
  // the search panel of the editor answers to its own key
  content.dispatchEvent(new KeyboardEvent('keydown', { key: 'f', code: 'KeyF', keyCode: 70, ctrlKey: true, metaKey: /Mac/.test(navigator.platform), bubbles: true, cancelable: true }));
}

const edit = (act) => ({ run: () => runEdit(act), why: () => editWhy(act) });

// ---- the parts that need a small question of their own ----------------------------------------------------------------------------------------------------
async function recentProjects() {
  const { projects: all } = await api.get('/api/projects');
  return all.filter((p) => !p.current && p.reachable);
}
let recent = [];
const refreshRecent = () => recentProjects().then((all) => { recent = all; });
async function openRecent(folder) {
  try { const answer = await api.post('/api/projects/open', { folder }); window.open(answer.url, '_blank'); } catch (e) { toast(`${e.code ? `${e.code}: ` : ''}${e.message}`); }
}

/** Lets the person choose a file of the project; `accept` is a list of extensions with the dot, empty for every file. */
async function chooseFile(accept, then) {
  const { openProjectFilePicker } = await import('./filepicker.js');
  const path = await openProjectFilePicker('', accept, 'file');
  if (path) await then(path);
}
const openFileInTab = (path) => document.dispatchEvent(new CustomEvent(/\.amplet$/i.test(path) ? 'ample:open' : 'ample:open-file', { detail: path }));

async function newFolder() {
  const [{ addNew }, kinds] = await Promise.all([import('./projectpanel.js'), api.get('/api/project/kinds')]);
  await addNew(kinds.find((kind) => kind.isFolder), '');
}

async function saveCopy() {
  const input = el('input', { value: `${S.path.replace(/^.*\//, '').replace(/\.amplet$/, '')}-copy`, 'aria-label': 'Name of the copy' });
  if (!(await ask('Save a copy', 'Writes the working copy to a new song of the project. This song stays open.', 
    [{ label: 'Cancel', value: false }, { label: 'Save a copy', value: true, primary: true }], [input]))) return;
  const { applyBeforeSave } = await import('./savecontrol.js');
  await applyBeforeSave();
  const made = await api.post('/api/doc/save-as', { path: S.path, name: input.value.trim() });
  toast(`Saved a copy as ${made.path}`);
}

async function lookOlder() {
  const model = histModel(S.history);
  if (!model) return;
  const nodes = [...model.byId.values()].sort((x, y) => String(y.at).localeCompare(String(x.at)));
  const list = el('select', { size: 12, 'aria-label': 'Checkpoint to look at' }, 
    nodes.map((n) => el('option', { value: n.nodeId, textContent: `${fmtTime(n.at)}  ${shortId(n.nodeId)}  ${n.message ?? ''}` })));
  list.selectedIndex = 0;
  if (!(await ask('Look at an older checkpoint', 'The song is shown as it was, read-only. Nothing changes.', 
    [{ label: 'Cancel', value: false }, { label: 'Look', value: true, primary: true }], [list]))) return;
  if (list.value) await enterPeek(list.value);
}
const here = () => histModel(S.history)?.hereId;
const history = () => import('./history.js');

async function buildAndPlay() {
  if (playerState().playing || othersPlay()) await stopAll();
  await (await import('./arrangement.js')).previewSong();
}

const openSounds = async () => {
  if (lanesOn()) { showPart('browser'); return; }
  (await import('./sound-browser.js')).addSoundsTab(true);
  openLeftTab('sounds');
};

const press = (selector, missing) => { const button = $(selector); if (button) button.click(); else toast(missing); };

export const ACTIONS = {
  // File
  newProject: { run: () => projects('new') },
  visualiser: { run: () => import('./visualiser.js').then((m) => m.openVisualiser()) },
  audioSetup: { run: () => import('./audio-setup.js').then((m) => m.openAudioSetup()) },
  waveStyles: {
    items: () => BLOCK_WAVES.map((style) => ({
      label: style.label, checked: style.value === blockWaveStyle(), disabled: readOnly(), reason: readOnly() ? 'The song is read-only' : '',
      fn: () => chooseBlockWaves(style.value).catch((error) => toast(`The waveform style is not saved: ${error.message}`)),
    })),
  },
  recent: {
    items: () => (recent.length
      ? recent.map((p) => ({ label: p.name, hint: p.shown ?? p.path, fn: () => openRecent(p.path) }))
      : [{ label: '(none yet)', disabled: true }]),
    refresh: refreshRecent,
  },
  projectChooser: { run: () => projects('recent') },
  goToFile: { run: () => chooseFile([], openFileInTab) },
  openFiles: { run: () => import('./tabs.js').then((m) => m.chooseOpenTab()) },
  reopenClosed: { run: () => import('./tabs.js').then((m) => m.reopenClosedTab()) },
  saveAs: { why: noSong, run: () => import('./savecontrol.js').then((m) => m.saveAs()) },
  saveCopy: { why: noSong, run: saveCopy },
  revert: { why: noSong, run: () => import('./savecontrol.js').then((m) => m.revert()) },
  importMidi: { why: noWrite, run: () => import('./canvas.js').then((m) => m.importMidiBlock(120, 120)) },
  importTracker: { run: () => chooseFile(['.mod', '.s3m', '.xm', '.it', '.mptm'], (path) => import('./tracker-import.js').then((m) => m.importModule({ path }))) },
  importShared: { run: () => chooseFile(['.ampletx'], (path) => import('./package.js').then((m) => m.openImportDialog(path))) },
  exportAudio: { why: noSong, run: () => import('./project-export.js').then((m) => m.exportOptionsDialog()) },
  exportShared: { why: noSong, run: () => import('./package.js').then((m) => m.openExportDialog()) },
  closeTab: { why: noSong, run: () => import('./tabs.js').then((m) => m.closeActiveTab()) },
  // Edit
  historyOfFile: { why: noSong, run: () => openHistory('edit') },
  cut: edit('cut'), copy: edit('copy'), paste: edit('paste'), delete: edit('delete'), selectAll: edit('selectAll'), undo: edit('undo'), redo: edit('redo'),
  pasteSpecial: { why: () => noSong() ?? boardWhy('paste'), run: pasteSpecial },
  findReplace: { why: noSong, run: findInSource },
  // View
  back: { why: () => (past.length ? null : 'There is no view to go back to.'), run: () => travel(past, ahead) },
  forward: { why: () => (ahead.length ? null : 'There is no view to go forward to.'), run: () => travel(ahead, past) },
  viewBlocks: { checked: () => V.mode === 'blocks', run: () => setView('blocks') },
  viewSource: { why: noSong, checked: () => V.mode === 'src', run: () => setView('src') },
  viewArrangement: { run: () => openBottom('arr') },
  viewPlaylist: { run: async () => { if (partsInPlace()) showPart('playlist'); else (await import('./playlist.js')).openPlaylist(); } },
  panelProject: { run: () => openLeftTab('files') },
  panelSounds: { run: openSounds },
  panelToolbox: { run: () => openLeftTab('lib') },
  panelTemplates: { run: () => openLeftTab('tpl') },
  panelOutline: { run: () => openLeftTab('struct') },
  panelProperties: { checked: () => $('#tg-right').getAttribute('aria-pressed') === 'true', run: () => click('#tg-right') },
  panelSourceControl: { run: () => openHistory('project') },
  panelRedux: { run: () => openHistory('edit') },
  panelErrors: { run: () => openBottom('errors') },
  panelBuildLog: { run: () => openLog('build') },
  panelSongLog: { run: () => openLog('song') },
  panelPatterns: { why: () => (chosenNode()?.tpl === 'drums' ? null : 'Choose a drums block first.'), run: () => import('./patternview.js').then((m) => m.openPatternView(S.sel)) },
  panelKeyboard: { run: () => openKeysDock() },
  panelAssistant: { run: () => openBottom('assistant') },
  midiDevices: { run: () => openKeysTab('devices') },
  midiMappings: { run: () => openKeysTab('mappings') },
  midiPads: { run: () => openKeysTab('pads') },
  midiMonitor: { run: () => openKeysTab('monitor') },
  simulator: { checked: () => simulatorOpen(), run: () => showSimulator(!simulatorOpen()) },
  blockControls: { why: noChosen, run: () => import('./canvas.js').then((m) => m.openAdvancedFor(chosenNode())) },
  fitBoard: { run: async () => { if (V.mode !== 'blocks') setView('blocks'); (await import('./canvas.js')).fit(); } },
  playLights: { checked: () => playLightsOn(), run: () => click('#z-lights') },
  blockWaveforms: { checked: () => !stored('ample.view.nowaveforms'), run: () => flip('no-waveforms', 'ample.view.nowaveforms') },
  songWaveform: { checked: () => !stored('ample.view.nosongwave'), run: () => flip('no-songwave', 'ample.view.nosongwave') },
  barLabels: { checked: () => stored('ample.view.barlabels'), run: () => flip('bar-labels', 'ample.view.barlabels') },
  resetLayout: { run: () => { resetPanels(); resetLanes(); toast('The panels are back where they were at first.'); } },
  // Play
  modeBuild: { checked: () => wayToPlay() === 'exact', run: () => chooseWay('exact') },
  modeFuse: { checked: () => wayToPlay() === 'live', run: () => chooseWay('live') },
  modeNext: { run: () => chooseWay(wayToPlay() === 'live' ? 'exact' : 'live') },
  playPattern: { why: () => (playMode() === 'pattern' ? null : noPatternReason()), checked: () => playMode() === 'pattern', run: () => runCommand('pattern-song') },
  loop: { checked: () => playerState().loop, run: () => click($('#tb-repeat') ? '#tb-repeat' : '#btn-loop') },
  live: { why: noSong, checked: () => listening(), run: () => { if (V.mode !== 'src') setView('src'); toggleListening(); } },
  record: { why: noSong, checked: () => recordState() !== 'off', run: () => runCommand('record') },
  capture: { run: () => { openKeysDock(); const button = $('.keys-capture'); if (!button || button.disabled) toast('Play something first.'); else button.click(); } },
  knobMoves: { checked: () => knobMovesOn(), run: () => { setKnobMoves(!knobMovesOn()); toast(`Record knob moves: ${knobMovesOn() ? 'on' : 'off'}.`); } },
  metronome: { checked: () => metronomeOn(), run: () => runCommand('metronome') },
  countIn: { checked: () => countInOn(), run: () => runCommand('count-in') },
  ...Object.fromEntries([24, 18, 12, 6].map((db) => [`click${db}`, { checked: () => clickDb() === -db, run: () => setClickDb(-db) }])),
  midiIn: { why: () => (navigator.requestMIDIAccess ? null : 'This browser has no Web MIDI.'), checked: () => $('.keys-midi')?.getAttribute('aria-pressed') === 'true',
    run: () => { openKeysDock(); press('.keys-midi', 'This browser has no Web MIDI.'); } },
  typingKeys: { checked: () => typingKeysOn(), run: () => toggleTypingKeys() },
  allNotesOff: { run: () => { keysPlayer.allOff(); toast('All notes are off.'); } },
  // Build
  buildAndPlay: { why: noDisabled('#btn-build', 'A build is not possible now.'), run: buildAndPlay },
  bakeClock: { why: noDisabled('#btn-bake-dyn', 'The last build has no clock values to bake.'), run: () => click('#btn-bake-dyn') },
  clearTakes: { why: noWrite, run: () => import('./song-takes.js').then((m) => m.clearSongTakes()) },
  // Project
  storage: { run: () => projects('storage') },
  backups: { run: () => projects('backup') },
  newFolder: { run: newFolder },
  checkpoint: { why: noDisabled('#btn-cp', 'A checkpoint is not possible now.'), run: () => click('#btn-cp') },
  lookOlder: { why: noHistory, run: lookOlder },
  exitPreview: { why: () => (S.peek ? null : 'You are not looking at an older checkpoint.'), run: () => leavePeek() },
  branches: { run: () => setView('bm') },
  historyGraph: { run: () => openHistory('project') },
  compare: { why: noHistory, run: () => history().then((m) => m.compareDialog()) },
  newBranch: { why: noHistory, run: () => history().then((m) => m.forkFrom(here(), true)) },
  tagState: { why: noHistory, run: () => history().then((m) => m.tagNode(here())) },
  promote: { why: noDisabled('#btn-promote', 'Not possible now.'), run: () => history().then((m) => m.promote()) },
  cleanHistory: { why: noHistory, run: () => history().then((m) => m.cleanup()) },
  // Tools
  hum: { why: noSong, run: () => import('./hum.js').then((m) => m.startHum()) },
  transcribe: { why: noSong, run: () => import('./transcription.js').then((m) => m.openTranscription()) },
  soundCheck: { why: noSong, run: () => import('./soundcheck.js').then((m) => m.openSoundCheck()) },
  analyse: { why: noSong, run: () => import('./analysis.js').then((m) => m.openAnalysis()) },
  soundPacks: { run: () => import('./soundpacks.js').then((m) => m.openSoundPacks()) },
  chooseSample: { run: () => import('./samples-window.js').then((m) => m.openSamplesWindow()) },
  libraries: { run: () => import('./libraryui.js').then((m) => m.openLibrary()) },
  // Options
  settings: { run: () => import('./workflow-settings.js').then((m) => m.openWorkflowSettings()) },
  workflowAmple: { checked: () => personWorkflow() === 'ample', run: () => chooseWorkflow('ample') },
  workflowNectar: { checked: () => personWorkflow() === 'nectar', run: () => chooseWorkflow('nectar') },
  themes: { items: () => THEMES.map((t) => ({ label: t.label, checked: currentTheme() === t.value, fn: () => setTheme(t.value) })) },
  // Assistance and Help
  kodaShow: { checked: () => { const k = kodaState(); return k.enabled && !['hidden', 'hiding', 'peeking'].includes(k.presence); }, run: () => toggleKoda() },
  kodaAsk: { run: () => askKoda(currentSubject()) },
  kodaMute: { checked: () => kodaState().muted, run: () => { muteKoda(); toast(`Koda: ${kodaState().muted ? 'muted' : 'speaks again'}.`); } },
  kodaEdge: { run: () => hideKoda() },
  kodaCorner: { run: () => homeKoda() },
  kodaSignIn: { run: () => import('./koda-login.js').then((m) => m.openKodaLogin()) },
  assistantPermissions: { run: () => import('./ai.js').then((m) => m.openAiSettings()) },
  showTips: {
    run: () => {
      try { for (const key of ['ample.canvas-hint.seen', 'ample.rack-hint.seen']) localStorage.removeItem(key); } catch { /* storage may be blocked */ }
      if (V.mode !== 'blocks') setView('blocks');
      if ($('#hint').hidden) click('#z-help');
      toast('The tips show again.');
    },
  },
  guide: { run: () => window.open('/guide/', '_blank', 'noopener') },
  guideView: { run: () => window.open(`/guide/${GUIDE_PAGES[V.mode] ?? 'index.html'}`, '_blank', 'noopener') },
  helpPage: { run: () => window.open('/help', '_blank', 'noopener') },
  languageReference: { run: () => window.open('/help#language-index', '_blank', 'noopener') },
  doctor: { why: noSong, run: () => import('./doctor.js').then((m) => m.openDoctor()) },
  reportProblem: { run: () => window.open('https://github.com/ample-koda/ample/issues/new', '_blank', 'noopener') },
  about: { run: () => import('./about.js').then((m) => m.showAbout()) },
};

// the page of the guide about a view, as HelpAnchors.GuidePageFor of Serendipity
const GUIDE_PAGES = { blocks: 'first-song.html', src: 'code-examples.html', nectar: 'arrangement.html' };
