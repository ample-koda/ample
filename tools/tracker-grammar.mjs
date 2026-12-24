// The TextMate rules of a module text, for the VS Code extension: the grammar of .ampletracker files and the same rules inside source { } of a song.
// tools/gen-highlighting.mjs writes the files. The words come from the tracker itself (web/lib/tracker/text/text-words.mjs); nothing is typed by hand.
import { TextWords } from '../web/lib/tracker/text/text-words.mjs';

const lists = ['Formats', 'Pitches', 'Tempos', 'Mixes', 'Resamplings', 'Ramps', 'NewNotes', 'Checks', 'Actions', 'Velocities', 'PluginVolumes', 'Waves',
  'Storages', 'Places', 'Tunings', 'Globals', 'Routings', 'Flags'];
// the longest word first: tempo-mode before tempo
const alt = (words) => [...new Set(words)].sort((a, b) => b.length - a.length || (a < b ? -1 : a > b ? 1 : 0)).join('|');
const statements = alt([...TextWords.Statements, ...TextWords.SongKeys]);
const options = alt([...TextWords.All.map((w) => w.name), ...lists.flatMap((list) => TextWords[list])]);

const note = '[A-Ga-g][-#][0-9]|={3}|\\^{3}|~{3}|\\.{3}|PCs?';
const word = '[^\\s|{}#][^\\s|{}]*';
const scope = (name) => `${name}.ampletracker`;
const brace = (name) => ({ name: scope(`punctuation.definition.block.${name}`) });

/** The rules by name; every name starts with tracker so they can stand in the repository of the song grammar. */
export const trackerRules = {
  tracker: {
    patterns: [
      { include: '#trackerComment' }, { include: '#trackerLine' }, { include: '#trackerPattern' }, { include: '#trackerData' },
      { include: '#trackerProfile' }, { include: '#trackerHexLine' },
      { include: '#trackerStatement' }, { include: '#trackerBraces' }, { include: '#trackerWords' },
    ],
  },
  trackerComment: { name: scope('comment.line.number-sign'), match: '#(?![0-9A-Fa-f]{6}(?:\\s|$)).*$' },
  trackerLine: { name: scope('string.unquoted.line'), match: '^\\s*\\|.*$' },
  trackerStatement: { match: `^\\s*(${statements})(?![\\w-])`, captures: { 1: { name: scope('keyword.control.statement') } } },
  // profile impulse-tracker-2.14: a word that begins with a letter is the name of a program, also with a number in it
  trackerProfile: {
    begin: '^\\s*(profile)(?![\\w-])',
    beginCaptures: { 1: { name: scope('keyword.control.statement') } },
    end: '$',
    patterns: [
      { include: '#trackerComment' }, { name: scope('string.quoted.double'), match: '"(?:[^"\\\\]|\\\\.)*"' },
      { name: scope('entity.other.attribute-name.option'), match: '(?<![^\\s{}|="])[+-]?[A-Za-z][^\\s{}|="]*' },
      { name: scope('constant.numeric'), match: '(?<![^\\s{}|="])[^\\s{}|="A-Za-z#][^\\s{}|="]*' },
    ],
  },
  // the bytes of a hash or of an origin are hex words
  trackerHexLine: {
    begin: '^\\s*(sample|plugin|macros|origin)(?![\\w-])',
    beginCaptures: { 1: { name: scope('keyword.control.statement') } },
    end: '$',
    patterns: [{ include: '#trackerPluginData' }, { include: '#trackerBraces' }, { include: '#trackerComment' }, { include: '#trackerWords' }, { include: '#trackerHex' }],
  },
  trackerHex: { name: scope('constant.numeric'), match: '(?<![^\\s{}|="])[0-9A-Fa-f]+(?![^\\s{}|="])' },
  trackerWords: {
    patterns: [
      { name: scope('string.quoted.double'), match: '"(?:[^"\\\\]|\\\\.)*"' },
      { name: scope('constant.numeric.color'), match: '#[0-9A-Fa-f]{6}(?=\\s|$)' },
      { name: scope('entity.other.attribute-name.option'), match: `(?<![\\w-])(?:no-)?(?:${options})(?![\\w-])` },
      { name: scope('entity.name.type.note'), match: '(?<![\\w-])[A-Ga-g][-#][0-9](?:\\.\\.[^\\s{}|="]*)?(?![\\w-])' },
      { name: scope('punctuation.separator.value'), match: '=' },
      { name: scope('constant.numeric'), match: '(?<![\\w-])[+-]?[0-9][\\w.,:/+-]*' },
    ],
  },
  trackerBraces: {
    begin: '\\{',
    beginCaptures: { 0: brace('begin') },
    end: '\\}',
    endCaptures: { 0: brace('end') },
    patterns: [{ include: '#trackerComment' }, { include: '#trackerLine' }, { include: '#trackerPluginData' }, { include: '#trackerBraces' }, { include: '#trackerWords' }],
  },
  trackerPluginData: {
    begin: '(?<![\\w-])(data)\\s*(\\{)',
    beginCaptures: { 1: { name: scope('entity.other.attribute-name.option') }, 2: brace('begin') },
    end: '\\}',
    endCaptures: { 0: brace('end') },
    contentName: scope('string.unquoted.data'),
  },
  trackerData: {
    begin: '^\\s*(chunk|midi-map)\\b([^{]*)(\\{)',
    beginCaptures: { 1: { name: scope('keyword.control.statement') }, 2: { patterns: [{ include: '#trackerWords' }] }, 3: brace('begin') },
    end: '\\}',
    endCaptures: { 0: brace('end') },
    contentName: scope('string.unquoted.data'),
  },
  trackerPattern: {
    begin: '^\\s*(pattern)\\b((?:[^{"]|"(?:[^"\\\\]|\\\\.)*")*)(\\{)',
    beginCaptures: { 1: { name: scope('keyword.control.statement') }, 2: { patterns: [{ include: '#trackerWords' }] }, 3: brace('begin') },
    end: '\\}',
    endCaptures: { 0: brace('end') },
    patterns: [
      { match: '^\\s*([0-9]+)(?:\\s+(\\*))?(?=\\s|$)', captures: { 1: { name: scope('constant.numeric.row') }, 2: { name: scope('punctuation.separator.same') } } },
      {
        match: `(?<=[\\s|])([0-9]+)\\s+(${note})(?:[ \\t]+(${word}))?(?:[ \\t]+(${word}))?(?:[ \\t]+(#[0-9A-Fa-f]{2}(?=[\\s|]|$)|${word}))?`,
        captures: {
          1: { name: scope('constant.numeric.channel') },
          2: { name: scope('entity.name.type.note') },
          3: { name: scope('variable.other.instrument') },
          4: { name: scope('constant.language.volume') },
          5: { name: scope('entity.name.function.effect') },
        },
      },
      { name: scope('punctuation.separator.cell'), match: '\\|' },
      { include: '#trackerComment' },
    ],
  },
};

/** The body of a tracker block's source { } in a song. */
export const trackerSource = {
  name: 'meta.embedded.block.ampletracker',
  begin: '^\\s*(source)\\s*(\\{)\\s*$',
  beginCaptures: { 1: { name: 'variable.other.property.parameter.amplet' }, 2: { name: 'punctuation.separator.amplet' } },
  end: '^\\s*(\\})',
  endCaptures: { 1: { name: 'punctuation.separator.amplet' } },
  patterns: [{ include: '#tracker' }],
};

/** The grammar of a module file. */
export const trackerGrammar = (comment) => ({
  $schema: 'https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json',
  name: 'AMPLE tracker',
  scopeName: 'source.ampletracker',
  comment,
  fileTypes: ['ampletracker'],
  patterns: [{ include: '#tracker' }],
  repository: trackerRules,
});
