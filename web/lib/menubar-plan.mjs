// The menu bar of the web Studio as data: the menus, their order and their names are those of MainWindow.xaml of Serendipity (web/lib/test/menubar.test.mjs
// reads that file and fails when the two drift apart). A row says what it runs: `cmd` is a command of keymap.js (its keys and its reason come from there),
// `act` a function of web/app/menubar.js, `sub` a submenu, `dyn` a list that is made when the menu opens. `keys` is a key the page does not look up itself.
// An underscore stands before the access letter. No DOM.

const c = (label, cmd) => ({ label, cmd });
const a = (label, act, keys) => ({ label, act, ...(keys ? { keys } : {}) });
const s = (label, sub) => ({ label, sub });
const d = (label, dyn) => ({ label, dyn });

const help = [a('_Guide', 'guide'), a('Guide for this _view', 'guideView'), a('_Help page', 'helpPage'), a('_Language reference', 'languageReference')];

export const MENUS = Object.freeze([
  { id: 'file', label: '_File', rows: [
    c('_New song…', 'new-song'), c('New song from _template…', 'new-song-template'), a('New _project…', 'newProject'), '-',
    c('_Open project…', 'open-project'), d('Open _recent', 'recent'), a('Project c_hooser…', 'projectChooser'), '-',
    a('_Go to file…', 'goToFile'), a('Open _files…', 'openFiles'), a('Reopen c_losed tab', 'reopenClosed'), '-',
    c('_Save', 'save'), a('Save _as…', 'saveAs'), a('Save a cop_y…', 'saveCopy'), c('Save a new _version', 'save-new-version'),
    c('Save all', 'save-all'), a('Revert', 'revert'), '-',
    s('_Import', [c('_Song from another program…', 'import-project'), a('_MIDI…', 'importMidi'), a('_Tracker module…', 'importTracker'),
      a('Shared song (._ampletx)…', 'importShared')]),
    s('_Export', [a('_Song audio…', 'exportAudio'), a('Shared song (._ampletx)…', 'exportShared')]), '-',
    a('_Close', 'closeTab'),
  ] },
  { id: 'edit', label: '_Edit', rows: [
    a('_Undo', 'undo', 'Ctrl+Z'), a('_Redo', 'redo', 'Ctrl+Y'), a('_History of this file', 'historyOfFile'), '-',
    a('Cu_t', 'cut', 'Ctrl+X'), a('_Copy', 'copy', 'Ctrl+C'), a('_Paste', 'paste', 'Ctrl+V'), a('Paste _special (blocks)…', 'pasteSpecial', 'Ctrl+Shift+V'),
    c('_Duplicate', 'duplicate'), a('De_lete', 'delete', 'Del'), '-',
    a('Select _all', 'selectAll', 'Ctrl+A'), c('D_eselect', 'deselect'), '-',
    a('_Find and replace…', 'findReplace'),
  ] },
  { id: 'view', label: '_View', rows: [
    c('_Command palette…', 'palette'), a('Bac_k', 'back'), a('F_orward', 'forward'), '-',
    a('_Blocks', 'viewBlocks'), a('_Source', 'viewSource'), a('_Arrangement', 'viewArrangement'), c('_Piano roll', 'view.jam'), c('_Mixer', 'view.mixer'),
    a('P_laylist', 'viewPlaylist'), c('C_hannel rack', 'view.sequencer'), '-',
    s('Pa_nels', [
      a('Pro_ject', 'panelProject'), a('So_unds', 'panelSounds'), a('_Toolbox', 'panelToolbox'), a('Te_mplates', 'panelTemplates'),
      a('_Outline', 'panelOutline'), a('_Properties', 'panelProperties'), '-',
      a('Source _Control', 'panelSourceControl'), a('AMPLE _Redux', 'panelRedux'), '-',
      a('_Error List', 'panelErrors'), a('Build _Log', 'panelBuildLog'), a('_Song Log', 'panelSongLog'), '-',
      a('Patter_ns', 'panelPatterns'), a('Ke_yboard', 'panelKeyboard'), '-', a('_Assistant', 'panelAssistant'),
    ]),
    s('MIDI pan_els', [a('MIDI _Devices', 'midiDevices'), a('M_IDI Mappings', 'midiMappings'), a('Pad Mappin_g', 'midiPads'),
      a('MIDI Mo_nitor', 'midiMonitor'), a('Display Sim_ulator', 'simulator')]),
    s('_Windows', [a('_Visualiser', 'visualiser'), c('_Piano roll', 'view.jam'), c('_Tracker of the chosen block', 'view.tracker'), a('Co_ntrols of the chosen block', 'blockControls'), '-',
      c('Close the _loose windows', 'close-windows')]), '-',
    a('_Fit board', 'fitBoard'), a('Play li_ghts', 'playLights'), a('Wa_veforms on the blocks', 'blockWaveforms'),
    d('Waveform st_yle', 'waveStyles'), a('Waveform of _the song', 'songWaveform'), a('Labels on the toolbar', 'barLabels'), '-',
    a('_Reset window layout', 'resetLayout'),
  ] },
  { id: 'play', label: 'Pl_ay', rows: [
    c('_Play or pause', 'play-pause'), c('_Stop', 'stop'), '-',
    s('Play m_ode', [a('_Build', 'modeBuild'), a('_Fuse', 'modeFuse'), '-', a('_Next mode', 'modeNext')]),
    a('Pla_y the pattern, not the song', 'playPattern'), a('_Loop', 'loop'), a('L_ive', 'live'), '-',
    a('_Record', 'record'), a('Cap_ture', 'capture'), a('Record _knob moves', 'knobMoves'),
    s('M_etronome', [a('_Click on every beat', 'metronome'), a('Co_unt-in', 'countIn'), '-',
      a('Click level -24 dB', 'click24'), a('Click level -18 dB', 'click18'), a('Click level -12 dB', 'click12'), a('Click level -6 dB', 'click6')]), '-',
    a('_MIDI in', 'midiIn'), a('Play notes _with the computer keyboard', 'typingKeys'), a('_All notes off', 'allNotesOff'),
  ] },
  { id: 'build', label: '_Build', rows: [
    a('_Build and play', 'buildAndPlay'), c('B_uild', 'build'), '-', a('Bake _clock values of this song…', 'bakeClock'),
    a('Clear the _takes of this song…', 'clearTakes'),
  ] },
  { id: 'project', label: '_Project', rows: [
    c('Project se_ttings…', 'project-settings'), a('Project _storage…', 'storage'), a('_Backups…', 'backups'), '-',
    a('New _folder…', 'newFolder'), '-',
    s('Source _control', [
      a('Check_point…', 'checkpoint'), a('_Look at an older checkpoint…', 'lookOlder'), a('E_xit preview', 'exitPreview'), '-',
      a('_Source Control panel', 'panelSourceControl'), a('_Branches', 'branches'), a('_History graph', 'historyGraph'),
      a('_Compare two checkpoints', 'compare'), '-',
      a('_New branch from here…', 'newBranch'), a('_Tag this checkpoint…', 'tagState'), a('Make a branch the _main branch…', 'promote'),
      a('Clean _up unreachable checkpoints…', 'cleanHistory'),
    ]),
  ] },
  { id: 'tools', label: '_Tools', rows: [
    a('_Hum to notes…', 'hum'), a('_Separate audio and transcribe…', 'transcribe'), '-',
    a('Sound _check…', 'soundCheck'), a('_Analyse the master…', 'analyse'), '-',
    a('_Get sound packs…', 'soundPacks'), a('Choose a sam_ple…', 'chooseSample'), a('_Linked folders and bundles…', 'libraries'),
  ] },
  { id: 'options', label: '_Options', rows: [
    a('_Settings…', 'settings'), c('_Keyboard shortcuts…', 'help.keys'), '-',
    s('_Workflow', [a('_AMPLE', 'workflowAmple'), a('_Nectar', 'workflowNectar')]),
    d('_Theme', 'themes'), '-',
    a('_MIDI devices', 'midiDevices'), a('_Audio setup…', 'audioSetup'),
  ] },
  { id: 'assistance', label: 'A_ssistance', rows: [
    a('_Assistant', 'panelAssistant'),
    s('_Koda', [a('_Show Koda', 'kodaShow'), a('_Ask Koda…', 'kodaAsk'), '-', a('_Mute', 'kodaMute'), a('To the _edge', 'kodaEdge'),
      a('Back to the _corner', 'kodaCorner'), '-', a('S_ign in…', 'kodaSignIn')]),
    a('Assistant per_missions…', 'assistantPermissions'), a('Show the _tips again', 'showTips'), '-',
    s('_Help', help), '-',
    a('_Doctor…', 'doctor'), a('_Report a problem', 'reportProblem'), '-',
    a('A_bout', 'about'),
  ] },
  // Serendipity has Help inside Assistance; the web also has it as a menu of its own, where a person looks for it in a browser
  { id: 'help', label: '_Help', rows: [...help, '-', a('_Doctor…', 'doctor'), a('_Report a problem', 'reportProblem'), '-', a('A_bout AMPLE', 'about')] },
]);

/** The entries of MainWindow.xaml that are not in the web menu, each with the reason. A path is "Menu > Submenu > Entry" without access marks and dots. */
export const NOT_IN_BROWSER = Object.freeze({
  'File > Connect to an AMPLE server': 'The page is the page of one server: another server is another address.',
  'File > Disconnect from the server': 'Closing the tab disconnects.',
  'File > Exit': 'Closing the tab of the browser does this.',
  'View > Panels > Debug': 'The debugger has no server API: it is part of the native engine host.',
  'Play > Play mode > Pulse': 'Pulse is the native engine of Serendipity; a browser cannot run it.',
  'Play > Monitor': 'A browser would feed the microphone back with a delay that is too long to monitor with.',
  'Play > Plugins on the keys': 'A browser cannot load VST plugins.',
  'Play > Plugins on the keys > Shared with the song': 'A browser cannot load VST plugins.',
  'Play > Plugins on the keys > Own copy': 'A browser cannot load VST plugins.',
  'Build > Debug': 'The debugger has no server API.',
  'Build > Debug > Debug build': 'The debugger has no server API.',
  'Build > Debug > Continue': 'The debugger has no server API.',
  'Build > Debug > Step over': 'The debugger has no server API.',
  'Build > Debug > Step into': 'The debugger has no server API.',
  'Build > Debug > Step out': 'The debugger has no server API.',
  'Build > Debug > Stop debugging': 'The debugger has no server API.',
  'Build > Debug > Toggle breakpoint': 'The debugger has no server API.',
  'Build > Debug > Breakpoint condition': 'The debugger has no server API.',
  'Build > Debug > Delete all breakpoints': 'The debugger has no server API.',
  'Build > Debug > Live rings': 'The cost per live block is measured by the native engine.',
  'Project > Open folder in File Explorer': 'A web page cannot open a folder of the computer.',
  'Project > Source control > Turn on source control': 'The server has no switch for it: the web always shows the history of the project.',
  'Project > Source control > Turn off source control': 'The server has no switch for it.',
  'Project > Source control > Merge a branch into the open one': 'The server has no route for a merge yet; Serendipity and `ample merge` do it.',
});

/** A label without its access mark. */
export const plain = (label) => label.replace(/_/, '');
/** The access letter of a label and its place, or null. */
export function access(label) {
  const at = label.indexOf('_');
  return at < 0 || at + 1 >= label.length ? null : { at, letter: label[at + 1].toLowerCase() };
}
/** A path part: the name without access mark and dots at the end, so that "Save _as…" and "Save as..." are the same entry. */
export const pathName = (label) => plain(label).replace(/(…|\.\.\.)$/, '').trim();
