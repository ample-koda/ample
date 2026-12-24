import * as presence from '../../koda-presence.mjs';
import { nearestOnRect, newStrand, stepStrand } from '../../koda-strand.mjs';
import { TAILS, createTail, stepTail } from '../../koda-tail.mjs';
import { createVibe, stepVibe, vibePose } from '../../koda-vibe.mjs';

const actions = { hide: presence.hide, hid: presence.hidden, show: presence.show, appeared: presence.appeared, ready: presence.ready, mute: presence.mute, unmute: presence.unmute };

export default {
  presence: ({ hidden, muted, steps }) => {
    let s = presence.initial({ hidden, muted });
    return steps.map((step) => { s = actions[step](s); return { place: s.presence, muted: s.muted, pending: s.pending, bubble: presence.mayOpenBubble(s), edge: presence.toSaved(s).hidden }; });
  },
  strand: ({ from, to, steps }) => {
    let s = newStrand(from, to);
    return steps.map(({ a, b, dt, slack }) => { s = stepStrand(s, a, b, dt, slack); return { x: s.x, y: s.y }; });
  },
  nearestOnRect: ({ rect, point }) => { const { x, y } = nearestOnRect(rect, point); return { x, y }; },
  tailShapes: () => TAILS,
  // the outline after every step, as the path that is drawn
  tail: ({ x, y, steps }) => {
    const tail = createTail(x, y);
    return steps.map(({ shape, ...step }) => stepTail(tail, { ...step, cfg: TAILS[shape] }));
  },
  // the state after every run of [level, milliseconds per frame, frames]
  vibe: ({ runs, soft }) => {
    const s = createVibe();
    return runs.map(([level, dt, frames]) => {
      for (let i = 0; i < frames; i++) stepVibe(s, level, dt);
      return { active: s.active, amp: s.amp, pulse: s.pulse, lean: s.lean, period: s.period, pose: vibePose(s, soft ? 'soft' : 'full') };
    });
  },
};
