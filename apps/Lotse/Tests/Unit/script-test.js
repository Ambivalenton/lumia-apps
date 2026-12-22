// Checks what Core/Script*.cs makes of script-samples.js. Usage: node script-test.js write <folder>, translate the files there,
// node script-test.js check <folder>
const fs = require('fs'), path = require('path'), vm = require('vm');
const folder = process.argv[3], samples = require('./script-samples.js');
if (process.argv[2] === 'write') { Object.keys(samples).forEach((k, i) => fs.writeFileSync(path.join(folder, i + '.js'), samples[k])); process.exit(); }
const modules = path.join(__dirname, '../../Web/node_modules');
const acorn = require(path.join(modules, 'acorn'));
const tslib = require(path.join(modules, 'tslib'));
const language = fs.readFileSync(path.join(__dirname, '../../Web/language.js'), 'utf8');
const say = v => { try { return JSON.stringify(v, (k, x) => x === undefined ? '__undefined' : typeof x === 'function' ? '__function' : x); } catch (e) { return String(e); } };
function world(helpers) {
  const c = vm.createContext(Object.assign({ setTimeout, console, result: undefined }, helpers ? tslib : {}));
  vm.runInContext('var window=this;window.__lo={location:{href:"L"}};', c);
  if (helpers) { vm.runInContext(language, c); c.__lo.of = x => x.location; }
  return c;
}
async function run(code, helpers) { const c = world(helpers); try { vm.runInContext(code, c); return say(await c.result); } catch (e) { return 'threw ' + e; } }
(async () => {
  let passed = 0, failed = 0;
  const bad = (name, text) => { failed++; console.log('FAIL ' + name + ': ' + text); };
  const names = Object.keys(samples);
  for (let i = 0; i < names.length; i++) {
    const code = fs.readFileSync(path.join(folder, i + '.js'), 'utf8');
    try { acorn.parse(code, { ecmaVersion: 5 }); } catch (e) { bad(names[i], 'no ES5, ' + e.message + '\n' + code.slice(0, 1500)); continue; }
    const want = await run(samples[names[i]], false), got = await run(code, true);
    if (want === got) passed++; else bad(names[i], '\n  expected ' + want.slice(0, 600) + '\n  actual   ' + got.slice(0, 600) + '\n' + code.slice(0, 2500));
  }
  console.log(`scripts: ${passed} passed, ${failed} failed`);
  process.exit(failed ? 1 : 0);
})();
