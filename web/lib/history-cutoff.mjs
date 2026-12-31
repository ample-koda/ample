// A merge or a promote that an earlier run of the program stopped in the middle of: what the person is told. Pure, no DOM. @ample:history
// The same sentence as CutOffChange.Said in src/Ample.Storage/History/HistoryCutOff.cs.

/** The sentences for one change that was cut off; `on` is the day and time as the program shows them, or empty. */
export function cutOffSentence(cut, on = '') {
  const which = cut.from && cut.to ? `The ${cut.kind} of ${cut.from} into ${cut.to}` : `A ${cut.kind}`;
  return `${which}${on ? ` on ${on}` : ''} was cut off. No checkpoint was made. The folder may hold a part of it.`;
}

/** Another window or program dealt with it already: that is not an error to show. */
export const cutOffAlreadySeen = (error) => error?.code === 'AMP5231';

/** The ones that were not said yet in this window; `said` is the set of record numbers that were, and it grows. */
export function cutOffToSay(list, said) {
  const fresh = (list || []).filter((cut) => !said.has(cut.seq));
  fresh.forEach((cut) => said.add(cut.seq));
  return fresh;
}
