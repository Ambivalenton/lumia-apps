// Runs the shipped compiler on samples; the output must be ES5 and still do the same.
const fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '../../Web/out');
const sandbox = { console, module: undefined };
sandbox.self = sandbox;
const replies = [];
sandbox.postMessage = m => replies.push(m);
sandbox.importScripts = (...files) => files.forEach(f => vm.runInContext(fs.readFileSync(path.join(web, f), 'utf8'), sandbox));
vm.createContext(sandbox);
vm.runInContext(fs.readFileSync(path.join(web, 'compiler.js'), 'utf8'), sandbox);
const compile = (source, module) => { replies.length = 0; sandbox.onmessage({ data: { id: 1, source, module } }); const r = replies[0]; if (r.code === null) throw new Error(r.error); return r.code; };
const tslib = require(path.join(__dirname, '../../Web/node_modules/tslib'));
let bad = 0;
async function check(name, source, expected) {
  const code = compile(source, false);
  if (/=>|`|\b(let|const|class|async|await)\b|\.\.\.|\?\.|\?\?/.test(code)) { bad++; console.log('FAIL ' + name + ' is not ES5: ' + code); return; }
  const context = vm.createContext(Object.assign({ result: undefined, Promise, Map, Set, Symbol, WeakMap, setTimeout, __lo: { rx: (s, f) => new RegExp(s, f) } }, tslib));
  vm.runInContext(code, context);
  const got = JSON.stringify(await context.result);
  if (got !== JSON.stringify(expected)) { bad++; console.log('FAIL ' + name + ': ' + got + '\n' + code); }
}
(async () => {
  await check('arrow', 'result=[1,2].map(x=>x*2)', [2, 4]);
  await check('class', 'class A{#p=1;static s=5;get p(){return this.#p}}class B extends A{constructor(){super();this.q=2}}const b=new B;result=[b.p,b.q,A.s]', [1, 2, 5]);
  await check('async', 'const f=async()=>{let s=0;for(const x of [1,2,3]){s+=await x}return s};result=f()', 6);
  await check('generator', 'function*g(){yield 1;yield*[2,3]}result=[...g()]', [1, 2, 3]);
  await check('destructuring', 'const {a,...r}={a:1,b:2,c:3},[x,,y=9]=[1,2];result=[a,r,x,y]', [1, { b: 2, c: 3 }, 1, 9]);
  await check('optional', 'const o={a:{b:null}};result=[o?.a?.b??7,o.x?.y?.()]', [7, null]);
  await check('closure', 'var f=[];for(let i=0;i<3;i++)f.push(()=>i);result=f.map(g=>g())', [0, 1, 2]);
  await check('template', 'const n=3;result=`a${n}b`', 'a3b');
  await check('map spread', 'result=[...new Map([[1,2]])]', [[1, 2]]);
  await check('regex', 'result="2026-12".replace(/(?<y>\\d+)-(\\d+)/u,"$2.$1")', '12.2026');
  await check('for await', 'async function*g(){yield 1;yield 2}result=(async()=>{let s=0;for await(const x of g())s+=x;return s})()', 3);
  await check('logical', 'let a=null;a??=4;a&&=a+1;result=a', 5);
  const m = compile('import a,{b as c} from "./x.js";export const d=a+c;export default ()=>import("./y.js");console.log(import.meta.url)', true);
  if (!/System\.register\(\["\.\/x\.js"\]/.test(m) || !/__lo\["import"\]\(__loUrl,\s*"\.\/y\.js"\)/.test(m)) { bad++; console.log('FAIL module: ' + m); }
  if (compile('var a = 1;', false) !== 'var a = 1;') { bad++; console.log('FAIL es5 changed'); }
  const big = fs.readFileSync(path.join(__dirname, '../../Web/node_modules/terser/dist/bundle.min.js'), 'utf8'), t = Date.now();
  compile(big, false);
  console.log('compiled ' + Math.round(big.length / 1024) + ' KB in ' + (Date.now() - t) + ' ms');
  process.exit(bad ? 1 : 0);
})();
