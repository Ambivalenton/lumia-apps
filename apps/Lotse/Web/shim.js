/* Runs first in every page. Lets scripts written for current browsers work in Internet Explorer 11
   and passes their requests to the app. Must itself be plain ES5. */
(function () {
  'use strict';
  var lo = window.__lo, win = window, doc = document;
  if (!lo || lo.ready) return;
  lo.ready = true;
  var native = {
    xhr: win.XMLHttpRequest, setTimeout: win.setTimeout,
    setAttribute: Element.prototype.setAttribute, getAttribute: Element.prototype.getAttribute,
    push: history.pushState, replace: history.replaceState
  };
  function def(target, name, value) {
    try { Object.defineProperty(target, name, { value: value, writable: true, configurable: true, enumerable: false }); }
    catch (e) { try { target[name] = value; } catch (e2) { } }
  }
  function getter(target, name, get, set) {
    try { Object.defineProperty(target, name, { get: get, set: set || function () { }, configurable: true, enumerable: true }); return true; }
    catch (e) { return false; }
  }

  /* ---- base64url of UTF-8, addresses ---- */
  function utf8(text) { return unescape(encodeURIComponent(text.replace(/[\uD800-\uDBFF](?![\uDC00-\uDFFF])|([^\uD800-\uDBFF]|^)[\uDC00-\uDFFF]/g, '$1\uFFFD'))); }
  function b64url(binary) { return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, ''); }
  var anchor = doc.implementation.createHTMLDocument('').createElement('a');
  /* The engine's own property, because the pages get another one below. */
  var anchorHref = Object.getOwnPropertyDescriptor(HTMLAnchorElement.prototype, 'href');
  function normal(url) { anchorHref.set.call(anchor, url); return anchorHref.get.call(anchor); }
  function resolve(link, base) {
    link = String(link).replace(/^\s+|\s+$/g, '');
    if (/^[a-z][a-z0-9+.\-]*:/i.test(link)) {
      if (/^https?:/i.test(link)) return normal(link);
      return link;
    }
    base = base || lo.base;
    var m = /^(https?:)\/\/([^\/?#]*)([^?#]*)(\?[^#]*)?/i.exec(base);
    if (!m) return link;
    var origin = m[1] + '//' + m[2], path = m[3] || '/', url;
    if (link === '') url = origin + path + (m[4] || '');
    else if (link.slice(0, 2) === '//') url = m[1] + link;
    else if (link.charAt(0) === '/') url = origin + link;
    else if (link.charAt(0) === '?') url = origin + path + link;
    else if (link.charAt(0) === '#') url = origin + path + (m[4] || '') + link;
    else url = origin + path.replace(/[^\/]*$/, '') + link;
    return normal(url);
  }
  lo.resolve = resolve;
  var localRoot = win.location.protocol + '//' + win.location.host;
  /* A script may hand us back an address it read from the page: turn local ones into real ones. */
  function real(url) {
    url = String(url);
    if (url.indexOf(localRoot) !== 0) return url;
    var m = /^\/[^\/]+\/[a-z]\/([^\/~][^\/]*)\/x\./.exec(url.slice(localRoot.length));
    if (m) try { return decodeURIComponent(escape(atob(m[1].replace(/-/g, '+').replace(/_/g, '/')))); } catch (e) { }
    return resolve(url.slice(localRoot.length));
  }
  /* The old engine formats dates only in the time of the device or in UTC. Other zones are worked out here. */
  function dates(Old) {
    var hour = 3600000, zones = {}, fields = ['weekday', 'year', 'month', 'day', 'hour', 'minute', 'second'];
    function add(offset, rule, names) { names.split(' ').forEach(function (n) { zones[n.toLowerCase()] = { name: n, offset: offset, rule: rule }; }); }
    add(1, 'eu', 'Europe/Berlin Europe/Vienna Europe/Zurich Europe/Paris Europe/Madrid Europe/Rome Europe/Amsterdam Europe/Brussels Europe/Luxembourg Europe/Copenhagen Europe/Oslo Europe/Stockholm Europe/Prague Europe/Budapest Europe/Warsaw Europe/Belgrade Europe/Ljubljana Europe/Zagreb Europe/Bratislava Europe/Vaduz Europe/Monaco Europe/Malta Europe/Busingen Europe/San_Marino Europe/Vatican Europe/Andorra Europe/Sarajevo Europe/Skopje Europe/Podgorica Europe/Tirane Arctic/Longyearbyen CET MET');
    add(0, 'eu', 'Europe/London Europe/Dublin Europe/Lisbon Atlantic/Canary WET');
    add(2, 'eu', 'Europe/Helsinki Europe/Athens Europe/Kiev Europe/Kyiv Europe/Bucharest Europe/Sofia Europe/Riga Europe/Tallinn Europe/Vilnius Asia/Nicosia EET');
    add(3, '', 'Europe/Moscow Europe/Istanbul Europe/Minsk Asia/Riyadh Asia/Baghdad Africa/Nairobi');
    add(0, '', 'UTC GMT Etc/UTC Etc/GMT Atlantic/Reykjavik Africa/Abidjan Africa/Accra');
    add(-5, 'us', 'America/New_York America/Toronto America/Detroit US/Eastern EST5EDT'); add(-6, 'us', 'America/Chicago US/Central'); add(-7, 'us', 'America/Denver US/Mountain');
    add(-8, 'us', 'America/Los_Angeles US/Pacific'); add(-9, 'us', 'America/Anchorage'); add(-4, 'us', 'America/Halifax');
    add(-7, '', 'America/Phoenix America/Vancouver'); add(-10, '', 'Pacific/Honolulu'); add(-6, '', 'America/Mexico_City'); add(-5, '', 'America/Bogota America/Lima'); add(-3, '', 'America/Sao_Paulo America/Buenos_Aires America/Argentina/Buenos_Aires');
    add(1, '', 'Africa/Lagos Africa/Algiers Africa/Tunis'); add(2, '', 'Africa/Johannesburg'); add(4, '', 'Asia/Dubai'); add(5, '', 'Asia/Karachi Asia/Tashkent'); add(5.5, '', 'Asia/Kolkata Asia/Calcutta');
    add(7, '', 'Asia/Bangkok Asia/Jakarta Asia/Ho_Chi_Minh'); add(8, '', 'Asia/Shanghai Asia/Singapore Asia/Hong_Kong Asia/Taipei Asia/Manila Australia/Perth'); add(9, '', 'Asia/Tokyo Asia/Seoul'); add(10, '', 'Australia/Brisbane');
    function sunday(year, month, which, h) {
      var d = which > 0 ? new Date(Date.UTC(year, month, 1)) : new Date(Date.UTC(year, month + 1, 0)), w = d.getUTCDay();
      return +d + (which > 0 ? (7 - w) % 7 + 7 * (which - 1) : -w) * 24 * hour + h * hour;
    }
    function shift(zone, t) {
      var y = new Date(t).getUTCFullYear(), o = zone.offset, summer = zone.rule === 'eu' ? t >= sunday(y, 2, -1, 1) && t < sunday(y, 9, -1, 1) :
        zone.rule === 'us' && t >= sunday(y, 2, 2, 2 - o) && t < sunday(y, 10, 1, 1 - o);
      return (o + (summer ? 1 : 0)) * hour;
    }
    var here;
    function local() {
      if (here) return here;
      var y = new Date().getFullYear(), a = Date.UTC(y, 0, 5), b = Date.UTC(y, 6, 5), c = sunday(y, 2, -1, 0), names = Object.keys(zones);
      for (var i = 0; i < names.length; i++) if ([a, b, c, c + 2 * hour].every(function (t) { return shift(zones[names[i]], t) === -new Date(t).getTimezoneOffset() * 60000; })) return here = zones[names[i]].name;
      return here = 'UTC';
    }
    function styled(o, defaults) {
      var r = {}, k, any = false;
      for (k in o) if (o[k] !== undefined) r[k] = o[k];
      if (r.dateStyle) { r.day = 'numeric'; r.year = 'numeric'; r.month = r.dateStyle === 'short' ? '2-digit' : r.dateStyle === 'medium' ? 'short' : 'long'; if (r.dateStyle === 'full') r.weekday = 'long'; if (r.dateStyle === 'short') r.day = '2-digit'; }
      if (r.timeStyle) { r.hour = 'numeric'; r.minute = '2-digit'; if (r.timeStyle !== 'short') r.second = '2-digit'; }
      if (r.hourCycle && r.hour12 === undefined) r.hour12 = /^h1/.test(r.hourCycle);
      fields.forEach(function (f) { if (r[f] && (defaults === 'all' || (defaults === 'date') === (f === 'weekday' || f === 'year' || f === 'month' || f === 'day'))) any = true; });
      if (!any) {
        if (defaults !== 'time') r.year = r.month = r.day = 'numeric';
        if (defaults === 'time' || defaults === 'all' && o && o.__time) r.hour = r.minute = r.second = 'numeric';
      }
      delete r.dateStyle; delete r.timeStyle; delete r.hourCycle; delete r.__time; delete r.timeZoneName; delete r.timeZone;
      return r;
    }
    function make(l, o) { try { return new Old(l, o); } catch (e) { try { return new Old(undefined, o); } catch (e2) { return new Old(); } } }
    function New(l, o, defaults) {
      if (!(this instanceof New)) return new New(l, o);
      var zone = o && o.timeZone ? String(o.timeZone) : '', known = zones[zone.toLowerCase()], opts = styled(o, defaults || 'all');
      if (zone && !known && !/^[a-z][\w+\-]*(\/[\w+\-]+)*$|^[+\-]\d\d:?\d\d$/i.test(zone)) throw new RangeError('Invalid time zone specified: ' + zone);
      if (!known && /^[+\-]\d\d:?\d\d$/.test(zone)) known = { name: zone, offset: (zone.charAt(0) === '-' ? -1 : 1) * (+zone.substr(1, 2) + +zone.slice(-2) / 60), rule: '' };
      if (known) opts.timeZone = 'UTC';
      var self = this, old = make(l, opts);
      Object.defineProperty(this, '__lo', { value: { old: old, zone: known, name: known ? known.name : zone || local(), opts: opts, locale: l } });
      Object.defineProperty(this, 'format', { value: function (d) { return text(self, d); }, configurable: true, writable: true });
    }
    /* Programs split the text at the comma between date and time, which the old engine leaves out. */
    function clean(s) { return s.replace(/[\u200e\u200f]/g, '').replace(/(\d) (?=\d{1,2}:\d\d)/, '$1, '); }
    function text(f, d) {
      var t = d === undefined ? Date.now() : +new Date(d), x = f.__lo;
      if (isNaN(t)) throw new RangeError('Invalid time value');
      return clean(x.old.format(new Date(x.zone ? t + shift(x.zone, t) : t)));
    }
    var pieces = /\d+|[^\d\s.,:\/\-]+\.?|[\s.,:\/\-]+/g;
    /* Which piece is what is learned from a date whose numbers are all different. */
    function plan(x) {
      if (x.plan) return x.plan;
      var date = x.zone ? new Date(Date.UTC(2033, 10, 22, 15, 44, 55)) : new Date(2033, 10, 22, 15, 44, 55), numbers = { 2033: 'year', 33: 'year', 11: 'month', 22: 'day', 15: 'hour', 3: 'hour', 44: 'minute', 55: 'second' };
      function word(k) { if (!x.opts[k]) return ''; var o = {}; o[k] = x.opts[k]; if (x.zone) o.timeZone = 'UTC'; return clean(make(x.locale, o).format(date)).replace(/\.$/, ''); }
      var month = word('month'), weekday = word('weekday');
      return x.plan = clean(x.old.format(date)).match(pieces).map(function (p) {
        if (/^\d/.test(p)) return numbers[+p] || 'literal';
        var bare = p.replace(/\.$/, '');
        return !bare ? 'literal' : bare === month ? 'month' : bare === weekday ? 'weekday' : /^[ap]\.?m/i.test(p) ? 'dayPeriod' : 'literal';
      });
    }
    New.prototype.formatToParts = function (d) {
      var types = plan(this.__lo), list = this.format(d).match(pieces) || [], out = [];
      list.forEach(function (p, i) { var type = types[i] || 'literal', last = out[out.length - 1]; if (type === 'literal' && last && last.type === type) last.value += p; else out.push({ type: type, value: p }); });
      return out;
    };
    New.prototype.formatRange = function (a, b) { return this.format(a) + ' – ' + this.format(b); };
    New.prototype.formatRangeToParts = function (a, b) { return this.formatToParts(a).concat([{ type: 'literal', value: ' – ' }], this.formatToParts(b)); };
    New.prototype.resolvedOptions = function () {
      var from = this.__lo.old.resolvedOptions(), r = {}, k;
      for (k in from) r[k] = from[k];
      r.timeZone = this.__lo.name;
      return r;
    };
    New.supportedLocalesOf = Old.supportedLocalesOf;
    def(Intl, 'DateTimeFormat', New);
    [['toLocaleString', 'all'], ['toLocaleDateString', 'date'], ['toLocaleTimeString', 'time']].forEach(function (m) {
      def(Date.prototype, m[0], function (l, o) {
        if (isNaN(+this)) return 'Invalid Date';
        var opts = { __time: true };
        for (var k in o) opts[k] = o[k];
        return new New(l, opts, m[1]).format(this);
      });
    });
  }
  function map(kind, url, ext) {
    var full = resolve(real(url));
    if (!/^https?:/i.test(full)) return String(url);
    var name = b64url(utf8(full));
    if (name.length > 1500) return full;
    return '/' + lo.page + '/' + kind + '/' + name + '/x.' + ext;
  }
  function imageExt(url) { var m = /\.(svg|png|gif|ico)(?:[?#]|$)/i.exec(url); return m ? m[1].toLowerCase() : 'jpg'; }

  /* ---- bridge ---- */
  var counter = 0;
  function send(op, text, done, sync) {
    var data = b64url(utf8(text)), size = 1400, count = Math.max(1, Math.ceil(data.length / size)), id = (++counter).toString(36) + Math.floor(Math.random() * 1e6).toString(36);
    var failed = false, active = 0, next = 0;
    function piece(i) {
      var x = new native.xhr();
      active++;
      x.open('GET', '/' + lo.page + '/x/' + op + '/' + id + '/' + i + '/' + count + '/' + (data.substr(i * size, size) || '_').replace(/^_$/, '') + '/x.txt', !sync);
      x.onreadystatechange = function () {
        if (x.readyState !== 4) return;
        active--;
        var ok = (x.status >= 200 && x.status < 300) || (x.status === 0 && x.responseText);
        if (!ok) { if (!failed) { failed = true; if (done) done(null); } return; }
        if (x.responseText !== '+' && done) done(x.responseText);
        else more();
      };
      x.send();
      return x;
    }
    function more() { while (!failed && next < count && active < 4) piece(next++); }
    if (sync) while (next < count) piece(next++); else more();
    return { abort: function () { failed = true; done = null; } };
  }
  lo.send = send;

  /* ---- where the page thinks it is ---- */
  var current = lo.url;
  function parts(url) {
    var m = /^([a-z]+:)\/\/([^\/?#]*)([^?#]*)(\?[^#]*)?(#.*)?$/i.exec(url) || [0, 'https:', '', '/', '', ''];
    var host = m[2].replace(/^.*@/, ''), port = /:(\d+)$/.exec(host);
    return { protocol: m[1], host: host, hostname: host.replace(/:\d+$/, ''), port: port ? port[1] : '', pathname: m[3] || '/', search: (m[4] || '') === '?' ? '' : m[4] || '', hash: (m[5] || '') === '#' ? '' : m[5] || '' };
  }
  function samePage(a, b) { return a.split('#')[0] === b.split('#')[0]; }
  function go(url, replace) {
    url = resolve(url, current);
    if (/^javascript:/i.test(url)) return;
    if (samePage(url, current) && url.indexOf('#') >= 0) {
      var old = current;
      current = url;
      win.location.hash = url.slice(url.indexOf('#'));
      if (old !== url) hashChanged(old, url);
      return;
    }
    send('nav', url);
  }
  function hashChanged(from, to) {
    send('replace', to);
    native.setTimeout.call(win, function () { var e = doc.createEvent('Event'); e.initEvent('hashchange', false, false); e.oldURL = from; e.newURL = to; win.dispatchEvent(e); }, 0);
  }
  var location = {};
  ['protocol', 'host', 'hostname', 'port', 'pathname', 'search', 'hash'].forEach(function (name) {
    getter(location, name, function () { return parts(current)[name]; }, function (value) {
      var p = parts(current);
      p[name] = String(value);
      if (name === 'hash') { go((value.charAt(0) === '#' ? '' : '#') + value); return; }
      if (name === 'search' && value && value.charAt(0) !== '?') p.search = '?' + value;
      go(p.protocol + '//' + (name === 'hostname' ? p.hostname + (p.port ? ':' + p.port : '') : p.host) + p.pathname + p.search + p.hash);
    });
  });
  getter(location, 'href', function () { return current; }, function (v) { go(v); });
  getter(location, 'origin', function () { var p = parts(current); return p.protocol + '//' + p.host; });
  location.assign = function (v) { go(v); };
  location.replace = function (v) { go(v, true); };
  location.reload = function () { send('nav', current); };
  location.toString = location.valueOf = function () { return current; };
  location.ancestorOrigins = [];
  lo.location = location;
  /* Compiled scripts call this for "x.location": only the real window and document are replaced. */
  lo.of = function (x) { return x === win || x === doc || (x && x === x.window) ? location : x.location; };

  getter(doc, 'URL', function () { return current; });
  getter(doc, 'documentURI', function () { return current; });
  getter(doc, 'baseURI', function () { return lo.base; });
  getter(doc, 'domain', function () { return location.hostname; });
  getter(doc, 'referrer', function () { return ''; });
  var cookies = lo.cookie || '';
  getter(doc, 'cookie', function () { return cookies; }, function (value) {
    value = String(value);
    var pair = value.split(';')[0], name = pair.split('=')[0].replace(/\s/g, ''), gone = /max-age\s*=\s*(0|-\d+)\s*(;|$)/i.test(value);
    var date = /expires\s*=\s*([^;]+)/i.exec(value);
    if (date && new Date(date[1]) < new Date()) gone = true;
    var list = cookies ? cookies.split('; ').filter(function (c) { return c.split('=')[0] !== name; }) : [];
    if (!gone) list.push(pair.replace(/^\s+|\s+$/g, ''));
    cookies = list.join('; ');
    send('cookie', value);
  });

  var states = { 0: { url: current } }, position = 0;
  function change(kind) {
    return function (state, title, url) {
      var to = url === undefined || url === null || url === '' ? current : resolve(real(url), current);
      if (parts(to).host !== parts(current).host) throw new Error('SecurityError');
      if (kind === 'push') position++;
      current = to;
      states[position] = { url: to };
      try { native[kind].call(history, { lo: position, state: state === undefined ? null : JSON.parse(JSON.stringify(state)) }, title || ''); } catch (e) { native[kind].call(history, { lo: position, state: null }, ''); }
      send(kind, to);
    };
  }
  def(history, 'pushState', change('push'));
  def(history, 'replaceState', change('replace'));
  getter(history, 'state', function () { var s = Object.getOwnPropertyDescriptor(History.prototype, 'state'); s = s && s.get ? s.get.call(history) : null; return s && 'lo' in s ? s.state : null; });
  win.addEventListener('popstate', function (e) {
    var s = e.state;
    if (s && 'lo' in s) { position = s.lo; try { Object.defineProperty(e, 'state', { value: s.state }); } catch (x) { } } else if (!s) position = 0;
    if (states[position]) { current = states[position].url; send('replace', current); }
  }, true);
  /* The app calls this when the Back key should first go through states the page added itself. */
  lo.back = function () { if (position > 0) { history.back(); return 'yes'; } return 'no'; };

  /* ---- storage ---- */
  function makeStorage(initial, save) {
    var data = Object.create(null), key;
    for (key in initial) data[key] = String(initial[key]);
    var timer = 0;
    function changed() { if (save && !timer) timer = native.setTimeout.call(win, function () { timer = 0; save(data); }, 400); }
    var api = {
      getItem: function (k) { k = String(k); return k in data ? data[k] : null; },
      setItem: function (k, v) { data[String(k)] = String(v); changed(); },
      removeItem: function (k) { delete data[String(k)]; changed(); },
      clear: function () { data = Object.create(null); changed(); },
      key: function (i) { return Object.keys(data)[i] || null; }
    };
    getter(api, 'length', function () { return Object.keys(data).length; });
    return api;
  }
  if (lo.modern) {
    var stored = {};
    try { stored = JSON.parse(lo.storage); } catch (e) { }
    lo.storage = null;
    var local = makeStorage(stored, function (data) { send('store', JSON.stringify(data)); }), session = makeStorage({});
    getter(win, 'localStorage', function () { return local; });
    getter(win, 'sessionStorage', function () { return session; });
  }

  /* ---- lazy images, details, forms: also without the scripts of the site ---- */
  function showLazy() {
    var list = doc.querySelectorAll('img[data-lo-lazy]'), height = win.innerHeight || 640;
    for (var i = 0; i < list.length; i++) {
      var r = list[i].getBoundingClientRect();
      if (r.top < height * 2 && r.bottom > -height && (r.width || r.height || r.top)) {
        var src = native.getAttribute.call(list[i], 'data-lo-lazy');
        list[i].removeAttribute('data-lo-lazy');
        setSrc.call(list[i], src);
      }
    }
  }
  var lazyTimer = 0;
  function lazySoon() { if (!lazyTimer) lazyTimer = native.setTimeout.call(win, function () { lazyTimer = 0; showLazy(); }, 120); }
  win.addEventListener('scroll', lazySoon, true);
  win.addEventListener('resize', lazySoon);
  win.addEventListener('load', lazySoon);
  doc.addEventListener('touchmove', lazySoon, true);

  function closeDetails(root) {
    var list = root.querySelectorAll ? root.querySelectorAll('details') : [];
    for (var i = 0; i < list.length; i++) setDetails(list[i], list[i].hasAttribute('open'));
  }
  function setDetails(d, open) {
    var c = (' ' + (d.className && d.className.baseVal === undefined ? d.className : '') + ' ').replace(/ lo-(open|closed) /g, ' ');
    d.className = (c + (open ? 'lo-open' : 'lo-closed')).replace(/^\s+/, '');
  }
  function up(node, name) { while (node && node.nodeType === 1) { if (node.nodeName.toLowerCase() === name) return node; node = node.parentNode; } return null; }
  doc.addEventListener('click', function (e) {
    var summary = up(e.target, 'summary'), d = summary && summary.parentNode;
    if (!d || d.nodeName !== 'DETAILS' || e.defaultPrevented) return;
    var open = !d.hasAttribute('open');
    if (open) native.setAttribute.call(d, 'open', ''); else d.removeAttribute('open');
    setDetails(d, open);
    var t = doc.createEvent('Event'); t.initEvent('toggle', false, false); d.dispatchEvent(t);
    lazySoon();
  });
  doc.addEventListener('DOMContentLoaded', function () { closeDetails(doc); lazySoon(); });

  function formPairs(form, submitter) {
    var pairs = [], list = form.elements;
    for (var i = 0; i < list.length; i++) {
      var f = list[i], type = (f.type || '').toLowerCase();
      if (!f.name || f.disabled || type === 'reset' || (type === 'button')) continue;
      if ((type === 'submit' || type === 'image') && f !== submitter) continue;
      if ((type === 'checkbox' || type === 'radio') && !f.checked) continue;
      if (f.nodeName === 'SELECT') { for (var j = 0; j < f.options.length; j++) if (f.options[j].selected && !f.options[j].disabled) pairs.push([f.name, f.options[j].value]); }
      else if (type === 'file') { for (var k = 0; k < (f.files || []).length; k++) pairs.push([f.name, f.files[k], f.files[k].name]); }
      else pairs.push([f.name, f.value]);
    }
    return pairs;
  }
  function encodePairs(pairs) {
    return pairs.map(function (p) { return encodeURIComponent(p[0]).replace(/%20/g, '+') + '=' + encodeURIComponent(typeof p[1] === 'string' ? p[1].replace(/\r?\n/g, '\r\n') : p[2] || '').replace(/%20/g, '+'); }).join('&');
  }
  /* done(binaryString, contentType) */
  function multipart(pairs, done) {
    var boundary = '----lotse' + Math.random().toString(36).slice(2) + Date.now().toString(36), out = '', i = 0;
    (function next() {
      if (i === pairs.length) { done(out + '--' + boundary + '--\r\n', 'multipart/form-data; boundary=' + boundary); return; }
      var p = pairs[i++], head = '--' + boundary + '\r\nContent-Disposition: form-data; name="' + utf8(p[0]).replace(/"/g, '%22') + '"';
      if (typeof p[1] === 'string') { out += head + '\r\n\r\n' + utf8(p[1].replace(/\r?\n/g, '\r\n')) + '\r\n'; next(); return; }
      readBinary(p[1], function (data) {
        out += head + '; filename="' + utf8(p[2] || 'blob').replace(/"/g, '%22') + '"\r\nContent-Type: ' + (p[1].type || 'application/octet-stream') + '\r\n\r\n' + data + '\r\n';
        next();
      });
    })();
  }
  function bytesToBinary(bytes) { var s = ''; for (var i = 0; i < bytes.length; i += 8192) s += String.fromCharCode.apply(null, Array.prototype.slice.call(bytes, i, i + 8192)); return s; }
  function readBinary(blob, done) {
    var r = new FileReader();
    r.onload = function () { done(bytesToBinary(new Uint8Array(r.result))); };
    r.onerror = function () { done(''); };
    r.readAsArrayBuffer(blob);
  }
  var lastButton = null;
  doc.addEventListener('click', function (e) { var b = up(e.target, 'button') || (e.target.nodeName === 'INPUT' ? e.target : null); lastButton = b && /submit|image/.test(b.type) ? b : null; }, true);
  function submit(form, button) {
    var method = ((button && button.getAttribute('formmethod')) || form.getAttribute('method') || 'get').toLowerCase();
    var action = resolve((button && button.getAttribute('formaction')) || form.getAttribute('action') || current);
    var pairs = formPairs(form, button);
    if (method === 'dialog') return;
    if (method !== 'post') { send('nav', action.split('#')[0].split('?')[0] + '?' + encodePairs(pairs)); return; }
    if (/multipart/i.test(form.enctype || form.getAttribute('enctype') || '')) multipart(pairs, function (data, type) { send('post', action + '\n' + type + '\n' + b64url(data)); });
    else send('post', action + '\napplication/x-www-form-urlencoded\n' + b64url(encodePairs(pairs)));
  }
  /* On window, so that handlers of the page on the form and on the document run first. */
  win.addEventListener('submit', function (e) {
    if (e.defaultPrevented) return;
    e.preventDefault();
    submit(e.target, lastButton && lastButton.form === e.target ? lastButton : null);
  });
  def(HTMLFormElement.prototype, 'submit', function () { submit(this, null); });
  def(HTMLFormElement.prototype, 'requestSubmit', function (button) {
    var e = doc.createEvent('Event'); e.initEvent('submit', true, true);
    if (button) lastButton = button;
    this.dispatchEvent(e);
  });

  /* ---- elements that scripts create ---- */
  function accessor(proto, name) {
    var d = proto && Object.getOwnPropertyDescriptor(proto, name);
    return d && d.get && d.set ? d : null;
  }
  var imageSrc = accessor(HTMLImageElement.prototype, 'src');
  function setSrc(value) { if (imageSrc) imageSrc.set.call(this, value); else native.setAttribute.call(this, 'src', value); }

  if (lo.modern) modern();
  else return;

  function modern() {
    function smallest(set) {
      var best = null, width = 0, want = (win.innerWidth || 384) * 1.6;
      String(set).replace(/\s*([^\s,]\S*[^\s,]|[^\s,])(?:\s+([\d.]+)([wx]))?\s*(?:,|$)/g, function (_, url, n, unit) {
        var w = unit === 'w' ? +n : (+n || 1) * 384;
        if (!best || (width < want ? w > width : w >= want && w < width)) { best = url; width = w; }
        return '';
      });
      return best;
    }
    var rules = {
      IMG: { src: ['i', imageExt] }, SCRIPT: { src: ['s', function () { return 'js'; }] },
      IFRAME: { src: ['f', function () { return 'html'; }] }, LINK: { href: ['c', function () { return 'css'; }] }
    };
    function translate(el, name, value) {
      var rule = rules[el.nodeName] && rules[el.nodeName][name];
      if (!rule || value === null || value === undefined) return value;
      value = String(value);
      if (value === '' || /^(data|blob|about|javascript):/i.test(value)) return value;
      if (value.charAt(0) === '/' && value.indexOf('/' + lo.page + '/') === 0) return value;
      if (el.nodeName === 'LINK' && !/stylesheet/i.test(el.rel || '')) return resolve(value);
      if (el.nodeName === 'SCRIPT' && /^module$/i.test(el.type || '')) { el.type = 'lotse/module'; var url = resolve(real(value)); native.setTimeout.call(win, function () { lo.module(url, el); }, 0); }
      el.__loReal = resolve(real(value));
      el.__loRaw = value;
      if (el.nodeName === 'IFRAME' && el.__loReal.indexOf(location.origin + '/') !== 0) native.setAttribute.call(el, 'sandbox', 'allow-scripts allow-forms allow-popups');
      return map(rule[0], value, rule[1](value));
    }
    /* The page gets back what it wrote, not our address. */
    def(Element.prototype, 'getAttribute', function (name) {
      var v = native.getAttribute.call(this, name);
      if (v === null || v.charAt(0) !== '/' || v.indexOf('/' + lo.page + '/') !== 0) return v;
      return this.__loRaw || native.getAttribute.call(this, 'data-lo-src') || real(localRoot + v);
    });
    [[win.HTMLImageElement, 'src'], [win.HTMLScriptElement, 'src'], [win.HTMLIFrameElement, 'src'], [win.HTMLLinkElement, 'href']].forEach(function (x) {
      var d = x[0] && accessor(x[0].prototype, x[1]);
      if (!d) return;
      getter(x[0].prototype, x[1], function () { return this.__loReal || (this.getAttribute(x[1]) === null ? '' : real(d.get.call(this))); }, function (v) { d.set.call(this, translate(this, x[1], v)); });
    });
    var aHref = accessor(HTMLAnchorElement.prototype, 'href');
    if (aHref) {
      /* Links stay real addresses, so that the app sees where a tap leads. */
      getter(HTMLAnchorElement.prototype, 'href', function () { var v = native.getAttribute.call(this, 'href'); return v === null ? '' : resolve(v); }, function (v) { native.setAttribute.call(this, 'href', v); });
      ['protocol', 'host', 'hostname', 'port', 'pathname', 'search', 'hash', 'origin'].forEach(function (name) {
        getter(HTMLAnchorElement.prototype, name, function () { var p = parts(this.href); return name === 'origin' ? p.protocol + '//' + p.host : p[name]; });
      });
    }
    def(Element.prototype, 'setAttribute', function (name, value) {
      var low = String(name).toLowerCase();
      if ((low === 'src' || low === 'href') && rules[this.nodeName]) value = translate(this, low, value);
      else if (low === 'srcset' && this.nodeName === 'IMG') { var best = smallest(value); if (best) native.setAttribute.call(this, 'src', translate(this, 'src', best)); return; }
      else if (low === 'integrity' || low === 'crossorigin') return;
      native.setAttribute.call(this, name, value);
      if (low === 'open' && this.nodeName === 'DETAILS') setDetails(this, true);
    });
    getter(HTMLImageElement.prototype, 'srcset', function () { return this.__loSet || ''; }, function (v) { this.__loSet = v; if (v) this.setAttribute('srcset', v); });
    getter(HTMLImageElement.prototype, 'currentSrc', function () { return this.src; });
    getter(HTMLImageElement.prototype, 'loading', function () { return 'eager'; });

    /* Links added by scripts may be relative. The tap is translated here, after the page had its chance to handle it. */
    win.addEventListener('click', function (e) {
      if (e.defaultPrevented) return;
      var a = up(e.target, 'a'), href = a && native.getAttribute.call(a, 'href');
      if (!href || /^(javascript|mailto|tel|sms|blob|data):/i.test(href)) return;
      e.preventDefault();
      if (href.charAt(0) === '#') {
        var id = decodeURIComponent(href.slice(1)), target = id ? doc.getElementById(id) || doc.getElementsByName(id)[0] : doc.documentElement;
        go(href);
        if (target) target.scrollIntoView();
        return;
      }
      go(href);
    });
    def(win, 'open', function (url) { if (url) go(url); return null; });

    /* Style sheets that scripts write into the page. */
    var pendingStyles = [];
    function fixStyle(style) {
      var text = style.textContent;
      if (!text || style.__loText === text || style.__loDone === text) return;
      if (!/var\(|--|:is\(|:where\(|grid|gap|@layer|@container|@supports|&|okl|rgb\([^,]*\)|inset|clamp\(|url\(|dvh|svh|-inline|-block/.test(text)) return;
      style.__loText = text;
      send('css', text, function (css) { if (css !== null && style.__loText === text) { style.__loDone = css; style.textContent = css; } });
    }
    function added(node) {
      if (node.nodeType !== 1) { if (node.nodeType === 3 && node.parentNode && node.parentNode.nodeName === 'STYLE') fixStyle(node.parentNode); return; }
      if (node.nodeName === 'STYLE') { fixStyle(node); return; }
      if (node.nodeName === 'IMG') fixImage(node);
      if (!node.querySelectorAll) return;
      var i, list = node.querySelectorAll('style');
      for (i = 0; i < list.length; i++) fixStyle(list[i]);
      list = node.querySelectorAll('img');
      for (i = 0; i < list.length; i++) fixImage(list[i]);
      closeDetails(node);
      if (node.nodeName === 'DETAILS') setDetails(node, node.hasAttribute('open'));
    }
    /* Images that came in through innerHTML still carry the address of the site. */
    function fixImage(img) {
      var src = native.getAttribute.call(img, 'src'), set = native.getAttribute.call(img, 'srcset');
      if (set) { img.removeAttribute('srcset'); var best = smallest(set); if (best) { img.setAttribute('src', best); return; } }
      if (src && src.indexOf('/' + lo.page + '/') !== 0 && !/^(data|blob|about):/i.test(src)) img.setAttribute('src', src);
    }
    /* Boxes in a row never get narrower than their words, which the old engine does not know: menus lie on top of each other. */
    var waitingBoxes = [], widening = 0;
    function widen() {
      widening = 0;
      var end = Date.now() + 12;
      while (waitingBoxes.length) {
        var job = waitingBoxes[0];
        for (; job.i < job.list.length; job.i++) {
          if ((job.i & 31) === 31 && Date.now() > end) { widening = native.setTimeout.call(win, widen, 30); return; }
          var el = job.list[job.i], width = el.offsetWidth, parent = el.parentNode;
          /* Only short labels: for anything larger, what sticks out says little about the words. */
          if (!(width >= 0) || el.scrollWidth <= width + 1 || el.scrollWidth > win.innerWidth || !parent || parent.nodeType !== 1 || parent.children.length < 2 || el.textContent.trim().length > 40) continue;
          var outer = win.getComputedStyle(parent);
          if (!/flex/.test(outer.display) || !/^row/.test(outer.flexDirection)) continue;
          var own = win.getComputedStyle(el);
          if (own.overflowX === 'visible' && own.position !== 'absolute' && own.position !== 'fixed') el.style.minWidth = el.scrollWidth + 'px';
        }
        waitingBoxes.shift();
      }
    }
    function widenSoon(node) {
      if (!doc.documentMode || !node || !node.querySelectorAll || waitingBoxes.length > 200) return;
      waitingBoxes.push({ list: node.querySelectorAll('*'), i: 0 });
      if (!widening) widening = native.setTimeout.call(win, widen, 400);
    }
    win.addEventListener('load', function () { widenSoon(doc.body); });
    new MutationObserver(function (list) {
      if (doc.readyState === 'complete') for (var k = 0; k < list.length; k++) if (list[k].addedNodes.length && list[k].target.nodeType === 1) { widenSoon(list[k].target); if (k > 20) break; }
      for (var i = 0; i < list.length; i++) for (var j = 0; j < list[i].addedNodes.length; j++) added(list[i].addedNodes[j]);
      if (doc.querySelector('img[data-lo-lazy]')) lazySoon();
    }).observe(doc, { childList: true, subtree: true });

    network();
    modules();
    platform();
  }

  /* ---- fetch and XMLHttpRequest ---- */
  function network() {
    function requestText(method, url, flags, headers, body) {
      var lines = [method.toUpperCase(), url, '-' + flags]; /* never empty, because an empty line ends the head */
      for (var i = 0; i < headers.length; i++) lines.push(headers[i][0] + ': ' + String(headers[i][1]).replace(/[\r\n]+/g, ' '));
      return lines.join('\n') + '\n\n' + (body ? b64url(body) : '');
    }
    /* Turns every kind of body into a string with one character per byte: done(binary, type) */
    function toBinary(body, done) {
      if (body === null || body === undefined) done(null);
      else if (typeof body === 'string') done(utf8(body), 'text/plain;charset=UTF-8');
      else if (body instanceof FormDataShim) multipart(body._pairs, done);
      else if (win.URLSearchParams && body instanceof win.URLSearchParams) done(utf8(body.toString()), 'application/x-www-form-urlencoded;charset=UTF-8');
      else if (body instanceof ArrayBuffer) done(bytesToBinary(new Uint8Array(body)));
      else if (body.buffer instanceof ArrayBuffer) done(bytesToBinary(new Uint8Array(body.buffer, body.byteOffset, body.byteLength)));
      else if (body instanceof Blob) readBinary(body, function (b) { done(b, body.type); });
      else if (body.nodeType === 9) done(utf8(new XMLSerializer().serializeToString(body)), 'text/xml');
      else done(utf8(String(body)), 'text/plain;charset=UTF-8');
    }
    function exchange(method, url, flags, headers, body, done, sync) {
      var handle = { abort: function () { this.stopped = true; } };
      toBinary(body, function (binary, type) {
        if (handle.stopped) return;
        if (type && !headers.some(function (h) { return h[0].toLowerCase() === 'content-type'; })) headers.push(['Content-Type', type]);
        var inner = send('fetch', requestText(method, url, flags + (binary !== null && binary !== undefined ? 'b' : ''), headers, binary), function (text) {
          if (text === null) { done(null); return; }
          var split = text.indexOf('\n\n'), lines = text.slice(0, split).split('\n');
          done({ status: +lines[0], reason: lines[1], url: lines[2], binary: lines[3] === 'b', headers: lines.slice(4), body: text.slice(split + 2) });
        }, sync);
        handle.abort = inner.abort;
      });
      return handle;
    }
    function toBuffer(base64) { var s = atob(base64), b = new Uint8Array(s.length); for (var i = 0; i < s.length; i++) b[i] = s.charCodeAt(i); return b.buffer; }

    function FormDataShim(form, submitter) { this._pairs = form ? formPairs(form, submitter) : []; }
    FormDataShim.prototype = {
      constructor: FormDataShim,
      append: function (n, v, f) { this._pairs.push(v instanceof Blob ? [String(n), v, f || v.name || 'blob'] : [String(n), String(v)]); },
      'delete': function (n) { this._pairs = this._pairs.filter(function (p) { return p[0] !== n; }); },
      get: function (n) { for (var i = 0; i < this._pairs.length; i++) if (this._pairs[i][0] === n) return this._pairs[i][1]; return null; },
      getAll: function (n) { return this._pairs.filter(function (p) { return p[0] === n; }).map(function (p) { return p[1]; }); },
      has: function (n) { return this._pairs.some(function (p) { return p[0] === n; }); },
      set: function (n, v, f) { this['delete'](n); this.append(n, v, f); },
      forEach: function (fn, self) { this._pairs.forEach(function (p) { fn.call(self, p[1], p[0], this); }, this); },
      entries: function () { return this._pairs.map(function (p) { return [p[0], p[1]]; })[Symbol.iterator](); },
      keys: function () { return this._pairs.map(function (p) { return p[0]; })[Symbol.iterator](); },
      values: function () { return this._pairs.map(function (p) { return p[1]; })[Symbol.iterator](); }
    };
    FormDataShim.prototype[Symbol.iterator] = FormDataShim.prototype.entries;
    def(win, 'FormData', FormDataShim);

    function events(target) {
      var map = {};
      target.addEventListener = function (t, fn) { if (fn) (map[t] = map[t] || []).push(fn); };
      target.removeEventListener = function (t, fn) { map[t] = (map[t] || []).filter(function (f) { return f !== fn; }); };
      target.dispatchEvent = function (e) {
        var self = target;
        if (!e.target) try { e.target = e.currentTarget = self; } catch (x) { }
        if (typeof self['on' + e.type] === 'function') self['on' + e.type](e);
        (map[e.type] || []).slice().forEach(function (fn) { if (typeof fn === 'function') fn.call(self, e); else fn.handleEvent(e); });
        return true;
      };
      return target;
    }
    lo.events = events;
    function Xhr() {
      var x = events(this), url, method, async, headers, answer, handle, timer;
      x.upload = events({});
      x.readyState = 0; x.status = 0; x.statusText = ''; x.responseText = ''; x.response = ''; x.responseType = ''; x.responseURL = ''; x.responseXML = null; x.timeout = 0; x.withCredentials = false;
      function fire(type) { x.dispatchEvent({ type: type, target: x, currentTarget: x, lengthComputable: false, loaded: x.responseText ? x.responseText.length : 0, total: 0, preventDefault: function () { }, stopPropagation: function () { } }); }
      function state(n) { x.readyState = n; fire('readystatechange'); }
      x.open = function (m, u, a) { method = String(m); url = resolve(real(u)); async = a !== false; headers = []; answer = null; x.status = 0; state(1); };
      x.setRequestHeader = function (n, v) { headers.push([String(n), v]); };
      x.overrideMimeType = function () { };
      x.getResponseHeader = function (n) {
        if (!answer) return null;
        n = String(n).toLowerCase();
        var found = answer.headers.filter(function (h) { return h.slice(0, h.indexOf(':')).toLowerCase() === n; }).map(function (h) { return h.slice(h.indexOf(':') + 2); });
        return found.length ? found.join(', ') : null;
      };
      x.getAllResponseHeaders = function () { return answer ? answer.headers.map(function (h) { return h.slice(0, h.indexOf(':')).toLowerCase() + h.slice(h.indexOf(':')); }).join('\r\n') + '\r\n' : ''; };
      x.abort = function () { if (handle) handle.abort(); if (x.readyState > 1 && x.readyState < 4) { x.status = 0; state(4); fire('abort'); fire('loadend'); } x.readyState = 0; };
      x.send = function (body) {
        if (/^(data|blob):/i.test(url)) { passThrough(body); return; }
        fire('loadstart');
        var binary = x.responseType === 'arraybuffer' || x.responseType === 'blob';
        if (x.timeout) timer = native.setTimeout.call(win, function () { if (handle) handle.abort(); x.status = 0; state(4); fire('timeout'); fire('loadend'); }, x.timeout);
        handle = exchange(method, url, (binary ? 'a' : '') + (x.withCredentials ? 'c' : ''), headers, body, function (r) {
          clearTimeout(timer);
          if (!r || !r.status) { x.status = 0; state(4); fire('error'); fire('loadend'); return; }
          answer = r;
          x.status = r.status; x.statusText = r.reason; x.responseURL = r.url;
          state(2);
          if (binary) { var buffer = toBuffer(r.body); x.response = x.responseType === 'blob' ? new Blob([buffer], { type: x.getResponseHeader('content-type') || '' }) : buffer; }
          else {
            x.responseText = x.response = r.body;
            if (x.responseType === 'json') try { x.response = JSON.parse(r.body); } catch (e) { x.response = null; }
            else if (x.responseType === 'document' || /xml/.test(x.getResponseHeader('content-type') || '')) try { x.responseXML = new DOMParser().parseFromString(r.body, x.responseType === 'document' ? 'text/html' : 'text/xml'); if (x.responseType === 'document') x.response = x.responseXML; } catch (e) { }
          }
          state(3); fire('progress'); state(4); fire('load'); fire('loadend');
        }, !async);
      };
      function passThrough(body) {
        var n = new native.xhr();
        n.open(method, url, async);
        if (async && x.responseType) n.responseType = x.responseType;
        n.onload = function () { x.status = 200; x.response = n.response; try { x.responseText = n.responseText; } catch (e) { } state(4); fire('load'); fire('loadend'); };
        n.onerror = function () { state(4); fire('error'); fire('loadend'); };
        n.send(body || null);
      }
    }
    Xhr.UNSENT = 0; Xhr.OPENED = 1; Xhr.HEADERS_RECEIVED = 2; Xhr.LOADING = 3; Xhr.DONE = 4;
    Xhr.prototype = { constructor: Xhr, UNSENT: 0, OPENED: 1, HEADERS_RECEIVED: 2, LOADING: 3, DONE: 4 };
    def(win, 'XMLHttpRequest', Xhr);

    function Headers(init) {
      this._map = {};
      if (!init) return;
      var self = this;
      if (init instanceof Headers) init.forEach(function (v, k) { self.append(k, v); });
      else if (Array.isArray(init)) init.forEach(function (p) { self.append(p[0], p[1]); });
      else Object.keys(init).forEach(function (k) { self.append(k, init[k]); });
    }
    Headers.prototype = {
      constructor: Headers,
      append: function (k, v) { k = String(k).toLowerCase(); this._map[k] = k in this._map ? this._map[k] + ', ' + v : String(v); },
      set: function (k, v) { this._map[String(k).toLowerCase()] = String(v); },
      get: function (k) { k = String(k).toLowerCase(); return k in this._map ? this._map[k] : null; },
      has: function (k) { return String(k).toLowerCase() in this._map; },
      'delete': function (k) { delete this._map[String(k).toLowerCase()]; },
      forEach: function (fn, self) { for (var k in this._map) fn.call(self, this._map[k], k, this); },
      keys: function () { return Object.keys(this._map)[Symbol.iterator](); },
      values: function () { var m = this._map; return Object.keys(m).map(function (k) { return m[k]; })[Symbol.iterator](); },
      entries: function () { var m = this._map; return Object.keys(m).map(function (k) { return [k, m[k]]; })[Symbol.iterator](); }
    };
    Headers.prototype[Symbol.iterator] = Headers.prototype.entries;

    function mixBody(proto) {
      function take(self) {
        if (self.bodyUsed) return Promise.reject(new TypeError('Body has already been consumed.'));
        self.bodyUsed = true;
        return new Promise(function (ok) { toBinary(self._body, function (b) { ok(b || ''); }); });
      }
      function decode(b) { try { return decodeURIComponent(escape(b)); } catch (e) { return b; } }
      proto.text = function () { if (typeof this._body === 'string' && !this.bodyUsed) { this.bodyUsed = true; return Promise.resolve(this._body); } return take(this).then(decode); };
      proto.json = function () { return this.text().then(JSON.parse); };
      proto.arrayBuffer = function () { return take(this).then(function (b) { return toBuffer(btoa(b)); }); };
      proto.blob = function () { var type = this.headers.get('content-type') || ''; return this.arrayBuffer().then(function (b) { return new Blob([b], { type: type }); }); };
      proto.formData = function () { return this.text().then(function (t) { var f = new FormDataShim(); new URLSearchParams(t).forEach(function (v, k) { f.append(k, v); }); return f; }); };
      getter(proto, 'body', function () {
        var self = this;
        if (this._body === null || this._body === undefined) return null;
        /* One big piece, as the app sends answers in one go. */
        return this._stream || (this._stream = new win.ReadableStream({
          pull: function (c) { return self.arrayBuffer().then(function (b) { if (b.byteLength) c.enqueue(new Uint8Array(b)); c.close(); }); }
        }, { highWaterMark: 0 }));
      });
    }
    function Request(input, init) {
      init = init || {};
      var from = input instanceof Request ? input : null;
      this.url = from ? from.url : resolve(real(input));
      this.method = String(init.method || (from && from.method) || 'GET').toUpperCase();
      this.headers = new Headers(init.headers || (from && from.headers));
      this.credentials = init.credentials || (from && from.credentials) || 'same-origin';
      this.mode = init.mode || (from && from.mode) || 'cors';
      this.cache = init.cache || (from && from.cache) || 'default';
      this.redirect = init.redirect || (from && from.redirect) || 'follow';
      this.signal = init.signal || (from && from.signal) || null;
      this.keepalive = !!init.keepalive;
      this._body = init.body !== undefined ? init.body : from ? from._body : null;
      this.bodyUsed = false;
    }
    Request.prototype.clone = function () { return new Request(this); };
    mixBody(Request.prototype);
    function Response(body, init) {
      init = init || {};
      this._body = body === undefined ? null : body;
      this.status = init.status === undefined ? 200 : init.status;
      this.ok = this.status >= 200 && this.status < 300;
      this.statusText = init.statusText || '';
      this.headers = new Headers(init.headers);
      this.url = init.url || '';
      this.type = init.type || 'default';
      this.redirected = !!init.redirected;
      this.bodyUsed = false;
    }
    Response.prototype.clone = function () { return new Response(this._body, this); };
    mixBody(Response.prototype);
    Response.json = function (data, init) { return new Response(JSON.stringify(data), init); };
    Response.error = function () { var r = new Response(null, { status: 0, type: 'error' }); return r; };
    Response.redirect = function (url, status) { return new Response(null, { status: status || 302, headers: { location: url } }); };

    def(win, 'Headers', Headers); def(win, 'Request', Request); def(win, 'Response', Response);
    def(win, 'fetch', function (input, init) {
      return new Promise(function (ok, fail) {
        var r = new Request(input, init);
        function aborted() { var e = new Error('The operation was aborted.'); e.name = 'AbortError'; return e; }
        if (r.signal && r.signal.aborted) { fail(aborted()); return; }
        if (/^(data|blob):/i.test(r.url)) {
          var n = new native.xhr();
          n.open('GET', r.url); n.responseType = 'arraybuffer';
          n.onload = function () { ok(new Response(n.response, { url: r.url })); };
          n.onerror = function () { fail(new TypeError('Failed to fetch')); };
          n.send();
          return;
        }
        var headers = [];
        r.headers.forEach(function (v, k) { headers.push([k, v]); });
        /* Text is passed on as text; anything else as bytes. The app decides by the content type it gets. */
        var flags = 'a' + (r.credentials === 'include' ? 'c' : r.credentials === 'omit' ? 'o' : '') + (r.mode === 'no-cors' ? 'q' : '') + (r.cache === 'no-store' || r.cache === 'reload' ? 'n' : '') + (r.redirect === 'manual' ? 'm' : '');
        var handle = exchange(r.method, r.url, flags, headers, r._body, function (a) {
          if (!a || !a.status) { fail(new TypeError('Failed to fetch')); return; }
          ok(new Response(a.binary ? toBuffer(a.body) : a.body, {
            status: a.status, statusText: a.reason, url: a.url, type: 'basic', redirected: a.url !== r.url,
            headers: a.headers.map(function (h) { return [h.slice(0, h.indexOf(':')), h.slice(h.indexOf(':') + 2)]; })
          }));
        });
        if (r.signal) r.signal.addEventListener('abort', function () { handle.abort(); fail(aborted()); });
      });
    });
    def(navigator, 'sendBeacon', function (url, data) { exchange('POST', resolve(real(url)), 'pcq', [], data === undefined ? null : data, function () { }); return true; });

    function EventSourceShim(url) {
      var s = events(this);
      s.url = resolve(real(url)); s.readyState = 0; s.close = function () { s.readyState = 2; };
      win.fetch(s.url, { headers: { Accept: 'text/event-stream' }, credentials: 'include' }).then(function (r) { return r.text(); }).then(function (t) {
        s.readyState = 1; s.dispatchEvent({ type: 'open' });
        t.split(/\n\n/).forEach(function (block) {
          var type = 'message', data = [];
          block.split('\n').forEach(function (l) { if (l.indexOf('data:') === 0) data.push(l.slice(5).replace(/^ /, '')); else if (l.indexOf('event:') === 0) type = l.slice(6).trim(); });
          if (data.length && s.readyState === 1) s.dispatchEvent({ type: type, data: data.join('\n'), origin: location.origin });
        });
      })['catch'](function () { s.dispatchEvent({ type: 'error' }); });
    }
    def(win, 'EventSource', EventSourceShim);
  }

  /* ---- ES modules (compiled to System.register) ---- */
  function modules() {
    var registry = {}, importMap = null, queue = Promise.resolve();
    function mapped(name, from) {
      if (!importMap) {
        importMap = { imports: {} };
        var s = doc.querySelector('script[type=importmap]');
        if (s) try { importMap = JSON.parse(s.textContent) || importMap; } catch (e) { }
      }
      var imports = importMap.imports || {};
      if (imports[name]) return resolve(imports[name]);
      if (!/^(\.{0,2}\/|https?:)/.test(name)) for (var k in imports) if (/\/$/.test(k) && name.indexOf(k) === 0) return resolve(imports[k] + name.slice(k.length));
      return resolve(name, from.split('#inline')[0]);
    }
    function load(url) {
      var m = registry[url];
      if (m) return m;
      m = registry[url] = { url: url, exports: {}, setters: [], deps: [], state: 0 };
      try { Object.defineProperty(m.exports, '__esModule', { value: true }); if (win.Symbol && Symbol.toStringTag) Object.defineProperty(m.exports, Symbol.toStringTag, { value: 'Module' }); } catch (e) { }
      m.ready = new Promise(function (ok, fail) {
        var s = doc.createElement('script');
        native.setAttribute.call(s, 'src', url.indexOf('#inline') >= 0 ? '/' + lo.page + '/m/' + b64url(utf8(url)) + '/x.js' : map('m', url, 'js'));
        s.async = false;
        m.done = ok;
        s.onload = function () { if (m.state === 0) fail(new Error('Module did not load: ' + url)); if (s.parentNode) s.parentNode.removeChild(s); };
        s.onerror = function () { fail(new Error('Module did not load: ' + url)); };
        (doc.head || doc.documentElement).appendChild(s);
      });
      return m;
    }
    lo.define = function (url, body) {
      var m = registry[url] || load(url);
      m.state = 1;
      lo.moduleUrl = url;
      var deps = [], declare = null;
      function publish(name, value) {
        if (typeof name === 'object') { for (var k in name) if (Object.prototype.hasOwnProperty.call(name, k)) m.exports[k] = name[k]; } else m.exports[name] = value;
        for (var i = 0; i < m.setters.length; i++) m.setters[i](m.exports);
        return value;
      }
      body({ register: function (a, b, c) { if (typeof a === 'string') { a = b; b = c; } deps = a; declare = b; } });
      if (!declare) { m.run = function () { return Promise.resolve(); }; m.done(); return; }
      var d = declare(publish, { id: url, meta: { url: url } });
      m.deps = deps.map(function (name, i) {
        var dep = load(mapped(name, url));
        if (d.setters && d.setters[i]) { dep.setters.push(d.setters[i]); d.setters[i](dep.exports); }
        return dep;
      });
      m.execute = d.execute;
      m.done();
    };
    /* Waits until the whole tree is there, then runs it bottom up. */
    function link(m, seen) {
      if (seen[m.url]) return Promise.resolve();
      seen[m.url] = true;
      return m.ready.then(function () { return Promise.all(m.deps.map(function (d) { return link(d, seen); })); });
    }
    function run(m) {
      if (m.running) return m.running;
      var pending = null;
      m.running = Promise.resolve();
      m.deps.forEach(function (d) { if (!d.finished) pending = pending ? pending.then(function () { return run(d); }) : run(d); });
      function own() {
        m.finished = true;
        try { return Promise.resolve(m.execute ? m.execute.call(undefined) : undefined); } catch (e) { m.error = e; return Promise.reject(e); }
      }
      return m.running = pending ? pending.then(own) : own();
    }
    function start(url) { var m = load(url); return link(m, {}).then(function () { return run(m); }).then(function () { return m.exports; }); }
    lo['import'] = function (from, name) { return new Promise(function (ok) { ok(start(mapped(String(name), from || lo.base))); }); };
    lo.meta = function (url) { return { url: (url || lo.base).split('#inline')[0], resolve: function (n) { return mapped(n, url || lo.base); }, env: {} }; };
    lo.module = function (url, element) {
      function event(type) { if (element) { var e = doc.createEvent('Event'); e.initEvent(type, false, false); element.dispatchEvent(e); } }
      lo.waiting = (lo.waiting || 0) + 1;
      load(url);
      var parsed = doc.readyState === 'loading' ? new Promise(function (ok) { doc.addEventListener('DOMContentLoaded', ok); }) : Promise.resolve();
      queue = Promise.all([queue, parsed]).then(function () { return start(url); }).then(function () { event('load'); }, function (e) { event('error'); report(e); }).then(function () { lo.waiting--; });
    };
  }
  try { Error.stackTraceLimit = 30; } catch (e) { }
  function report(e) {
    lo.errors = lo.errors || [];
    lo.errors.push(String(e && (e.stack || e.message) || e).replace(/^([^]{500})[^]{100,}([^]{600})$/, '$1\n   ...\n$2'));
    if (lo.errors.length < 12) send('log', lo.errors[lo.errors.length - 1]);
  }
  win.addEventListener('unhandledrejection', function (e) { report(e.reason); });
  if (win.console && console.error) {
    var consoleError = console.error;
    console.error = function () { report(Array.prototype.map.call(arguments, function (a) { return a && a.stack || String(a); }).join(' ')); try { return Function.prototype.apply.call(consoleError, console, arguments); } catch (e) { } };
  }
  win.addEventListener('error', function (e) { if (e.message) report(e.message + ' @ ' + real(String(e.filename || '')).slice(0, 160) + ':' + e.lineno + ':' + e.colno + (e.error && e.error.stack ? '\n' + e.error.stack : '')); });

  /* ---- everything else IE 11 lacks and core-js does not cover ---- */
  function platform() {
    var E = Element.prototype, N = Node.prototype;
    function missing(target, name, value) { if (target && !(name in target)) def(target, name, value); }

    [navigator, win.Navigator && Navigator.prototype].forEach(function (n) { if (n) { getter(n, 'userAgent', function () { return lo.ua; }); getter(n, 'appVersion', function () { return lo.ua.replace(/^Mozilla\//, ''); }); getter(n, 'vendor', function () { return 'Google Inc.'; }); getter(n, 'languages', function () { return ['de-DE', 'de', 'en']; }); } });
    missing(navigator, 'hardwareConcurrency', 2);
    missing(navigator, 'maxTouchPoints', 5);
    missing(navigator, 'permissions', { query: function () { return Promise.resolve({ state: 'denied', addEventListener: function () { }, onchange: null }); } });
    missing(win, 'crypto', win.msCrypto);
    if (win.crypto) missing(win.crypto, 'randomUUID', function () { var b = win.crypto.getRandomValues(new Uint8Array(16)); b[6] = b[6] & 15 | 64; b[8] = b[8] & 63 | 128; return Array.prototype.map.call(b, function (x, i) { return (i === 4 || i === 6 || i === 8 || i === 10 ? '-' : '') + (x + 256).toString(16).slice(1); }).join(''); });

    /* Events */
    function eventClass(name, create, init, defaults) {
      var Old = win[name];
      if (typeof Old === 'function') return;
      function New(type, o) {
        o = o || {};
        var e = doc.createEvent(create);
        var v = {}; for (var k in defaults) v[k] = k in o ? o[k] : defaults[k];
        init(e, type, !!o.bubbles, !!o.cancelable, v);
        Object.keys(v).forEach(function (k) { if (e[k] !== v[k]) try { Object.defineProperty(e, k, { value: v[k], configurable: true }); } catch (x) { } });
        return e;
      }
      if (Old) New.prototype = Old.prototype;
      def(win, name, New);
    }
    function plain(e, t, b, c) { e.initEvent(t, b, c); }
    eventClass('Event', 'Event', plain, {});
    eventClass('CustomEvent', 'CustomEvent', function (e, t, b, c, v) { e.initCustomEvent(t, b, c, v.detail); }, { detail: null });
    eventClass('MouseEvent', 'MouseEvent', function (e, t, b, c, v) { e.initMouseEvent(t, b, c, win, v.detail, v.screenX, v.screenY, v.clientX, v.clientY, v.ctrlKey, v.altKey, v.shiftKey, v.metaKey, v.button, v.relatedTarget); }, { detail: 0, screenX: 0, screenY: 0, clientX: 0, clientY: 0, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, button: 0, relatedTarget: null });
    eventClass('KeyboardEvent', 'Event', plain, { key: '', code: '', keyCode: 0, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false });
    ['InputEvent', 'FocusEvent', 'PopStateEvent', 'HashChangeEvent', 'MessageEvent', 'ErrorEvent', 'ProgressEvent', 'TransitionEvent', 'AnimationEvent', 'PromiseRejectionEvent', 'SubmitEvent', 'ToggleEvent', 'TouchEvent', 'ClipboardEvent', 'StorageEvent'].forEach(function (n) { eventClass(n, 'Event', plain, n === 'MessageEvent' ? { data: null, origin: '', source: null } : {}); });
    if (!win.EventTarget) {
      win.EventTarget = function () { lo.events(this); };
    }
    /* Listener options are an object today, but a truthy "capture" to IE. Listeners may also be {once:true} or {signal}. */
    [win, doc, N].forEach(function (target) {
      var add = target.addEventListener, remove = target.removeEventListener;
      def(target, 'addEventListener', function (type, fn, o) {
        if (!fn) return;
        if (!o || typeof o !== 'object') { add.call(this || win, type, fn, !!o); return; }
        var self = this || win, real = fn;
        if (o.once) { real = function (e) { remove.call(self, type, real, !!o.capture); return typeof fn === 'function' ? fn.call(this, e) : fn.handleEvent(e); }; try { fn.__loOnce = real; } catch (x) { } }
        if (o.signal) { if (o.signal.aborted) return; o.signal.addEventListener('abort', function () { remove.call(self, type, real, !!o.capture); }); }
        add.call(self, type, real, !!o.capture);
      });
      def(target, 'removeEventListener', function (type, fn, o) { if (!fn) return; var c = !!(o && typeof o === 'object' ? o.capture : o); remove.call(this || win, type, fn, c); if (fn.__loOnce) remove.call(this || win, type, fn.__loOnce, c); });
    });

    lo.proxy(win);
    lo.regex(win);
    lo.functions(win, function (code) { var result = null; send('js', code, function (r) { result = r; }, true); return result; });

    /* DOM */
    var matches = E.matches || E.msMatchesSelector;
    def(E, 'matches', function (s) { try { return matches.call(this, s); } catch (e) { return matches.call(this, lo.soften(s)); } });
    [doc, E, win.DocumentFragment && DocumentFragment.prototype].forEach(function (t) {
      if (!t) return;
      ['querySelector', 'querySelectorAll'].forEach(function (name) {
        var old = t[name];
        def(t, name, function (s) { try { return old.call(this, s); } catch (e) { return old.call(this, lo.soften(s)); } });
      });
      missing(t, 'append', function () { this.appendChild(nodes(arguments)); });
      missing(t, 'prepend', function () { this.insertBefore(nodes(arguments), this.firstChild); });
      missing(t, 'replaceChildren', function () { while (this.firstChild) this.removeChild(this.firstChild); this.appendChild(nodes(arguments)); });
      if (!('children' in t)) getter(t, 'children', function () { return Array.prototype.filter.call(this.childNodes, function (n) { return n.nodeType === 1; }); });
      if (!('firstElementChild' in t)) getter(t, 'firstElementChild', function () { return this.children[0] || null; });
    });
    function nodes(list) { var f = doc.createDocumentFragment(); Array.prototype.forEach.call(list, function (x) { f.appendChild(x instanceof Node ? x : doc.createTextNode(String(x))); }); return f; }
    [E, win.CharacterData && CharacterData.prototype].forEach(function (t) {
      if (!t) return;
      missing(t, 'before', function () { if (this.parentNode) this.parentNode.insertBefore(nodes(arguments), this); });
      missing(t, 'after', function () { if (this.parentNode) this.parentNode.insertBefore(nodes(arguments), this.nextSibling); });
      missing(t, 'replaceWith', function () { if (this.parentNode) this.parentNode.replaceChild(nodes(arguments), this); });
      def(t, 'remove', function () { if (this.parentNode) this.parentNode.removeChild(this); });
    });
    missing(E, 'closest', function (s) { var n = this; while (n && n.nodeType === 1) { if (n.matches(s)) return n; n = n.parentNode; } return null; });
    missing(E, 'toggleAttribute', function (n, force) { var on = force === undefined ? !this.hasAttribute(n) : !!force; if (on) this.setAttribute(n, ''); else this.removeAttribute(n); return on; });
    missing(E, 'getAttributeNames', function () { return Array.prototype.map.call(this.attributes, function (a) { return a.name; }); });
    missing(E, 'insertAdjacentElement', function (where, el) { var f = this; if (where === 'beforebegin') f.parentNode.insertBefore(el, f); else if (where === 'afterbegin') f.insertBefore(el, f.firstChild); else if (where === 'beforeend') f.appendChild(el); else f.parentNode.insertBefore(el, f.nextSibling); return el; });
    missing(E, 'animate', function (frames, options) { var a = lo.events({ playState: 'finished', cancel: function () { }, finish: function () { }, play: function () { }, pause: function () { }, finished: Promise.resolve(), currentTime: 0, effect: null }); native.setTimeout.call(win, function () { a.dispatchEvent({ type: 'finish' }); }, 16); return a; });
    missing(E, 'getAnimations', function () { return []; });
    missing(E, 'attachShadow', function () { throw new Error('NotSupportedError'); });
    missing(E, 'setPointerCapture', function () { });
    missing(E, 'checkVisibility', function () { return !!(this.offsetWidth || this.offsetHeight); });
    if (!('isConnected' in N)) getter(N, 'isConnected', function () { return doc.documentElement === this || doc === this || doc.documentElement.contains(this); });
    missing(N, 'getRootNode', function () { var n = this; while (n.parentNode) n = n.parentNode; return n; });
    def(doc, 'contains', function (n) { return n === doc || doc.documentElement.contains(n); });
    missing(doc, 'scrollingElement', doc.documentElement);
    var running = null;
    lo.run = function (path) {
      running = null;
      if (!path) return;
      var all = doc.getElementsByTagName('script');
      for (var i = all.length - 1; i >= 0 && !running; i--) if ((native.getAttribute.call(all[i], 'src') || '').indexOf(path) >= 0) running = all[i];
      native.setTimeout.call(win, function () { running = null; }, 0);
    };
    if (!('currentScript' in doc)) getter(doc, 'currentScript', function () {
      if (running) return running;
      var list = doc.getElementsByTagName('script'), i;
      if (doc.readyState === 'loading') return list[list.length - 1] || null;
      for (i = list.length - 1; i >= 0; i--) if (list[i].readyState === 'interactive') return list[i];
      return null;
    });
    /* The old engine insists on all arguments and wants the filter to be a function. */
    ['createTreeWalker', 'createNodeIterator'].forEach(function (name) {
      var create = doc[name];
      def(doc, name, function (root, what, filter) {
        return create.call(doc, root, what === undefined || what === null ? -1 : what, filter && typeof filter === 'object' ? function (n) { return filter.acceptNode(n); } : filter || null, false);
      });
    });
    var importNode = doc.importNode, cloneNode = N.cloneNode;
    def(doc, 'importNode', function (n, deep) { return importNode.call(doc, n, !!deep); });
    missing(doc, 'fonts', lo.events({ ready: Promise.resolve(), status: 'loaded', load: function () { return Promise.resolve([]); }, check: function () { return true; }, add: function () { }, forEach: function () { } }));
    missing(doc, 'hasStorageAccess', function () { return Promise.resolve(true); });
    getter(doc, 'visibilityState', function () { return 'visible'; });
    missing(doc, 'adoptedStyleSheets', []);

    /* <template> */
    if (!('content' in doc.createElement('template'))) {
      var Unknown = win.HTMLUnknownElement ? HTMLUnknownElement.prototype : HTMLElement.prototype;
      var inner = accessor(HTMLElement.prototype, 'innerHTML') || accessor(E, 'innerHTML');
      /* The app sends the content of templates as text in a script, see Page.Pack. */
      var unpack = function (s) { return s.replace(/&lt;/g, '<').replace(/&amp;/g, '&'); };
      var unpackAll = function (s) { return s.indexOf('"lo/t"') < 0 ? s : s.replace(/<script type="lo\/t">([^<]*)<\/script>/g, function (_, x) { return unpackAll(unpack(x)); }); };
      var packed = function (t) { var c = t.firstChild; return c && c.nodeName === 'SCRIPT' && c.getAttribute('type') === 'lo/t' ? unpack(c.textContent) : null; };
      var fragment = function (html) {
        /* Table parts vanish when parsed inside a div. */
        var tag = (/^\s*(?:<!--[\s\S]*?-->\s*)*<([a-z]+)/i.exec(html) || [0, ''])[1].toLowerCase(), wrap = { tr: ['<table><tbody>', 2], td: ['<table><tbody><tr>', 3], th: ['<table><tbody><tr>', 3], tbody: ['<table>', 1], thead: ['<table>', 1], option: ['<select>', 1], col: ['<table><colgroup>', 2] }[tag];
        var d = doc.implementation.createHTMLDocument('').createElement('div'), f = doc.createDocumentFragment();
        inner.set.call(d, wrap ? wrap[0] + html : html);
        for (var i = 0; wrap && i < wrap[1]; i++) d = d.firstChild || d;
        while (d.firstChild) f.appendChild(doc.adoptNode(d.firstChild));
        return f;
      };
      getter(Unknown, 'content', function () {
        if (this.nodeName !== 'TEMPLATE') return undefined;
        if (!this.__loContent) {
          var html = packed(this);
          if (html !== null) { this.removeChild(this.firstChild); this.__loContent = fragment(html); }
          else { this.__loContent = doc.createDocumentFragment(); while (this.firstChild) this.__loContent.appendChild(this.firstChild); }
        }
        return this.__loContent;
      });
      if (inner) {
        getter(HTMLElement.prototype, 'innerHTML', function () { return unpackAll(inner.get.call(this)); }, inner.set);
        if (Unknown !== HTMLElement.prototype) getter(Unknown, 'innerHTML', function () {
          if (this.nodeName !== 'TEMPLATE' || !this.__loContent) return unpackAll(inner.get.call(this));
          var d = doc.createElement('div'); d.appendChild(this.__loContent.cloneNode(true)); return unpackAll(inner.get.call(d));
        }, function (html) {
          if (this.nodeName !== 'TEMPLATE') { inner.set.call(this, html); return; }
          this.__loContent = fragment(html);
        });
      }
      def(N, 'cloneNode', function (deep) {
        var copy = cloneNode.call(this, !!deep);
        if (deep) {
          if (this.__loContent) copy.__loContent = this.__loContent.cloneNode(true);
          else if (this.querySelectorAll) {
            var a = this.querySelectorAll('template');
            if (a.length) { var b = copy.querySelectorAll('template'); for (var i = 0; i < a.length; i++) if (a[i].__loContent) b[i].__loContent = a[i].__loContent.cloneNode(true); }
          }
        }
        return copy;
      });
    }
    else if (cloneNode.length) def(N, 'cloneNode', function (deep) { return cloneNode.call(this, !!deep); });

    ['Template', 'Dialog', 'Details', 'Slot', 'Output', 'Picture', 'Time', 'Data', 'Meter'].forEach(function (n) {
      n = 'HTML' + n + 'Element';
      if (win[n]) return;
      var type = function () { throw new TypeError('Illegal constructor'); };
      type.prototype = Object.create(HTMLElement.prototype);
      win[n] = type;
    });

    /* <dialog> */
    if (!('showModal' in doc.createElement('dialog'))) {
      var P = win.HTMLUnknownElement ? HTMLUnknownElement.prototype : HTMLElement.prototype;
      def(P, 'show', function () { this.setAttribute('open', ''); });
      def(P, 'showModal', function () { this.setAttribute('open', ''); this.style.position = 'fixed'; this.style.zIndex = 99999; this.style.top = '10%'; this.style.left = '5%'; this.style.right = '5%'; });
      def(P, 'close', function (v) { if (!this.hasAttribute('open')) return; this.removeAttribute('open'); this.returnValue = v; this.dispatchEvent(new Event('close')); });
    }

    /* classList: several names at once, force argument, SVG elements */
    var probe = doc.createElement('i');
    probe.classList.add('a', 'b');
    if (!probe.classList.contains('b')) ['add', 'remove'].forEach(function (n) { var old = DOMTokenList.prototype[n]; def(DOMTokenList.prototype, n, function () { for (var i = 0; i < arguments.length; i++) if (arguments[i]) old.call(this, arguments[i]); }); });
    probe.classList.toggle('c', false);
    if (probe.classList.contains('c')) { def(DOMTokenList.prototype, 'toggle', function (t, force) { var on = force === undefined ? !this.contains(t) : !!force; if (on) this.add(t); else this.remove(t); return on; }); }
    missing(DOMTokenList.prototype, 'replace', function (a, b) { if (!this.contains(a)) return false; this.remove(a); this.add(b); return true; });
    if (win.SVGElement && !('classList' in SVGElement.prototype)) {
      getter(SVGElement.prototype, 'classList', function () {
        var el = this;
        function list() { return (el.getAttribute('class') || '').split(/\s+/).filter(Boolean); }
        function write(l) { el.setAttribute('class', l.join(' ')); }
        return {
          contains: function (c) { return list().indexOf(c) >= 0; }, add: function () { var l = list(); Array.prototype.forEach.call(arguments, function (c) { if (l.indexOf(c) < 0) l.push(c); }); write(l); },
          remove: function () { var a = Array.prototype.slice.call(arguments); write(list().filter(function (c) { return a.indexOf(c) < 0; })); },
          toggle: function (c, f) { var on = f === undefined ? !this.contains(c) : f; if (on) this.add(c); else this.remove(c); return on; }, forEach: function (fn) { list().forEach(fn); }
        };
      });
      getter(SVGElement.prototype, 'children', function () { return Array.prototype.filter.call(this.childNodes, function (n) { return n.nodeType === 1; }); });
    }
    if (win.SVGElement && !('dataset' in SVGElement.prototype)) getter(SVGElement.prototype, 'dataset', function () { var d = {}, el = this; Array.prototype.forEach.call(this.attributes, function (a) { if (a.name.indexOf('data-') === 0) d[a.name.slice(5).replace(/-(.)/g, function (_, c) { return c.toUpperCase(); })] = a.value; }); return d; });

    /* Style: custom properties set by scripts have no effect here, but must not throw */
    var setProperty = CSSStyleDeclaration.prototype.setProperty;
    def(CSSStyleDeclaration.prototype, 'setProperty', function (n, v, p) { if (String(n).indexOf('--') === 0) { (this.__loVars = this.__loVars || {})[n] = String(v); return; } try { setProperty.call(this, n, v === null || v === undefined ? '' : v, p || ''); } catch (e) { } });
    var getProperty = CSSStyleDeclaration.prototype.getPropertyValue;
    def(CSSStyleDeclaration.prototype, 'getPropertyValue', function (n) { return String(n).indexOf('--') === 0 ? (this.__loVars && this.__loVars[n]) || '' : getProperty.call(this, n) || ''; });
    var insertRule = win.CSSStyleSheet && CSSStyleSheet.prototype.insertRule;
    if (insertRule) def(CSSStyleSheet.prototype, 'insertRule', function (rule, i) { try { return insertRule.call(this, rule, i || 0); } catch (e) { try { insertRule.call(this, 'lo-x{}', i || 0); } catch (e2) { } return i || 0; } });
    missing(win, 'ShadowRoot', function () { throw new TypeError('Illegal constructor'); });
    if (!win.CSS) win.CSS = {};
    /* What the app itself takes care of counts as supported. */
    var supports = function (name, value) {
      if (value === undefined) {
        var text = String(name).trim(), depth = 0, parts = [], from = 0, some = false, m;
        for (var i = 0; i < text.length; i++) {
          var c = text.charAt(i);
          if (c === '(') depth++;
          else if (c === ')') depth--;
          else if (depth === 0 && (m = /^\s(and|or)\s/i.exec(text.slice(i, i + 5)))) { parts.push(text.slice(from, i)); from = i + m[0].length; some = /or/i.test(m[1]); i = from - 1; }
        }
        if (parts.length) return parts.concat(text.slice(from))[some ? 'some' : 'every'](function (t) { return supports(t); });
        if ((m = /^not\s+([^]*)$/i.exec(text))) return !supports(m[1]);
        if (/^selector\(/i.test(text)) return !/:has|::part|::slotted/.test(text);
        if ((m = /^\(([^]*)\)$/.exec(text))) return supports(m[1]);
        return (m = /^([\w-]+)\s*:\s*([^]*)$/.exec(text)) ? supports(m[1], m[2]) : false;
      }
      if (String(name).indexOf('--') === 0 || String(value).indexOf('var(') >= 0) return true;
      try { var s = doc.createElement('i').style; setProperty.call(s, name, value, ''); return !!getProperty.call(s, name); } catch (e) { return false; }
    };
    missing(win.CSS, 'supports', supports);
    missing(win.CSS, 'escape', function (s) { return String(s).replace(/[^\w\-\u0080-\uFFFF]/g, '\\$&').replace(/^(-?)(\d)/, '$1\\3$2 '); });
    var media = win.matchMedia;
    def(win, 'matchMedia', function (q) {
      q = String(q);
      var fixed = q.replace(/\(\s*width\s*>=?\s*([^)]+)\)/g, '(min-width:$1)').replace(/\(\s*width\s*<=?\s*([^)]+)\)/g, '(max-width:$1)'), m;
      if (/prefers|hover|pointer|display-mode|forced-colors/.test(q)) m = { matches: /light|no-preference|hover:\s*none|coarse|mode:\s*browser/.test(q), media: q };
      else { try { m = media.call(win, fixed); } catch (e) { m = { matches: false, media: q }; } }
      return lo.events({ matches: m.matches, media: q, onchange: null, addListener: function (fn) { if (m.addListener) m.addListener(fn); }, removeListener: function (fn) { if (m.removeListener) m.removeListener(fn); } });
    });

    /* Scrolling with an options object */
    ['scrollTo', 'scrollBy', 'scroll'].forEach(function (n) {
      var old = win[n];
      def(win, n, function (x, y) { if (x && typeof x === 'object') { y = x.top; x = x.left; if (n !== 'scrollBy') { if (x === undefined) x = win.pageXOffset; if (y === undefined) y = win.pageYOffset; } } old.call(win, +x || 0, +y || 0); });
      def(E, n, function (x, y) { if (x && typeof x === 'object') { y = x.top; x = x.left; } var by = n === 'scrollBy'; if (x !== undefined) this.scrollLeft = (by ? this.scrollLeft : 0) + x; if (y !== undefined) this.scrollTop = (by ? this.scrollTop : 0) + y; });
    });
    var into = E.scrollIntoView;
    def(E, 'scrollIntoView', function (o) { into.call(this, o === undefined ? true : typeof o === 'object' ? o.block !== 'end' : !!o); });
    getter(win, 'scrollX', function () { return win.pageXOffset; });
    getter(win, 'scrollY', function () { return win.pageYOffset; });
    var fm = HTMLElement.prototype.focus;
    def(HTMLElement.prototype, 'focus', function () { try { fm.call(this); } catch (e) { } });

    /* Timing, workers, observers */
    missing(win, 'requestIdleCallback', function (fn) { return native.setTimeout.call(win, function () { fn({ didTimeout: false, timeRemaining: function () { return 20; } }); }, 60); });
    missing(win, 'cancelIdleCallback', function (id) { clearTimeout(id); });
    ['mark', 'measure', 'clearMarks', 'clearMeasures'].forEach(function (n) { if (win.performance) missing(performance, n, function () { return {}; }); });
    if (win.performance) { missing(performance, 'timeOrigin', Date.now()); missing(performance, 'getEntriesByName', function () { return []; }); missing(performance, 'getEntriesByType', function () { return []; }); }
    missing(win, 'PerformanceObserver', (function () { function P() { } P.prototype.observe = P.prototype.disconnect = function () { }; P.prototype.takeRecords = function () { return []; }; P.supportedEntryTypes = []; return P; })());
    missing(win, 'BroadcastChannel', function () { lo.events(this); this.postMessage = this.close = function () { }; });
    missing(win, 'ReportingObserver', function () { this.observe = this.disconnect = function () { }; });
    if (!win.AbortController) {
      var AbortSignal = function () { lo.events(this); this.aborted = false; this.reason = undefined; };
      AbortSignal.prototype.throwIfAborted = function () { if (this.aborted) throw this.reason; };
      AbortSignal.timeout = function (ms) { var c = new win.AbortController(); native.setTimeout.call(win, function () { c.abort(); }, ms); return c.signal; };
      AbortSignal.any = function (list) { var c = new win.AbortController(); list.forEach(function (s) { if (s.aborted) c.abort(s.reason); else s.addEventListener('abort', function () { c.abort(s.reason); }); }); return c.signal; };
      win.AbortSignal = AbortSignal;
      win.AbortController = function () { this.signal = new AbortSignal(); };
      win.AbortController.prototype.abort = function (reason) { var s = this.signal; if (s.aborted) return; s.aborted = true; if (reason === undefined) { reason = new Error('The operation was aborted.'); reason.name = 'AbortError'; } s.reason = reason; s.dispatchEvent({ type: 'abort' }); };
    }
    if (!win.TextEncoder) {
      win.TextEncoder = function () { this.encoding = 'utf-8'; };
      win.TextEncoder.prototype.encode = function (s) { var b = utf8(s === undefined ? '' : String(s)), a = new Uint8Array(b.length); for (var i = 0; i < b.length; i++) a[i] = b.charCodeAt(i); return a; };
      win.TextDecoder = function (label) { this.encoding = (label || 'utf-8').toLowerCase(); this.fatal = this.ignoreBOM = false; this._rest = ''; };
      win.TextDecoder.prototype.decode = function (b, o) {
        var s = this._rest + (b ? bytesToBinary(new Uint8Array(b.buffer || b, b.byteOffset || 0, b.byteLength)) : ''), cut;
        this._rest = '';
        if (!/^utf-?8$/.test(this.encoding)) return s;
        /* A character may be split between two pieces. */
        if (o && o.stream && (cut = /[\xC0-\xFF][\x80-\xBF]{0,2}$/.exec(s)) && cut[0].length < (cut[0] < '\xE0' ? 2 : cut[0] < '\xF0' ? 3 : 4)) { this._rest = cut[0]; s = s.slice(0, cut.index); }
        try { return decodeURIComponent(escape(s)); } catch (e) { return s; }
      };
      if (win.TransformStream) ['TextDecoderStream', 'TextEncoderStream'].forEach(function (name) {
        win[name] = function (label) {
          var coder = name === 'TextDecoderStream' ? new TextDecoder(label) : new TextEncoder();
          var t = new TransformStream(coder.decode ? { transform: function (b, c) { var s = coder.decode(b, { stream: true }); if (s) c.enqueue(s); }, flush: function (c) { var s = coder.decode(); if (s) c.enqueue(s); } } : { transform: function (s, c) { c.enqueue(coder.encode(s)); } });
          this.readable = t.readable; this.writable = t.writable; this.encoding = coder.encoding;
        };
      });
    }
    var OldWorker = win.Worker;
    if (OldWorker) def(win, 'Worker', function (url) { return new OldWorker(/^(blob|data):/i.test(url) ? url : map('s', url, 'js')); });

    /* Text formatting with options IE does not know must not stop the page */
    if (win.Intl) {
      missing(Intl, 'PluralRules', (function () { function P() { } P.prototype.select = function (n) { return n === 1 ? 'one' : 'other'; }; P.prototype.resolvedOptions = function () { return { locale: 'de', pluralCategories: ['one', 'other'] }; }; P.supportedLocalesOf = function () { return []; }; return P; })());
      missing(Intl, 'RelativeTimeFormat', (function () {
        var names = { second: ['Sekunde', 'Sekunden'], minute: ['Minute', 'Minuten'], hour: ['Stunde', 'Stunden'], day: ['Tag', 'Tagen'], week: ['Woche', 'Wochen'], month: ['Monat', 'Monaten'], quarter: ['Quartal', 'Quartalen'], year: ['Jahr', 'Jahren'] };
        function R() { } R.prototype.format = function (n, unit) { var u = names[String(unit).replace(/s$/, '')] || [unit, unit], a = Math.abs(n); return (n < 0 ? 'vor ' : 'in ') + a + ' ' + u[a === 1 ? 0 : 1]; };
        R.prototype.formatToParts = function (n, u) { return [{ type: 'literal', value: this.format(n, u) }]; }; R.supportedLocalesOf = function () { return []; }; return R;
      })());
      missing(Intl, 'ListFormat', (function () { function L() { } L.prototype.format = function (l) { l = Array.from(l); return l.length < 2 ? l.join('') : l.slice(0, -1).join(', ') + ' und ' + l[l.length - 1]; }; return L; })());
      missing(Intl, 'getCanonicalLocales', function (l) { return [].concat(l || []); });
      var OldNumber = Intl.NumberFormat;
      var NewNumber = function (l, o) { try { return new OldNumber(l, o); } catch (e) { try { return new OldNumber(l); } catch (e2) { return new OldNumber(); } } };
      NewNumber.prototype = OldNumber.prototype; NewNumber.supportedLocalesOf = OldNumber.supportedLocalesOf;
      def(Intl, 'NumberFormat', NewNumber);
      missing(OldNumber.prototype, 'formatToParts', function (v) {
        var o = this.resolvedOptions(), point = new NewNumber(o.locale).format(1.5).charAt(1), fraction = false;
        return (this.format(v).match(/\d+|[.,’'\u00a0\u202f ](?=\d)|[^\d]+?(?=\d|[.,’'\u00a0\u202f ]\d|$)/g) || []).map(function (t) {
          if (/\d/.test(t)) return { type: fraction ? 'fraction' : 'integer', value: t };
          if (t === point) { fraction = true; return { type: 'decimal', value: t }; }
          return { type: /^[.,’'\u00a0\u202f ]$/.test(t) ? fraction ? 'literal' : 'group' : /^[-−]$/.test(t) ? 'minusSign' : t.indexOf('%') >= 0 ? 'percentSign' : o.style === 'currency' ? 'currency' : 'literal', value: t };
        });
      });
      missing(OldNumber.prototype, 'formatRange', function (a, b) { return this.format(a) + ' – ' + this.format(b); });
      dates(Intl.DateTimeFormat);
    }
    missing(win, 'BigInt', (function () { function B(v) { return Math.floor(Number(v)); } B.asUintN = function (n, v) { return v; }; B.asIntN = function (n, v) { return v; }; return B; })());
    missing(win, 'DOMRect', function (x, y, w, h) { this.x = this.left = x || 0; this.y = this.top = y || 0; this.width = w || 0; this.height = h || 0; this.right = this.x + this.width; this.bottom = this.y + this.height; });
    var post = win.postMessage;
    def(win, 'postMessage', function (m, target, ports) { if (target && typeof target === 'object' && !Array.isArray(target)) { ports = target.transfer; } return ports && ports.length ? post.call(win, m, '*', ports) : post.call(win, m, '*'); });

    /* What blocked advertising scripts would have defined */
    var nothing = function () { return undefined; };
    win.googletag = win.googletag || { cmd: [], apiReady: false };
    win.dataLayer = win.dataLayer || [];
    win.gtag = win.gtag || nothing;
    win.ga = win.ga || nothing;
    win.fbq = win.fbq || nothing;
  }
})();
