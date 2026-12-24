// MIDI Learn as one state machine (M25, contract part 9): waiting for a control, hearing it, a control that is in use, assigned with an undo, cancelled. It draws nothing and saves nothing: it
// says what to show and what to write. The twin of LearnFlow (src/Ample.Serendipity/MidiLive/LearnFlow.cs); both are held to spec-tests/twins/midi-learn-flow.json.
import { createEncodingGuess } from './midi-learn-model.mjs';

/** How long the kind of a knob is worked out at the most, how long a mapping can be undone, how long "Cancelled" stays, and the rest after which the same control means "replace" (ms). */
export const HEAR_MS = 600, UNDO_MS = 8000, CANCELLED_MS = 2000, AGAIN_MS = 500;
const VERBS = { knob: 'turns', switch: 'switches', action: 'does' };
/** An action and a knob of whatever block is chosen are the person's own; a parameter of a block belongs to the project. */
export const scopeOf = (target) => (target.shape === 'action' || target.key.startsWith('chosen:') ? 'global' : 'project');
const isNote = (key) => key.startsWith('n:');

/**
 * now(): milliseconds. holds(scope, control key): the target { key, name, shape } a control has there, or null.
 * A target is { key, name, shape: 'knob' | 'switch' | 'action' }, a control { key ('1:21' or 'n:1:40'), name ('Knob 1'), label ('Knob 1 (CC 21), Launchkey Mini') }.
 * Every call returns what has to be saved: [] or one of
 * { do: 'write', scope, control, target, encoding (a knob) or press (a switch or an action) }, { do: 'restore', scope, control, target }, { do: 'remove', scope, control }.
 */
export function createLearnFlow({ now, holds }) {
  let phase = 'idle', target = null, control = null, held = null, since = 0, lastAt = 0, guess = null, encoding = null;
  const go = (to) => { phase = to; since = now(); };
  const scope = () => scopeOf(target);
  function assign() {
    held = holds(scope(), control.key) ?? null;
    go('assigned');
    return [{ do: 'write', scope: scope(), control: control.key, target, ...(target.shape === 'knob' ? { encoding: encoding ?? 'absolute' } : { press: 'toggle' }) }];
  }
  function tick() {
    const age = now() - since;
    if (phase === 'heard' && age >= HEAR_MS) return assign();
    if ((phase === 'assigned' && age >= UNDO_MS) || (phase === 'cancelled' && age >= CANCELLED_MS)) go('idle');
    return [];
  }
  return {
    get phase() { return phase; },
    get target() { return target; },
    get control() { return control; },
    /** What the control does now that is in the way. */
    get held() { return held; },
    get text() {
      if (phase === 'waiting') return `Turn a knob or press a button for ${target.name}. Esc cancels.`;
      if (phase === 'heard') return control.label;
      if (phase === 'conflict') return `${control.name} already ${VERBS[held.shape]} ${held.name}.`;
      if (phase === 'assigned') return `${control.name} ${VERBS[target.shape]} ${target.name}.`;
      return phase === 'cancelled' ? 'Cancelled.' : '';
    },
    /** MIDI Learn on a target; a target that waited is left. */
    learn(wanted) { target = wanted; control = null; held = null; go('waiting'); return []; },
    /** A control sent a value, 0 to 127. */
    hear(from, value) {
      const before = tick(), at = now();
      if (phase === 'waiting') {
        if (value === 0 && (target.shape !== 'knob' || isNote(from.key))) return before;   // a button or a pad that is let go is no press
        control = from; lastAt = at; guess = createEncodingGuess(); encoding = target.shape === 'knob' ? guess.see(value) : null;
        const has = holds(scope(), from.key);
        if (has && has.key !== target.key) { held = has; go('conflict'); return before; }
        if (target.shape !== 'knob') return assign();
        go('heard');
        return before;
      }
      if ((phase !== 'heard' && phase !== 'conflict') || from.key !== control.key) return before;
      const again = at - lastAt >= AGAIN_MS && (value > 0 || (target.shape === 'knob' && !isNote(from.key)));
      lastAt = at;
      if (phase === 'conflict' && again) return assign();   // touched again after a rest: yes
      if (target.shape === 'knob') encoding = guess.see(value);
      return phase === 'heard' && encoding !== null ? assign() : before;
    },
    /** Yes: the control lets go of what it did. */
    replace() { return phase === 'conflict' ? assign() : []; },
    cancel() { if (['waiting', 'heard', 'conflict'].includes(phase)) go('cancelled'); return []; },
    /** Puts back what the control did before the last mapping. */
    undo() {
      if (phase !== 'assigned') return [];
      go('idle');
      return [held ? { do: 'restore', scope: scope(), control: control.key, target: held } : { do: 'remove', scope: scope(), control: control.key }];
    },
    /** Moves the time on: call it now and then while the phase is not idle. */
    tick,
  };
}
