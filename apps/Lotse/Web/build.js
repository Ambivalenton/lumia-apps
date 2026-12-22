// Collects the open source parts and our own scripts in ../Assets/web. Usage: node build.js <output folder>
const fs = require('fs'), path = require('path'), { minify } = require('terser');
const out = path.resolve(process.argv[2] || path.join(__dirname, 'out'));
const lib = p => fs.readFileSync(path.join(__dirname, 'node_modules', p), 'utf8');
const own = p => fs.readFileSync(path.join(__dirname, p), 'utf8');
const small = async code => (await minify(code, { ecma: 5, ie8: false, safari10: true, compress: true, mangle: true, format: { comments: /^!|@license|@preserve/ } })).code;

(async () => {
  fs.mkdirSync(out, { recursive: true });
  const write = (name, text) => { fs.writeFileSync(path.join(out, name), text); console.log(name, Math.round(text.length / 1024) + ' KB'); };
  write('core.js', lib('core-js-bundle/minified.js')); // for the compiler, which runs outside of pages
  write('polyfills.js', [
    lib('core-js-bundle/minified.js'), lib('intersection-observer/intersection-observer.js'),
    lib('resize-observer-polyfill/dist/ResizeObserver.js').replace('typeof module', 'typeof undefined'),
    'if(!window.ResizeObserver)window.ResizeObserver=ResizeObserver;',
    lib('@webcomponents/custom-elements/custom-elements.min.js'), await small(lib('tslib/tslib.js'))
  ].join('\n;'));
  write('shim.js', await small(own('language.js') + '\n' + own('shim.js')));
  write('page.css', own('page.css'));
  write('compiler.js', await small(own('compiler.js')));
  for (const f of ['compiler.html', 'probe.html']) write(f, own(f));
  write('typescript.js', await small(lib('typescript/lib/typescript.js')));
  write('reader.js', await small(lib('@mozilla/readability/Readability.js') + '\n' + own('reader.js')));
})().catch(e => { console.error(e); process.exit(1); });
