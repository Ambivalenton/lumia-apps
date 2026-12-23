// Runs libraries that live on Proxy with the stand-in of Web/language.js. Usage: node proxy-test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '../../Web/');
const read = f => fs.readFileSync(web + f, 'utf8');
let failed = 0, passed = 0;
function run(name, file, code) {
  const results = [false, true].map(standin => {
    const c = vm.createContext({ console, setTimeout });
    vm.runInContext('var window=this,__lo={},process={env:{NODE_ENV:"production"}},module={exports:{}},exports=module.exports,shared={exports:{}};', c);
    if (standin) vm.runInContext('delete window.Proxy;' + read('language.js') + ';window.__lo.proxy(window);', c);
    if (file.includes('vue')) vm.runInContext('(function(exports){' + read('node_modules/@vue/shared/dist/shared.cjs.prod.js') + '})(shared.exports);', c);
    vm.runInContext('var require=function(){return shared.exports};' + read(file), c);
    try { return JSON.stringify(vm.runInContext('(function(L){' + code + '})(module.exports)', c)); } catch (e) { return String(e.stack).slice(-900); }
  });
  if (results[0] === results[1]) passed++;
  else { failed++; console.log(`FAIL ${name}\n     expected ${results[0]}\n     actual   ${results[1]}`); }
}
const immer = (name, base, change) => run('immer ' + name, 'node_modules/immer/dist/cjs/immer.cjs.production.js',
  `var base=${base},before=JSON.stringify(base),next=L.produce(base,function(d){${change}});return [next,JSON.stringify(base)===before,next===base]`);
immer('value', '{a:1,b:{c:2}}', 'd.b.c=3');
immer('nothing', '{a:[1]}', 'd.a[0]');
immer('push', '{a:[1,{b:2}]}', 'd.a.push(4);d.a[1].b=5');
immer('new name', '{a:{}}', 'd.a.x=1;d.y={z:1}');
immer('new name in a list', '{a:[{},{}]}', 'd.a[1].x=1');
immer('delete', '{a:{x:1,y:2},z:1}', '__lo.del?(__lo.del(d.a,"x"),__lo.del(d,"z")):(delete d.a.x,delete d.z)');
immer('splice', '{a:[1,2,3,4]}', 'd.a.splice(1,2,"x")');
immer('past the end', '{a:[1]}', 'd.a[d.a.length]=2;d.a[2]=3');
immer('empty', '{a:[1,2]}', 'd.a.length=0');
immer('list as root', '[3,1,2]', 'd.sort();d.unshift(0)');
immer('find', '{a:[{id:1},{id:2}]}', 'd.a.find(function(x){return x.id===2}).n="y";d.a=d.a.filter(function(x){return x.id!==1})');
immer('swap', '[{a:1},{a:2}]', 'var t=d[0];d[0]=d[1];d[1]=t;t.a=9');
immer('return', '{a:[1]}', 'return {b:d.a.map(function(x){return x+1})}');
// The stand-in runs an effect more often than needed, so only the end counts where that shows.
const vue = (name, code) => run('vue ' + name, 'node_modules/@vue/reactivity/dist/reactivity.cjs.prod.js', 'var log=[];' + code + ';return log');
vue('object', 'var s=L.reactive({a:1,b:{c:1}});L.effect(function(){log.push(s.a+s.b.c)});s.a=2;s.b.c=5;s.b={c:0}');
vue('push', 'var s=L.reactive({l:[]});L.effect(function(){log.push(s.l.length)});s.l.push(1);s.l.push(2);s.l.pop()');
vue('list items', 'var s=L.reactive({l:[{n:1}]});L.effect(function(){log.push(s.l.map(function(x){return x.n}).join())});s.l[0].n=2;s.l.push({n:3});s.l[1].n=4;s.l.splice(0,1);log=log.slice(-1)');
vue('list by index', 'var s=L.reactive([1,2]);L.effect(function(){log.push(s[1])});s[1]=5;s.reverse()');
vue('identity', 'var o={},s=L.reactive({l:[o]});log.push(s.l.includes(o),s.l.indexOf(s.l[0]),L.isReactive(s.l),L.isReactive(s.l[0]),L.toRaw(s.l)[0]===o,s.l===s.l)');
vue('computed', 'var s=L.reactive({l:[1,2]}),c=L.computed(function(){return s.l.reduce(function(a,b){return a+b},0)});log.push(c.value);s.l.push(3);log.push(c.value);s.l=[];log.push(c.value)');
vue('map', 'var s=L.reactive(new Map());L.effect(function(){log.push(s.size,s.get("a"))});s.set("a",1);s["delete"]("a")');
vue('two effects push', 'var s=L.reactive({l:[]});L.effect(function(){s.l.push(1)});L.effect(function(){s.l.push(2)});log.push(s.l.length>1)');
vue('readonly', 'var s=L.readonly({l:[1]});log.push(s.l[0],s.l.length,L.isReadonly(s.l))');
vue('spread', 'var s=L.reactive({l:[1,2]});log.push([].concat(s.l),s.l.slice(1),JSON.stringify(s))');
console.log(`proxy: ${passed} passed, ${failed} failed`);
process.exit(failed ? 1 : 0);
