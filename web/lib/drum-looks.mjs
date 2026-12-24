// How a drum looks, the same on the pads of a device, in the tab Pads and on a display (M25): one colour for each kind of voice, two letters for a small cell and a short name.
// The twin of DrumLook (src/Ample.Serendipity/MidiLive/DrumLook.cs); both are held to spec-tests/twins/launchkey.json.

// the palette numbers of a Launchkey while the pad is hit and at rest (p15), and the colour on a screen
const KINDS = {
  kick: [5, 7, '#e8505b'], snare: [13, 15, '#e8d44d'], tom: [9, 11, '#f0923b'],
  hat: [37, 39, '#37c8e0'], cymbal: [49, 51, '#a069e0'], other: [3, 1, '#9d9d9d'],
};
// the drums of General MIDI from note 35
const DRUMS = [
  ['K2', 'kick', 'Kick 2'], ['BD', 'kick', 'Kick'], ['RS', 'snare', 'Side stick'], ['SD', 'snare', 'Snare'],
  ['CP', 'snare', 'Clap'], ['S2', 'snare', 'Snare 2'], ['F1', 'tom', 'Floor tom'], ['CH', 'hat', 'Closed hat'],
  ['F2', 'tom', 'Floor tom 2'], ['PH', 'hat', 'Pedal hat'], ['LT', 'tom', 'Low tom'], ['OH', 'hat', 'Open hat'],
  ['MT', 'tom', 'Mid tom'], ['M2', 'tom', 'Mid tom 2'], ['CC', 'cymbal', 'Crash'], ['HT', 'tom', 'High tom'],
  ['RC', 'cymbal', 'Ride'], ['CN', 'cymbal', 'China'], ['RB', 'cymbal', 'Ride bell'], ['TB', 'other', 'Tambourine'],
  ['SP', 'cymbal', 'Splash'], ['CB', 'other', 'Cowbell'], ['C2', 'cymbal', 'Crash 2'], ['VS', 'other', 'Vibraslap'],
  ['R2', 'cymbal', 'Ride 2'], ['HB', 'other', 'High bongo'], ['LB', 'other', 'Low bongo'], ['MC', 'other', 'Muted conga'],
  ['OC', 'other', 'Open conga'], ['LC', 'other', 'Low conga'], ['T1', 'other', 'High timbale'], ['T2', 'other', 'Low timbale'],
  ['A1', 'other', 'High agogo'], ['A2', 'other', 'Low agogo'], ['CA', 'other', 'Cabasa'], ['MA', 'other', 'Maracas'],
  ['W1', 'other', 'Short whistle'], ['W2', 'other', 'Long whistle'], ['G1', 'other', 'Short guiro'], ['G2', 'other', 'Long guiro'],
  ['CL', 'other', 'Claves'], ['B1', 'other', 'High wood block'], ['B2', 'other', 'Low wood block'], ['Q1', 'other', 'Muted cuica'],
  ['Q2', 'other', 'Open cuica'], ['T3', 'other', 'Muted triangle'], ['T4', 'other', 'Open triangle'],
];
const look = ([cell, kind, name]) => { const [lit, dim, colour] = KINDS[kind]; return { cell, name, colour, lit, dim }; };
const ALL = DRUMS.map(look), OTHER = look(['--', 'other', 'Pad']);
/** The look of the drum that sounds: { cell, name, colour, lit, dim }; of the drum a pad was given, not of the note the pad sends. */
export const drumLook = (drum) => ALL[drum - 35] ?? OTHER;
