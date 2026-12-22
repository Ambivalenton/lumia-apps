/* Approximates parts of the language and of CSS selectors that Internet Explorer 11 lacks. Plain ES5, needs no page. */
(function () {
  'use strict';
  var lo = window.__lo;
  if (!lo || lo.ready) return;

  /* ---- Proxy ----
     Internet Explorer cannot intercept unknown property names. The stand-in has an accessor for every name that the
     target has when it is made. New names go to the stand-in alone at first and are handed over at the next chance.
     Lists are real arrays with accessors as elements and their own versions of the methods that change them. */
  var hiddenNames = ['__v_raw', '__v_isReactive', '__v_isReadonly', '__v_isShallow', '__v_skip', '__v_isRef'];
  function target(p) { return p !== null && (typeof p === 'object' || typeof p === 'function') && Object.prototype.hasOwnProperty.call(p, '__loTarget') ? p.__loTarget : undefined; }

  function ProxyShim(t, handler, made) {
    if (t === null || typeof t !== 'object' && typeof t !== 'function' || !handler || typeof handler !== 'object') throw new TypeError('Cannot create proxy with a non-object as target or handler');
    if (Array.isArray(t)) return listProxy(t, handler);
    var p, known = 0;
    if (typeof t === 'function') {
      p = function () {
        var args = Array.prototype.slice.call(arguments);
        if (this instanceof p && target(this) === undefined) {
          if (handler.construct) return handler.construct(t, args, p);
          return new (Function.prototype.bind.apply(t, [null].concat(args)))();
        }
        return handler.apply ? handler.apply(t, this, args) : t.apply(this, args);
      };
      p.prototype = t.prototype;
    } else p = Object.create(made && handler.getPrototypeOf ? handler.getPrototypeOf(t) : Object.getPrototypeOf(t));
    Object.defineProperty(p, '__loTarget', { value: t });

    function define(name, enumerable) {
      if (name === '__loTarget' || Object.prototype.hasOwnProperty.call(p, name) && (typeof t !== 'function' || !Object.getOwnPropertyDescriptor(p, name).configurable)) return;
      try {
        Object.defineProperty(p, name, {
          get: function () { if (hidden[name] === 1) sync(); return handler.get ? touched(handler.get(t, name, p)) : t[name]; },
          set: function (v) { if (handler.set) handler.set(t, name, v, p); else t[name] = v; },
          enumerable: enumerable, configurable: true
        });
        if (enumerable) known++;
      } catch (e) { }
    }
    /* Hands names over that were given to the stand-in only. */
    function sync() {
      if (typeof t === 'function') return;
      var names = Object.keys(p);
      if (names.length <= known) return;
      for (var i = 0; i < names.length; i++) {
        var d = Object.getOwnPropertyDescriptor(p, names[i]);
        if (d.get) continue;
        delete p[names[i]];
        if (handler.set) handler.set(t, names[i], d.value, p); else t[names[i]] = d.value;
        define(names[i], true);
      }
    }
    Object.defineProperty(p, '__loSync', { value: sync });
    Object.defineProperty(p, '__loDelete', { value: function (name) {
      if (Object.prototype.propertyIsEnumerable.call(p, name)) known--;
      delete p[name];
      return handler.deleteProperty ? handler.deleteProperty(t, name) : delete t[name];
    } });
    /* The target of Immer is not the object itself, only the handler knows its names. */
    made = made === true && handler.ownKeys && typeof t === 'object';
    for (var o = made ? null : t; o && o !== Object.prototype && o !== Function.prototype; o = Object.getPrototypeOf(o)) {
      var names = Object.getOwnPropertyNames(o);
      if (Object.getOwnPropertySymbols) names = names.concat(Object.getOwnPropertySymbols(o));
      for (var i = 0; i < names.length; i++)
        if (names[i] !== 'constructor') define(names[i], o === t && Object.prototype.propertyIsEnumerable.call(t, names[i]));
    }
    /* Some handlers make up everything for an empty target. */
    if (made || handler.ownKeys && typeof t === 'object' && !Object.getOwnPropertyNames(t).length) try { Array.prototype.forEach.call(handler.ownKeys(t), function (n) { define(n, typeof n === 'string'); }); } catch (e) { }
    /* Alpine.js joins several objects to one this way. */
    if (handler.ownKeys && Array.isArray(t.objects)) t.objects.forEach(function (o) {
      for (; o && o !== Object.prototype; o = Object.getPrototypeOf(o)) Object.getOwnPropertyNames(o).forEach(function (n) { if (n.slice(0, 4) !== '__lo' && n !== 'constructor') define(n, Object.prototype.propertyIsEnumerable.call(o, n)); });
    });
    hiddenNames.forEach(function (n) { define(n, false); });
    draft(p, handler, function () { return t; });
    if (t._ && t._.type && t._.appContext) component(t, define);
    return p;
  }
  var drafts = null;
  ProxyShim.revocable = function (t, h) {
    var before = drafts || [];
    drafts = before;
    var p = new ProxyShim(t, h, true);
    before.push(p);
    return { proxy: p, revoke: function () { var i = before.indexOf(p); if (i >= 0) before.splice(i, 1); } };
  };
  /* Immer asks for this name before it looks for changes. */
  function draft(p, handler, t) {
    if (typeof Symbol !== 'function' || !Symbol['for']) return;
    try {
      Object.defineProperty(p, Symbol['for']('immer-state'), { get: function () {
        if (!handler.get) return undefined;
        if (drafts && drafts.length && drafts.indexOf(p) >= 0) { var all = drafts; drafts = null; try { all.forEach(function (d) { d.__loSync(); }); } finally { drafts = all; } }
        return handler.get(t(), Symbol['for']('immer-state'), p);
      }, configurable: true });
    } catch (e) { }
  }

  var hidden = {};
  hiddenNames.forEach(function (n) { hidden[n] = 1; });
  function own(o, n) { return Object.prototype.hasOwnProperty.call(o, n); }
  /* Whoever asks for a list also depends on its length, which has no accessor. */
  function touched(v) { if (v !== null && typeof v === 'object' && Array.isArray(v) && own(v, '__loSync')) v.__loSync(); return v; }

  /* ---- lists behind a Proxy ---- */
  var elements = [], changed = Object.create(Array.prototype);
  function element(i) {
    return elements[i] || (elements[i] = {
      get: function () { return this.__loRead(i); }, set: function (v) { this.__loWrite(i, v); }, enumerable: true, configurable: true
    });
  }
  ['push', 'pop', 'shift', 'unshift', 'splice', 'sort', 'reverse', 'fill', 'copyWithin'].forEach(function (name) {
    if (!Array.prototype[name]) return;
    Object.defineProperty(changed, name, { value: function () { return own(this, '__loSync') ? this.__loChange(name, arguments) : Array.prototype[name].apply(this, arguments); }, configurable: true, writable: true });
  });
  function listProxy(t, handler) {
    var p = [], size = 0;
    Object.setPrototypeOf(p, changed);
    function hide(name, value) { Object.defineProperty(p, name, { value: value }); }
    function read(name) { return handler.get ? handler.get(t, name, p) : t[name]; }
    function write(name, value) { if (handler.set) handler.set(t, name, value, p); else t[name] = value; }
    /* Takes over what was written past the end, then the current length. */
    function sync() {
      if (p.length !== size) {
        var extra = [], wanted = p.length;
        for (var i = size; i < wanted; i++) if (own(p, i)) extra.push([i, p[i]]);
        size = p.length = Math.min(size, wanted);
        extra.forEach(function (e) { write(String(e[0]), e[1]); });
        if (wanted < (read('length') >>> 0)) write('length', wanted);
      }
      fit(read('length') >>> 0);
    }
    function fit(length) {
      if (length < size) p.length = length;
      else for (var i = size; i < length; i++) Object.defineProperty(p, i, element(i));
      size = length;
    }
    hide('__loTarget', t);
    hide('__loSync', sync);
    hide('__loRead', function (i) { return touched(read(String(i))); });
    hide('__loWrite', function (i, v) { write(String(i), v); });
    hide('__loDelete', function (name) { return handler.deleteProperty ? handler.deleteProperty(t, name) : delete t[name]; });
    hide('__loChange', function (name, args) {
      sync();
      /* Vue must not take reading for changing as a dependency. */
      var raw = read('__v_raw'), before = [], i;
      if (Array.isArray(raw)) before = raw.slice(); else for (i = 0; i < size; i++) before.push(p[i]);
      var after = before.slice(), result = Array.prototype[name].apply(after, args);
      for (i = 0; i < after.length; i++) if (i >= before.length || after[i] !== before[i]) write(String(i), after[i]);
      if (after.length < before.length) write('length', after.length);
      fit(after.length);
      return result === after ? p : result;
    });
    ['includes', 'indexOf', 'lastIndexOf'].concat(hiddenNames).forEach(function (n) {
      Object.defineProperty(p, n, { get: function () { if (hidden[n] === 1) sync(); return read(n); }, configurable: true });
    });
    var names = Object.getOwnPropertyNames(t);
    if (names.length > t.length + 1 || Object.getOwnPropertySymbols && Object.getOwnPropertySymbols(t).length) names.concat(Object.getOwnPropertySymbols ? Object.getOwnPropertySymbols(t) : []).forEach(function (n) {
      if (typeof n === 'string' && (n === 'length' || /^\d+$/.test(n)) || own(p, n)) return;
      Object.defineProperty(p, n, { get: function () { return read(n); }, set: function (v) { write(n, v); }, configurable: true });
    });
    draft(p, handler, function () { return t; });
    fit(read('length') >>> 0);
    return p;
  }

  /* typeof for symbols, which are objects here. */
  var Sham = typeof Symbol === 'function' && typeof Symbol() !== 'symbol' ? Symbol : null;
  lo.type = function (x) { return Sham !== null && x instanceof Sham ? 'symbol' : typeof x; };
  lo.isObject = function (x) { return typeof x === 'object' && !(Sham !== null && x instanceof Sham); };
  lo.isSymbol = function (x) { return typeof x === 'symbol' || Sham !== null && x instanceof Sham; };

  /* "x instanceof HTMLTemplateElement" and the like. */
  lo.is = function (x, name) { return !!x && x.nodeType === 1 && x.nodeName.toUpperCase() === name.slice(4, -7).toUpperCase(); };

  /* "delete a.b" of the pages comes here. */
  lo.del = function (o, name) { return o !== null && typeof o === 'object' && own(o, '__loDelete') ? o.__loDelete(name) : remove(o, name); };
  function remove(o, name) {
    if (o === null || o === undefined) throw new TypeError('Cannot delete a property of ' + o);
    try { return delete o[name]; } catch (e) { return false; }
  }

  /* ---- functions from text ----
     Tried as they are first. "compile" translates a script right away, null means it was no use. */
  var Plain = window.Function || Function, compile = null, made = 0;
  function translated(start, args) {
    var last = args.length - 1, name = '__loMade' + (++made);
    var code = compile && compile('window.' + name + '=' + start + '(' + Array.prototype.slice.call(args, 0, Math.max(last, 0)).join(',') + '\n){' + (last < 0 ? '' : args[last]) + '\n}');
    if (!code) return null;
    new Plain(code)();
    var f = window[name];
    window[name] = undefined;
    return f;
  }
  function MadeFunction() {
    try { return Plain.apply(null, arguments); }
    catch (e) { var f = translated('function', arguments); if (f) return f; throw e; }
  }
  MadeFunction.prototype = Plain.prototype;
  function AsyncFunction() {
    var f = null;
    if (!/\bawait\b/.test(arguments[arguments.length - 1])) try { f = Plain.apply(null, arguments); } catch (e) { }
    if (!f && !(f = translated('async function', arguments))) throw new SyntaxError('Cannot translate the function');
    return function () { try { return Promise.resolve(f.apply(this, arguments)); } catch (e) { return Promise.reject(e); } };
  }
  AsyncFunction.prototype = Object.create(Plain.prototype);
  AsyncFunction.prototype.constructor = AsyncFunction;
  /* An empty async function, which scripts only use to get at its constructor. */
  lo.async = function () { return Object.setPrototypeOf(function () { return Promise.resolve(); }, AsyncFunction.prototype); };
  lo.functions = function (win, translate) {
    compile = translate;
    win.Function = MadeFunction;
    try { Object.defineProperty(Plain.prototype, 'constructor', { value: MadeFunction, configurable: true, writable: true }); } catch (e) { }
    /* The functions of the old engine have these names, and reading them fails. */
    var names = win.Object.getOwnPropertyNames;
    win.Object.getOwnPropertyNames = function (o) {
      var all = names(o);
      return typeof o === 'function' ? all.filter(function (n) { return n !== 'caller' && n !== 'arguments'; }) : all;
    };
  };

  /* Vue 3 gives its components a nearly empty target. The names come from the description of the component. */
  function component(t, define) {
    var instance = t._;
    function all(o) { if (o && typeof o === 'object') (Array.isArray(o) ? o : Object.keys(o)).forEach(function (n) { if (typeof n === 'string') define(n, false); }); }
    ['$', '$el', '$data', '$props', '$attrs', '$slots', '$refs', '$parent', '$root', '$host', '$emit', '$options', '$forceUpdate', '$nextTick', '$watch'].forEach(function (n) { define(n, false); });
    function options(type) {
      if (!type) return;
      [type.props, type.computed, type.methods, type.inject].forEach(all);
      if (type['extends']) options(type['extends']);
      (type.mixins || []).forEach(options);
    }
    options(instance.type);
    (instance.appContext.mixins || []).forEach(options);
    all(instance.appContext.config && instance.appContext.config.globalProperties);
    all(instance.props);
    ['setupState', 'data', 'ctx'].forEach(function (name) {
      var value = instance[name], before = Object.getOwnPropertyDescriptor(instance, name);
      all(value);
      /* A component can have two of these proxies. Each one learns the new names. */
      Object.defineProperty(instance, name, { get: function () { return value; }, set: function (v) { value = v; if (before && before.set) before.set(v); all(v); }, enumerable: true, configurable: true });
    });
  }

  lo.proxy = function (win) {
    if (win.Proxy) return;
    win.Proxy = ProxyShim;
    if (!win.Reflect || !win.Reflect.set) return;
    var set = win.Reflect.set, own = win.Reflect.getOwnPropertyDescriptor;
    /* With a stand-in as receiver the value belongs into its target. Only setters may see the stand-in. */
    win.Reflect.set = function (t, name, value, receiver) {
      if (arguments.length < 4) return set(t, name, value);
      if (target(receiver) !== undefined) {
        for (var o = t; o; o = Object.getPrototypeOf(o)) {
          var d = own(o, name);
          if (d) { if (d.set && target(o) === undefined) { d.set.call(receiver, value); return true; } break; }
        }
        receiver = target(receiver);
        if (receiver !== t) t = receiver;
      }
      return set(t, name, value, receiver);
    };
  };

  /* ---- regular expressions ---- */
  var classes = {
    L: 'A-Za-z\\u00AA\\u00B5\\u00BA\\u00C0-\\u00D6\\u00D8-\\u00F6\\u00F8-\\u02C1\\u0370-\\u0373\\u0376-\\u037D\\u0386-\\u0481\\u048A-\\u0559\\u0561-\\u0587\\u05D0-\\u05F2\\u0620-\\u064A\\u066E-\\u06D3\\u0904-\\u0939\\u0E01-\\u0E30\\u10A0-\\u10FF\\u1100-\\u11FF\\u1E00-\\u1FFF\\u3041-\\u3096\\u30A1-\\u30FA\\u3400-\\u9FFF\\uAC00-\\uD7A3',
    Lu: 'A-Z\\u00C0-\\u00D6\\u00D8-\\u00DE\\u0391-\\u03A9\\u0400-\\u042F', Ll: 'a-z\\u00DF-\\u00F6\\u00F8-\\u00FF\\u03B1-\\u03C9\\u0430-\\u045F',
    N: '0-9\\u00B2\\u00B3\\u00B9\\u00BC-\\u00BE\\u0660-\\u0669\\u2070-\\u2089\\u2150-\\u218B', Nd: '0-9\\u0660-\\u0669\\u0966-\\u096F',
    M: '\\u0300-\\u036F\\u0483-\\u0489\\u0591-\\u05BD\\u064B-\\u065F\\u20D0-\\u20F0\\uFE00-\\uFE0F',
    P: '!-#%-*,-\\/:;?@\\[-\\]_{}\\u00A1\\u00A7\\u00AB\\u00B6\\u00B7\\u00BB\\u00BF\\u2010-\\u2027\\u2030-\\u205E\\u3001-\\u3003\\u3008-\\u3011',
    S: '$+<->\\^`|~\\u00A2-\\u00A9\\u00AC\\u00AE-\\u00B1\\u00B4\\u00D7\\u00F7\\u20A0-\\u20BF\\u2100-\\u214F\\u2190-\\u23FF\\u2500-\\u27BF',
    Z: ' \\u00A0\\u1680\\u2000-\\u200A\\u2028\\u2029\\u202F\\u205F\\u3000', C: '\\x00-\\x1F\\x7F-\\x9F\\u200B-\\u200F\\uFEFF',
    Emoji: '\\u203C\\u2049\\u2122\\u2139\\u2194-\\u21AA\\u231A-\\u23FF\\u25AA-\\u27BF\\u2934-\\u2B55\\uD83C-\\uD83E\\uDC00-\\uDFFF'
  };
  function property(name) {
    name = name.replace(/^(General_Category|gc)=/, '');
    var names = { Letter: 'L', Alphabetic: 'L', Alpha: 'L', ID_Start: 'L', XID_Start: 'L', Uppercase_Letter: 'Lu', Uppercase: 'Lu', Lowercase_Letter: 'Ll', Lowercase: 'Ll', Number: 'N', Decimal_Number: 'Nd', Mark: 'M', Punctuation: 'P', Symbol: 'S', Separator: 'Z', White_Space: 'Z' };
    if (name === 'ID_Continue' || name === 'XID_Continue') return classes.L + classes.N + classes.M + '_';
    if (/Emoji|Pictographic/.test(name)) return classes.Emoji;
    return classes[names[name] || name] || classes[(names[name] || name).charAt(0)] || '\\u0080-\\uFFFF';
  }
  /* The ranges between those of a class, for \P inside of brackets. */
  function outside(set) {
    var re = new RegExp('[' + set + ']'), text = '', start = -1;
    function hex(n) { return '\\u' + ('000' + n.toString(16)).slice(-4); }
    for (var i = 0; i <= 65536; i++) {
      var out = i < 65536 && !re.test(String.fromCharCode(i));
      if (out && start < 0) start = i;
      if (!out && start >= 0) { text += hex(start) + '-' + hex(i - 1); start = -1; }
    }
    return text;
  }
  function unit(n) { return '\\u' + ('000' + n.toString(16)).slice(-4); }
  function high(n) { return 0xD800 + (n - 65536 >> 10); }
  function low(n) { return 0xDC00 + (n - 65536 & 1023); }
  /* A class with characters beyond 16 bits, like [\u{1F600}-\u{1F64F}x], becomes (?:\uD83D[\uDE00-\uDE4F]|[x]). Returns nothing when it has none. */
  function wide(source, start) {
    var i = start + 1, not = source.charAt(i) === '^', plain = '', pairs = [], last = null;
    if (not) i++;
    function next() {
      var rest = source.slice(i, i + 12), m, n;
      if ((m = /^\\u\{([0-9a-f]+)\}/i.exec(rest))) { i += m[0].length; return parseInt(m[1], 16); }
      if ((m = /^\\u(d[89ab][0-9a-f]{2})\\u(d[c-f][0-9a-f]{2})/i.exec(rest))) { i += 12; return (parseInt(m[1], 16) - 0xD800) * 1024 + parseInt(m[2], 16) - 0xDC00 + 65536; }
      if ((m = /^\\(?:u([0-9a-f]{4})|x([0-9a-f]{2}))/i.exec(rest))) { i += m[0].length; return parseInt(m[1] || m[2], 16); }
      if ((m = /^\\[pP]\{[^}]*\}/.exec(source.slice(i))) || (m = /^\\[^]/.exec(rest))) { i += m[0].length; return m[0]; }
      n = source.charCodeAt(i++);
      if (n >= 0xD800 && n < 0xDC00 && source.charCodeAt(i) >= 0xDC00 && source.charCodeAt(i) < 0xE000) return (n - 0xD800) * 1024 + source.charCodeAt(i++) - 0xDC00 + 65536;
      return n;
    }
    function text(n) { return typeof n === 'string' ? n : unit(n); }
    while (i < source.length && source.charAt(i) !== ']') {
      var from = next(), to = from;
      if (typeof from === 'number' && source.charAt(i) === '-' && source.charAt(i + 1) !== ']') {
        var back = i;
        i++;
        to = next();
        if (typeof to !== 'number') { i = back; to = from; }
      }
      if (typeof from === 'string' || to < 65536) plain += text(from) + (to !== from ? '-' + text(to) : '');
      else {
        if (from < 65536) { plain += unit(from) + '-\\uffff'; from = 65536; }
        var a = high(from), b = high(to);
        if (a === b) pairs.push(unit(a) + '[' + unit(low(from)) + '-' + unit(low(to)) + ']');
        else {
          pairs.push(unit(a) + '[' + unit(low(from)) + '-\\udfff]', unit(b) + '[\\udc00-' + unit(low(to)) + ']');
          if (b - a > 1) pairs.push('[' + unit(a + 1) + '-' + unit(b - 1) + '][\\udc00-\\udfff]');
        }
      }
    }
    if (!pairs.length) return null;
    var any = pairs.join('|');
    return { end: i, text: not ? '(?:(?!' + any + ')(?:[\\ud800-\\udbff][\\udc00-\\udfff]|[^\\udc00-\\udfff' + older('[' + plain + ']').slice(1) + '))' : '(?:' + any + (plain ? '|' + older('[' + plain + ']') : '') + ')' };
  }
  function older(source, unicode) {
    var out = '', inClass = false;
    for (var i = 0; i < source.length; i++) {
      var c = source.charAt(i), rest = source.slice(i), m;
      if (c === '\\') {
        if ((m = /^\\([pP])\{([^}]*)\}/.exec(rest))) {
          var set = property(m[2]);
          out += inClass ? (m[1] === 'p' ? set : outside(set)) : '[' + (m[1] === 'P' ? '^' : '') + set + ']';
        } else if ((m = /^\\u\{([0-9a-f]+)\}/i.exec(rest))) {
          var n = parseInt(m[1], 16);
          if (n < 65536) out += '\\u' + ('000' + m[1]).slice(-4);
          else { var pair = [0xD800 + (n - 65536 >> 10), 0xDC00 + (n - 65536 & 1023)].map(function (x) { return '\\u' + x.toString(16); }).join(''); out += inClass ? pair : '(?:' + pair + ')'; }
        } else { m = [source.substr(i, 2)]; out += m[0]; }
        i += m[0].length - 1;
      } else if (inClass) { if (c === ']') inClass = false; out += c; }
      else if (c === '[') {
        var w = unicode && wide(source, i);
        if (w) { out += w.text; i = w.end; continue; }
        inClass = true; out += c;
      } else if (rest.slice(0, 4) === '(?<=') { out += '(?:'; i += 3; }
      else if (rest.slice(0, 4) === '(?<!') { out += '(?!'; i += 3; }
      else out += c;
    }
    return out;
  }
  /* "make" is the constructor with named groups by core-js. */
  function build(make, source, flags) {
    var plain = flags.replace(/[uvd]/g, '');
    source = older(source, /[uv]/.test(flags));
    try { return new make(source, plain); }
    catch (e) { return new make(source.replace(/\(\?<[A-Za-z_$][\w$]*>/g, '('), plain.replace(/[^gim]/g, '')); }
  }
  var Native = window.RegExp;
  lo.rx = function (source, flags) {
    try { return new Native(source, flags); } catch (e) { }
    try { return build(Native, source, flags); } catch (e2) { return /(?!)/g; }
  };
  lo.regex = function (win) {
    try { new Native('.', 'u'); return; } catch (e) { }
    function RegExp(source, flags) {
      if (typeof source === 'string' && typeof flags === 'string' && /[uvd]/.test(flags)) return build(Native, source, flags);
      if (typeof source === 'string' && /\(\?<[=!]/.test(source)) return build(Native, source, flags === undefined ? '' : String(flags));
      if (!(this instanceof RegExp) && flags === undefined && source instanceof Native) return source;
      return flags === undefined ? new Native(source) : new Native(source, flags);
    }
    RegExp.prototype = Native.prototype;
    try { Object.defineProperty(Native.prototype, 'constructor', { value: RegExp, writable: true, configurable: true }); } catch (e) { }
    ['$1', '$2', '$3', '$4', '$5', '$6', '$7', '$8', '$9', 'lastMatch', '$&'].forEach(function (n) { Object.defineProperty(RegExp, n, { get: function () { return Native[n]; }, configurable: true }); });
    if (typeof Symbol === 'function' && Symbol.species) try { Object.defineProperty(RegExp, Symbol.species, { get: function () { return this; }, configurable: true }); } catch (e) { }
    win.RegExp = RegExp;
  };

  /* ---- selectors ---- */
  /* Splits at commas outside of brackets and quotes. */
  function list(s) {
    var parts = [], depth = 0, quote = '', start = 0;
    for (var i = 0; i < s.length; i++) {
      var c = s.charAt(i);
      if (c === '\\') { i++; continue; }
      if (quote) { if (c === quote) quote = ''; continue; }
      if (c === '"' || c === "'") quote = c;
      else if (c === '(' || c === '[') depth++;
      else if (c === ')' || c === ']') depth--;
      else if (c === ',' && !depth) { parts.push(s.slice(start, i)); start = i + 1; }
    }
    parts.push(s.slice(start));
    return parts;
  }
  function closing(s, open) { for (var i = open, depth = 0; i < s.length; i++) { var c = s.charAt(i); if (c === '(') depth++; else if (c === ')' && !--depth) return i; } return -1; }
  /* One selector for each choice in :is() and :where(). */
  function choices(s) {
    var m = /:(is|where|-webkit-any|matches)\(/.exec(s);
    if (!m) return [s];
    var open = m.index + m[0].length - 1, end = closing(s, open), out = [];
    if (end < 0) return [s];
    list(s.slice(open + 1, end)).forEach(function (choice) {
      choice = choice.replace(/^\s+|\s+$/g, '');
      var before = s.slice(0, m.index), after = s.slice(end + 1);
      /* "a:is(b)" can only match when the names agree, ".x:is(b)" is "b.x". */
      var tag = /^[a-z][\w-]*/i.exec(choice), last = /[^\s>+~]*$/.exec(before)[0];
      if (tag && last) {
        var own = /^[a-z][\w-]*/i.exec(last);
        if (own && own[0].toLowerCase() !== tag[0].toLowerCase()) return;
        before = before.slice(0, before.length - last.length) + (own ? last : tag[0] + last.replace(/^\*/, ''));
        choice = choice.slice(tag[0].length);
      }
      if (out.length < 200) out = out.concat(choices(before + choice + after));
    });
    return out;
  }
  function not(s) {
    for (var from = 0, at; (at = s.indexOf(':not(', from)) >= 0;) {
      var end = closing(s, at + 4);
      if (end < 0) break;
      /* The old :not() takes a single simple selector. */
      var with_ = [].concat.apply([], list(s.slice(at + 5, end)).map(choices)).map(function (x) { return x.replace(/^\s+|\s+$/g, ''); })
        .filter(function (x) { return /^([a-z][\w-]*|\*|[.#][\w-]+|\[[^\]]*\]|:[\w-]+(\([^()]*\))?)$/i.test(x); }).map(function (x) { return ':not(' + x + ')'; }).join('');
      s = s.slice(0, at) + with_ + s.slice(end + 1);
      from = at + with_.length;
    }
    return s;
  }
  /* Selectors that Internet Explorer does not know would throw and stop the whole script. */
  lo.soften = function (s) {
    var parts = [];
    list(String(s)).forEach(function (p) {
      choices(not(p)).forEach(function (x) {
        x = x.replace(/:scope\s*>?\s*/g, '').replace(/:(focus-visible|focus-within|modal|popover-open|fullscreen|user-invalid)/g, ':focus').replace(/\s+[is]\]/gi, ']');
        if (x.replace(/\s/g, '') && x.indexOf(':has(') < 0) parts.push(x);
      });
    });
    return parts.join(',') || 'lo-nothing';
  };

  /* ---- helpers that translated scripts call, see Core/ScriptLowering.cs ---- */
  var has = Object.prototype.hasOwnProperty, symbol = typeof Symbol === 'function' && Symbol.iterator;
  function put(o, name, value) { Object.defineProperty(o, name, { value: value, writable: true, configurable: true, enumerable: false }); }
  function ArrayIterator(list) { this.list = list; this.at = 0; this.done = false; this.value = undefined; }
  ArrayIterator.prototype.next = function () { if (this.at < this.list.length) this.value = this.list[this.at++]; else { this.done = true; this.value = undefined; } return this; };
  /* The iterator of a for-of loop */
  lo.it = function (o) {
    if (Array.isArray(o)) return new ArrayIterator(o);
    var make = o !== null && o !== undefined && symbol && o[symbol];
    if (make) return make.call(o);
    if (o && typeof o.length === 'number') return new ArrayIterator(o);
    throw new TypeError((o === null || typeof o !== 'object' ? String(o) : 'object') + ' is not iterable');
  };
  lo.ait = function (o) {
    var make = o !== null && o !== undefined && typeof Symbol === 'function' && Symbol.asyncIterator && o[Symbol.asyncIterator];
    if (make) return make.call(o);
    var it = lo.it(o);
    return { next: function () { var r = it.next(), done = r.done; return done ? Promise.resolve({ done: true, value: undefined }) : Promise.resolve(r.value).then(function (v) { return { done: false, value: v }; }); } };
  };
  /* Anything that can be spread as an array, at most "most" elements of it. Arrays come back as they are. */
  lo.arr = function (o, most) {
    if (Array.isArray(o)) return o;
    var it = lo.it(o), list = [], r;
    while ((most === undefined || list.length < most) && !(r = it.next()).done) list.push(r.value);
    if (r && !r.done && typeof it['return'] === 'function') it['return']();
    return list;
  };
  lo.rest = function (args, from) { var list = []; for (var i = from; i < args.length; i++) list.push(args[i]); return list; };
  lo.make = function (C, args) { return new (Function.prototype.bind.apply(C, [null].concat(args)))(); };
  /* Calls the parent constructor. Built-in ones ignore "self" and return an object of their own. */
  lo.sup = function (Parent, self, args) {
    if (Parent === null) return self;
    var made;
    try { made = Parent.apply(self, args); }
    catch (e) {
      if (!(e instanceof TypeError) || !/\bnew\b|class constructor|illegal constructor/i.test(e.message)) throw e;
      made = Reflect.construct(Parent, lo.arr(args), self.constructor);
    }
    if (made === null || typeof made !== 'object' && typeof made !== 'function' || made === self) return self;
    var wanted = Object.getPrototypeOf(self);
    if (wanted !== Parent.prototype && Object.getPrototypeOf(made) === Parent.prototype) try { Object.setPrototypeOf(made, wanted); } catch (e) { }
    return made;
  };
  lo.ret = function (value, self) { return value !== null && (typeof value === 'object' || typeof value === 'function') ? value : self; };
  function descriptor(o, name) { for (; o; o = Object.getPrototypeOf(o)) { var d = Object.getOwnPropertyDescriptor(o, name); if (d) return d; } }
  lo.sget = function (parent, name, self) { var d = parent && descriptor(parent, name); return d ? d.get ? d.get.call(self) : d.value : parent[name]; };
  lo.def = put;
  lo.acc = function (o, name, get, set, visible) {
    var d = has.call(o, name) && Object.getOwnPropertyDescriptor(o, name) || {};
    Object.defineProperty(o, name, { get: get || d.get, set: set || d.set, configurable: true, enumerable: !!visible });
  };
  lo.field = function (o, name, value) {
    if (typeof o !== 'function' && !(name in o)) o[name] = value;
    else Object.defineProperty(o, name, { value: value, writable: true, configurable: true, enumerable: true });
  };
  lo.all = function (from) { var o = {}; for (var k in from) if (k !== 'default' && has.call(from, k)) o[k] = from[k]; return o; };
  /* x.location = address */
  lo.go = function (x, address) { if (x === window || x === document || x && x === x.window) lo.location.href = address; else x.location = address; return address; };
})();
