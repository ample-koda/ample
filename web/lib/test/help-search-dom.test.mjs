import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';

// The help search builds its results from text nodes: a search for markup, or an index text with markup, never becomes an element.
const source = fs.readFileSync(new URL('../../../src/Ample.Docs/Assets/help.js', import.meta.url), 'utf8');

function element(tag) {
  const e = { tag, children: [], hidden: false, className: '', href: '', handlers: {}, _text: '' };
  e.append = (...nodes) => { e.children.push(...nodes); };
  e.replaceChildren = () => { e.children = []; };
  e.addEventListener = (name, fn) => { e.handlers[name] = fn; };
  Object.defineProperty(e, 'textContent', { get: () => e._text, set: (v) => { e._text = v; } });
  return e;
}

function run(indexEntries, query) {
  const q = element('input'), results = element('div');
  q.value = query;
  const doc = {
    getElementById: (id) => (id === 'search-index' ? { textContent: JSON.stringify(indexEntries) } : id === 'q' ? q : results),
    querySelectorAll: () => [],
    createElement: element,
    createTextNode: (text) => ({ tag: '#text', _text: text }),
    addEventListener: () => {},
    activeElement: null,
  };
  vm.runInNewContext(source, { document: doc, window: { addEventListener() {} }, location: { hash: '' } });
  q.handlers.input();
  return results;
}

const flat = (node) => [node, ...(node.children ?? []).flatMap(flat)];

test('a search for markup finds the text and builds no element from it', () => {
  const results = run([{ id: 'a1', title: 'Tip <img src=x onerror=alert(1)>', section: 'S <b>', text: 'before <script>alert(1)</script> after' }], 'script');
  const tags = flat(results).map((n) => n.tag);
  assert.ok(!tags.includes('img') && !tags.includes('script') && !tags.includes('b'));
  assert.ok(tags.includes('mark'));
  assert.equal(results.children[0].textContent, '1 result');
  assert.equal(flat(results).find((n) => n.tag === 'mark').textContent, 'script');
});
