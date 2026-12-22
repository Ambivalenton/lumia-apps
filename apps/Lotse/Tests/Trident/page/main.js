import Greeter, { name } from 'pkg';
import { add, count } from 'dir/add.js';

const results = window.results = [];
const test = async (title, fn) => {
  let outcome;
  try { const v = await fn(); outcome = v === true ? 'ok' : 'got ' + JSON.stringify(v); } catch (e) { outcome = 'threw ' + (e && e.message); }
  results.push(`${title} => ${outcome}`);
};
const base = location.origin + '/test/';

window.styleCheck = id => {
  const css = el => getComputedStyle(document.getElementById(el));
  if (id === 'gridTwo') { const [a, b] = document.querySelectorAll('#grid i'); return a.offsetTop === b.offsetTop && b.offsetLeft > a.offsetLeft + 100 ? 'ok' : [a.offsetTop, b.offsetTop, a.offsetLeft, b.offsetLeft].join(); }
  const want = { varColor: 'rgb(255, 0, 0)', variant: 'rgba(255, 0, 0, 1)', nested: 'rgb(0, 128, 0)' }[id], got = css(id).color;
  return got === want || got === want.replace(', 1)', ')').replace('rgba', 'rgb') ? 'ok' : got;
};

(async () => {
  await test('module import', () => new Greeter().hello() + name === 'Hallo Weltpkg');
  await test('live binding', () => { const before = count; add(1, 1); return count === before + 1; });
  await test('dynamic import', async () => (await import('dir/lazy.js')).lazy);
  await test('inline script', () => window.earlyTitle === 'Prüfseite');
  await test('location', () => location.pathname === '/test/index.html' && window.location.search === '?q=1' && document.location.hash === '#frag' && document.URL === location.href);
  await test('tree walker', () => { const w = document.createTreeWalker(document.body, 1, { acceptNode: n => n.id === 'link' ? 1 : 3 }); return w.nextNode().id === 'link' && !!document.createTreeWalker(document.body).nextNode(); });
  await test('wide class', () => 'a😎b'.replace(/[😀-🙏]/gu, '_') === 'a_b');
  await test('function from text', () => new Function('a', 'return (b => a + b)(1)')(2) === 3);
  await test('async function from text', async () => (await new (Object.getPrototypeOf(async function () { }).constructor)('o', 'with (o) { return await x }')({ x: Promise.resolve(4) })) === 4);
  await test('list behind Proxy', () => { const raw = [1], log = [], p = new Proxy(raw, { set(t, k, v) { log.push(k); t[k] = v; return true; } }); p.push(2); return raw.length === 2 && p.length === 2 && log[0] === '1' && Array.isArray(p); });
  await test('own names of functions', () => Object.getOwnPropertyNames(Symbol).map(n => Symbol[n]).length > 3);
  await test('URL', () => new URL('../x?a=1&b=ä', location.href).searchParams.get('b') === 'ä');
  await test('fetch text', async () => (await (await fetch('sub/add.js')).text()).includes('count++'));
  await test('fetch POST JSON', async () => { const r = await fetch('echo', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ ä: 1 }) }); const j = await r.json(); return r.ok && j.method === 'POST' && j.type === 'application/json' && j.body === '{"ä":1}'; });
  await test('fetch big body', async () => (await (await fetch('echo', { method: 'POST', body: 'x'.repeat(30000) })).json()).length === 30000);
  await test('fetch binary', async () => new Uint8Array(await (await fetch('dot.png')).arrayBuffer())[1] === 80);
  await test('fetch 404', async () => (await fetch('nix')).status === 404);
  await test('fetch abort', async () => { const c = new AbortController(); const p = fetch('echo', { signal: c.signal }); c.abort(); try { await p; } catch (e) { return e.name === 'AbortError'; } });
  await test('FormData', async () => { const f = new FormData(); f.append('a', 'ü'); f.append('f', new Blob(['abc'], { type: 'text/plain' }), 'n.txt'); const j = await (await fetch('echo', { method: 'POST', body: f })).json(); return j.type.startsWith('multipart/form-data; boundary=') && j.body.includes('filename="n.txt"') && j.body.includes('abc') && j.body.includes('ü'); });
  await test('XMLHttpRequest', () => new Promise(ok => { const x = new XMLHttpRequest(); x.open('GET', 'echo'); x.responseType = 'json'; x.onload = () => ok(x.status === 200 && x.response.method === 'GET' && x.getResponseHeader('content-type').startsWith('application/json')); x.send(); }));
  await test('XMLHttpRequest sync', () => { const x = new XMLHttpRequest(); x.open('GET', 'sub/add.js', false); x.send(); return x.responseText.includes('add'); });
  await test('cookie', () => { document.cookie = 'fromscript=1; path=/; max-age=1000'; return document.cookie.includes('fromscript=1'); });
  await test('localStorage', () => { localStorage.setItem('k', 'v'); return localStorage.getItem('k') === 'v' && localStorage.length === 1; });
  await test('pushState', () => { history.pushState({ a: 1 }, '', '/test/other?z=1'); const ok = location.pathname === '/test/other' && history.state.a === 1; history.replaceState(null, '', base + 'index.html?q=1#frag'); return ok && location.search === '?q=1'; });
  await test('template', () => { const c = document.querySelector('#t').content.cloneNode(true); document.body.append(c); return document.querySelector('.fromTemplate').textContent === 'Vorlage'; });
  await test('template with rows', () => { const t = document.getElementById('rows'), html = t.innerHTML, row = t.content.firstElementChild; return !document.querySelector('.row') && row.nodeName === 'TR' && row.cells[0].textContent === 'a & b' && row.querySelector('template').content.firstChild.textContent === 'innen' && html.includes('<i>innen</i>') && t instanceof HTMLTemplateElement && !(row instanceof HTMLTemplateElement); });
  await test('symbols on the page', () => { const s = Symbol('s'), i = document.createElement('i'), e = new Event('x'); Element.prototype[s] = undefined; i[s] = 1; window[s] = 2; document[s] = 3; e[s] = 4; Text.prototype[s] = 5; const o = {}; o[s] = 6; return [i[s], window[s], document[s], e[s], document.createTextNode('')[s], o[s], document.body[s], Object.keys(o).length].join() === '1,2,3,4,5,6,,0'; });
  await test('typeof symbol', () => { const s = Symbol('q'), t = typeof s; return t === 'symbol' && typeof s !== 'object' && typeof {} === 'object' && typeof null === 'object'; });
  await test('font from WOFF2', async () => {
    const i = document.createElement('span'); i.textContent = 'iiiiiiii'; i.style.cssText = 'font:40px monospace;position:absolute'; document.body.append(i);
    const before = i.offsetWidth; i.style.fontFamily = 'Pruefschrift, monospace';
    for (let n = 0; n < 40 && i.offsetWidth === before; n++) await new Promise(r => setTimeout(r, 50));
    const now = i.offsetWidth; i.remove(); return now !== before || before + ' ' + now; });
  await test('boxes as wide as their words', async () => {
    const d = document.createElement('div'); d.style.cssText = 'display:flex;width:100px'; d.innerHTML = '<b>Donaudampfschiff</b><b>Kapitaen</b>'; document.body.append(d);
    await new Promise(r => setTimeout(r, 900)); const ok = d.lastChild.offsetLeft - d.firstChild.offsetLeft >= d.firstChild.scrollWidth - 1; d.remove(); return ok; });
  await test('CSS.supports', () => CSS.supports('color', 'var(--x)') && CSS.supports('(color: red) and (not (display: nonsense))') && !CSS.supports('display', 'nonsense'));
  await test('template innerHTML', () => { const t = document.createElement('template'); t.innerHTML = '<tr><td>1</td></tr>'; return t.content.firstChild.nodeName === 'TR' && t.innerHTML.includes('<td>'); });
  await test('custom element', () => { class M extends HTMLElement { connectedCallback() { this.textContent = 'lebt'; } } customElements.define('my-element', M); return document.getElementById('me').textContent === 'lebt'; });
  await test('custom element created', () => { const e = document.createElement('my-element'); document.body.append(e); return e.textContent === 'lebt'; });
  await test('details', () => { const p = document.getElementById('dp'); if (p.offsetHeight) return 'open at start'; document.querySelector('#d summary').click(); return p.offsetHeight > 0 && document.getElementById('d').hasAttribute('open'); });
  await test('image srcset', () => { const i = document.getElementById('pic'); return i.src === base + 'dot.png?w=700' || i.src; });
  await test('image by script', () => new Promise((ok, no) => { const i = new Image(); i.onload = () => ok(i.naturalWidth === 8); i.onerror = () => no(new Error('no image')); i.src = 'dot.png?2'; }));
  await test('image by innerHTML', () => new Promise(ok => { const d = document.createElement('div'); document.body.append(d); d.innerHTML = '<img src="dot.png?3">'; setTimeout(() => ok(d.firstChild.naturalWidth === 8), 900); }));
  await test('script by script', () => new Promise((ok, no) => { const s = document.createElement('script'); s.src = 'classic.js'; s.onload = () => ok(window.classic === 3 && window.classicScript === 'classic.js' && document.currentScript === null); s.onerror = no; document.head.append(s); }));
  await test('style by script', () => new Promise(ok => { const s = document.createElement('style'); s.textContent = '#link{color:var(--accent)}'; document.head.append(s); setTimeout(() => ok(getComputedStyle(document.getElementById('link')).color === 'rgb(255, 0, 0)'), 900); }));
  await test('once listener', () => { let n = 0; const b = document.createElement('b'); b.addEventListener('x', () => n++, { once: true }); b.dispatchEvent(new Event('x')); b.dispatchEvent(new CustomEvent('x')); return n === 1; });
  await test('observers', () => new Promise(ok => { new IntersectionObserver(e => ok(e[0].isIntersecting !== undefined)).observe(document.querySelector('h1')); }));
  await test('svg classList', () => { const g = document.getElementById('sg'); g.classList.add('b', 'c'); return g.getAttribute('class') === 'a b c'; });
  await test('closest and matches', () => document.querySelector('#nested').closest('#nestBox') !== null && document.querySelector('h1').matches(':is(h1, h2)'));
  await test('regex', () => /(?<y>\d+)-(?<m>\d+)/u.exec('2026-12').groups.m === '12' && /\p{L}+/u.test('äö'));
  await test('regex constructor', () => new RegExp('^\\p{L}+$', 'u').test('äö') && 'a1b2'.replace(new RegExp('(\\d)', 'g'), '<$1>') === 'a<1>b<2>' && 'a,b'.split(new RegExp(',')).length === 2 && /x/ instanceof RegExp);
  await test('Proxy', () => { const log = [], raw = { a: 1 }, p = new Proxy(raw, { get: (t, k, r) => { log.push(k); return Reflect.get(t, k, r); }, set: (t, k, v, r) => Reflect.set(t, k, v * 2, r) }); p.a = 4; return raw.a === 8 && p.a === 8 && log.join() === 'a'; });
  await test('iterators', () => { const [a, ...rest] = new Set([1, 2, 3]); return a === 1 && rest.length === 2 && Object.fromEntries(new Map([['x', 1]])).x === 1; });
  await test('time zones', () => {
    const at = (t, zone) => new Date(t).toLocaleString('en-US', { timeZone: zone });
    const parts = new Intl.DateTimeFormat('en-US', { timeZone: 'Europe/Berlin', hour12: false, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' }).formatToParts(new Date('2026-03-29T01:00:07Z'));
    const map = {}; parts.forEach(p => map[p.type] = p.value);
    const got = [at('2026-12-22T23:30:00Z', 'Europe/Berlin'), at('2026-07-01T12:00:00Z', 'America/New_York'), Date.parse(at('2026-10-25T01:00:00Z', 'Europe/Berlin')) === new Date(2026, 9, 25, 2).getTime(),
      [map.year, map.month, map.day, map.hour, map.minute, map.second].join(' '), new Date('2026-12-22T12:00:00Z').toLocaleDateString('de-DE', { timeZone: 'Europe/Berlin', weekday: 'long', day: 'numeric', month: 'long' }), new Date('2026-12-22T12:05:00Z').toLocaleTimeString('de-DE', { timeZone: 'Europe/Berlin', hour: '2-digit', minute: '2-digit' }), !!new Intl.DateTimeFormat().resolvedOptions().timeZone].join(' | ');
    return got === '12/23/2026, 12:30:00 AM | 7/1/2026, 8:00:00 AM | true | 2026 03 29 03 00 07 | Dienstag, 22. Dezember | 13:05 | true' || got;
  });
  await test('Intl', () => new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR' }).format(1.5).includes('€'));
  await test('MutationObserver order', async () => { let n = 0; queueMicrotask(() => n++); await null; await null; return n === 1; });
  await test('userAgent', () => !/Trident|MSIE/.test(navigator.userAgent));
  await test('blocked script', () => window.adLoaded === undefined);
  await test('inline module', () => window.inlineModule === undefined || window.inlineModule === 5);
  await test('structuredClone', () => structuredClone({ a: [1, new Date(0)] }).a[1].getTime() === 0);
  window.finished = true;
})();
