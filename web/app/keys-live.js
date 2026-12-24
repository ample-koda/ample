// What plays and records live, handed over to the transport bar and the keys of the page (live-adapter.js): the take of the keyboard, the metronome, the count-in and MIDI Learn. There is one
// of each. @ample:live-adapter
import { liveChanged, provideLive } from './live-adapter.js';
import { activeReceiver, onReceivers } from './keys-router.js';
import { recorder, takes, takeSettings } from './keys-takes.js';
import { clickOn, onClick, setClick, silenceClickWhile } from './song-click.js';
import { keysDockOpen, onCountIn, setCountInBars } from './keys-dock.js';
import { learnTarget } from './midi-learn.js';
import { toast } from './ui.js';

const jam = () => { const receiver = activeReceiver(); return receiver?.record ? receiver : null; };
let bars = 1;   // how many bars the count-in had when it was switched off

export function initKeysLive() {
  provideLive({
    record: {
      // the Jam that is open records into its own clip; else the keyboard opens and waits for the first note
      toggle: async () => { if (jam() && !recorder.active) { jam().record(); setTimeout(liveChanged, 60); } else (await import('./keys-dock.js')).toggleRecord(); },
      state: () => (recorder.active ? (recorder.countLeft || recorder.waiting || recorder.waitsForSong ? 'armed' : 'recording') : activeReceiver()?.recording?.() ? 'recording' : 'off'),
    },
    // a button of a device switches what the open keyboard shows: nobody used the switch yet, then a take clicks and the song does not (song-click.js)
    metronome: { on: clickOn, toggle: (device) => { setClick(!(device && keysDockOpen() ? takeSettings.click : clickOn())); toast(`Metronome: ${clickOn() ? 'on' : 'off'}.`); } },
    countIn: {
      on: () => takeSettings.countIn > 0,
      toggle() {
        if (takeSettings.countIn) bars = takeSettings.countIn;
        setCountInBars(takeSettings.countIn ? 0 : bars);
        toast(takeSettings.countIn ? `Count-in on: ${takeSettings.countIn === 1 ? 'one bar' : `${takeSettings.countIn} bars`} before a recording.` : 'Count-in off.');
      },
    },
    learn: { start: learnTarget },
  });
  silenceClickWhile(() => recorder.active);
  takes.onChange(liveChanged); onReceivers(liveChanged); onClick(liveChanged); onCountIn(liveChanged);
}
