// Collects the open source parts and our own scripts in ../Assets/web. Usage: node build.js <output folder>
const fs = require('fs'), path = require('path'), { minify } = require('terser');
const out = path.resolve(process.argv[2] || path.join(__dirname, 'out'));
const lib = p => fs.readFileSync(path.join(__dirname, 'node_modules', p), 'utf8');
const own = p => fs.readFileSync(path.join(__dirname, p), 'utf8');
const small = async code => (await minify(code, { ecma: 5, ie8: false, safari10: true, compress: true, mangle: true, format: { comments: /^!|@license|@preserve/ } })).code;

// core-js notices symbols as names through setters on Object.prototype and then defines the property on the object. For parts of
// the page the old engine calls the setter again instead, without end. Its own way around a similar bug helps there.
const setterTest = '?fallbackDefineProperty:tt', core = lib('core-js-bundle/minified.js');
if (core.split(setterTest).length !== 2) throw new Error('core-js has changed, look at the workaround for symbols');
const symbols = core.replace(setterTest, '?fallbackDefineProperty:function(t,r,e){return(t===window||t instanceof Node||t===Node.prototype||t instanceof Event||t===Event.prototype?fallbackDefineProperty:tt)(t,r,e)}');

(async () => {
  fs.mkdirSync(out, { recursive: true });
  const write = (name, text) => { fs.writeFileSync(path.join(out, name), text); console.log(name, Math.round(text.length / 1024) + ' KB'); };
  write('polyfills.js', [
    symbols, lib('intersection-observer/intersection-observer.js'),
    lib('resize-observer-polyfill/dist/ResizeObserver.js').replace('typeof module', 'typeof undefined'),
    'if(!window.ResizeObserver)window.ResizeObserver=ResizeObserver;',
    lib('@webcomponents/custom-elements/custom-elements.min.js'), await small(lib('web-streams-polyfill/dist/polyfill.es5.js')), await small(lib('tslib/tslib.js'))
  ].join('\n;'));
  write('shim.js', await small(own('language.js') + '\n' + own('shim.js')));
  const words = require('zlib').brotliDecompressSync(Buffer.from(/"([^"]+)"/.exec(lib('brotli/dec/dictionary.bin.js'))[1], 'base64'));
  if (words.length !== 122784) throw new Error('Not the words of Brotli');
  write('brotli.bin', words);
  write('page.css', own('page.css'));
  write('probe.html', own('probe.html'));
  write('reader.js', await small(lib('@mozilla/readability/Readability.js') + '\n' + own('reader.js')));
})().catch(e => { console.error(e); process.exit(1); });
