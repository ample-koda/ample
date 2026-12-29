import { answerParts, barSubject, describe, fileSubject, groupSubject, multiSubject, partSubject, portSubject, songSubject, arrangementSubject, codeSubject, subjectName } from '../../koda-context.mjs';

// an item of a case as the page hands it to Koda; the names of its fields are those of koda-context.mjs
const make = {
  bar: barSubject, group: groupSubject, part: partSubject, port: portSubject, song: songSubject, arrangement: arrangementSubject,
  file: (item) => fileSubject(item.path, item.folder),
  code: (item) => codeSubject(item.all, item.from, item.to),
};
const seen = (items) => { const made = items.map((item) => make[item.kind]?.(item) ?? { ...item }); return made.length === 1 ? made[0] : multiSubject(made); };

export default {
  name: ({ items }) => subjectName(seen(items)),
  says: ({ items }) => describe(seen(items)).join('\n'),
  answer: ({ text }) => answerParts(text),
};
