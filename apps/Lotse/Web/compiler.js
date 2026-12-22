/* Translates modern JavaScript to ES5 with the TypeScript compiler. Runs as a worker so the browser stays responsive. */
var isWorker = typeof importScripts === 'function';
if (isWorker) importScripts('core.js', 'typescript.js');
var ts = self.ts || self.module.exports;

function fitsAlready(source) {
  if (/\b(let|const|class|async|await)\b|=>|`|\.\.\./.test(source)) return false;
  try { new Function(source); return true; } catch (e) { return false; }
}

/* Regular expressions with features IE cannot even parse are created at run time instead, where a failure is contained. */
function literals(context) {
  var f = context.factory;
  function visit(node) {
    if (node.kind === ts.SyntaxKind.RegularExpressionLiteral) {
      var end = node.text.lastIndexOf('/'), source = node.text.slice(1, end), flags = node.text.slice(end + 1);
      if (/[^gim]/.test(flags) || /\(\?<|\\p\{/i.test(source))
        return f.createCallExpression(f.createIdentifier('__lo.rx'), undefined, [f.createStringLiteral(source), f.createStringLiteral(flags)]);
    }
    if (node.kind === ts.SyntaxKind.BigIntLiteral) return f.createCallExpression(f.createIdentifier('BigInt'), undefined, [f.createStringLiteral(node.text.replace(/n$/, ''))]);
    return ts.visitEachChild(node, visit, context);
  }
  return function (file) { return ts.visitNode(file, visit); };
}

function compile(source, module) {
  if (!module && fitsAlready(source)) return source;
  /* import() and import.meta go to the loader in shim.js, which sets moduleUrl while a module is defined. */
  source = source.replace(/(^|[^\w$.])import\s*\(/g, module ? '$1__lo["import"](__loUrl,' : '$1__lo["import"](null,').replace(/\bimport\.meta\b/g, module ? '__lo.meta(__loUrl)' : '__lo.meta()');
  var out = ts.transpileModule(source, {
    fileName: 'x.js', reportDiagnostics: true, transformers: { before: [literals] },
    compilerOptions: {
      target: ts.ScriptTarget.ES5, module: module ? ts.ModuleKind.System : ts.ModuleKind.None, downlevelIteration: true, noEmitHelpers: true,
      removeComments: true, alwaysStrict: false, noImplicitUseStrict: !module, allowJs: true, esModuleInterop: true, newLine: ts.NewLineKind.LineFeed
    }
  });
  var bad = (out.diagnostics || []).filter(function (d) { return d.code < 2000; })[0];
  if (bad && bad.start !== undefined && /expected/.test(ts.flattenDiagnosticMessageText(bad.messageText, ' '))) {
    /* The old engine reports syntax errors itself; a broken translation would only hide them. */
    try { new Function(out.outputText); } catch (e) { throw new Error('TS' + bad.code + ' @' + bad.start + ' ' + source.substr(Math.max(0, bad.start - 30), 60)); }
  }
  var code = out.outputText;
  if (module) code = code.replace(/^("use strict";\s*)?/, '"use strict";');
  return module ? 'var __loUrl=__lo.moduleUrl;' + code : code;
}

function answer(d) {
  var started = Date.now();
  try { return { id: d.id, code: compile(d.source, d.module), ms: Date.now() - started }; }
  catch (x) { return { id: d.id, code: null, error: String(x && x.message || x), ms: Date.now() - started }; }
}

if (isWorker) {
  self.onmessage = function (e) { self.postMessage(answer(e.data)); };
  self.postMessage({ id: 'ready' });
}
