// Checks Web/language.js, the stand-ins for parts of the language. Usage: node language-test.js
const fs = require('fs'), path = require('path');
global.window = { __lo: {}, RegExp };
eval(fs.readFileSync(path.join(__dirname, '../../Web/language.js'), 'utf8'));
const lo = window.__lo;
let failed = 0, passed = 0;
const is = (name, got, want) => { if (JSON.stringify(got) === JSON.stringify(want)) passed++; else { failed++; console.log(`FAIL ${name}\n     expected ${JSON.stringify(want)}\n     actual   ${JSON.stringify(got)}`); } };

const win = { Reflect: Object.assign({}, ...Object.getOwnPropertyNames(Reflect).map(n => ({ [n]: Reflect[n] }))) };
lo.proxy(win);
const seen = [];
const raw = { a: 1, get double() { return this.a * 2; }, set twice(v) { this.a = v * 2; } };
const p = new win.Proxy(raw, { get(t, k, r) { seen.push(k); return Reflect.get(t, k, r); }, set(t, k, v, r) { seen.push('=' + String(k)); return win.Reflect.set(t, k, v, r); } });
is('get', [p.a, p.double, seen], [1, 2, ['a', 'double', 'a']]);
seen.length = 0; p.a = 5; p.twice = 4;
is('set', [raw.a, seen], [8, ['=a', '=twice', '=a']]);
is('keys', Object.keys(p), ['a', 'double', 'twice']);
const f = new win.Proxy(function (x) { return x; }, { apply: (t, self, args) => t(...args) + 1, construct: (t, args) => ({ made: args[0] }) });
is('function', [f(1), new f(3).made], [2, 3]);
class C { constructor() { this.n = 1; } inc() { return ++this.n; } }
const c = new C(), pc = new win.Proxy(c, {});
is('class', [pc.inc(), c.n, pc instanceof C], [2, 2, true]);
const made = new win.Proxy({}, { ownKeys: () => ['x', 'y'], get: (t, k) => k + '!' });
is('made up', [made.x, Object.keys(made)], ['x!', ['x', 'y']]);
const m = new win.Proxy(new Map([['x', 1]]), { get: (t, k) => k === 'size' ? t.size : t[k].bind(t) });
is('map', [m.get('x'), m.size], [1, 1]);

const items = [1, { b: 2 }], sets = [];
const lp = new win.Proxy(items, { get(t, k, r) { return Reflect.get(t, k); }, set(t, k, v) { sets.push(String(k)); t[k] = v; return true; } });
lp.push(4); lp[0] = 7; lp[lp.length] = 9;
is('list', [Array.isArray(lp), lp.shift(), lp, items, sets], [true, 7, [{ b: 2 }, 4, 9], [{ b: 2 }, 4, 9], ['2', '0', '3', '0', '1', '2', 'length']]);
is('list methods', [lp.map(x => x), lp.concat([1]).length, lp.splice(0, 1), items, lp.reverse() === lp, lp], [[{ b: 2 }, 4, 9], 4, [{ b: 2 }], [9, 4], true, [9, 4]]);
is('delete', [lo.del(p, 'a'), Object.keys(raw), lo.del({ x: 1 }, 'x')], [true, ['double', 'twice'], true]);
const joined = new win.Proxy({ objects: [{ a: 1 }, { b: 2 }] }, { ownKeys: () => ['a', 'b'], get: ({ objects }, n) => (objects.find(o => n in o) || {})[n] });
is('joined', [joined.a, joined.b], [1, 2]);
const old = (s, flags) => { const Real = RegExp; let made; const Make = function (src, fl) { if (/[uv]/.test(fl)) throw new SyntaxError(); return new Real(src, fl); }; const w = { __lo: {}, RegExp: Make }; new Function('window', fs.readFileSync(path.join(__dirname, '../../Web/language.js'), 'utf8'))(w); return w.__lo.rx(s, flags); };
is('letters', 'Größe, 12'.match(old('\\p{L}+', 'u'))[0], 'Größe');
is('letters in class', 'x-ä1!'.match(old('[\\p{L}\\p{N}-]+', 'u'))[0], 'x-ä1');
is('not letters', 'ä12b'.match(old('\\P{L}+', 'u'))[0], '12');
is('not letters in class', 'ä12b'.match(old('[\\P{L}]+', 'u'))[0], '12');
is('named group', old('(?<y>\\d+)-(?<m>\\d+)', 'u').exec('2026-12').groups.m, '12');
is('code point', old('\\u{1F600}+', 'u').test('😀😀'), true);
is('escaped bracket', old('\\[\\p{Lu}\\]', 'u').test('[Ä]'), true);

is('wide class', 'a😎b1'.replace(old('[\\u{1F600}-\\u{1F64F}\\d]', 'gu'), '_'), 'a_b_');
is('wide class as text', 'a😎b🚀'.replace(old('[😀-🙏🚀]', 'gu'), '_'), 'a_b_');
is('wide class with units', 'x😎'.replace(old('[\\ud83d\\ude00-\\ud83e\\udfff]', 'gu'), '_'), 'x_');
is('not in wide class', 'a😎b🚀'.replace(old('[^😀-🙏\\p{L}]', 'gu'), '_'), 'a😎b_');
is('is', lo.soften(':is(h1, h2) a'), 'h1 a,h2 a');
is('is with class', lo.soften('.x:is(b, .c)'), 'b.x,.x.c');
is('is other tag', lo.soften('a:is(a, button).y'), 'a.y');
is('nested', lo.soften('p :where(a:is(.b, .c), i)'), 'p a.b,p a.c,p i');
is('not list', lo.soften('a:not(.b, [c="d,e"])'), 'a:not(.b):not([c="d,e"])');
is('focus', lo.soften('a:focus-visible, b'), 'a:focus, b');
is('has', lo.soften('a:has(b)'), 'lo-nothing');
console.log(`language: ${passed} passed, ${failed} failed`);
process.exit(failed ? 1 : 0);
