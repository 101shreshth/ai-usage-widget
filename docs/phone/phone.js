// Reads the figures the PC widget sent, unlocks them with the key from the QR code, and draws them. What the user taps goes
// back to the PC the same way. In the Android app, the app does both, and this only draws.
// Nothing from the message is ever used as HTML. How it works: docs/phone.md
'use strict';
{
  // Browsers from before 2022, such as on a phone that gets no updates any more.
  if (!Element.prototype.replaceChildren) Element.prototype.replaceChildren = function (...all) { this.textContent = ''; this.append(...all); };
  if (!AbortSignal.timeout) AbortSignal.timeout = ms => { const c = new AbortController(); setTimeout(() => c.abort(), ms); return c.signal; };
  const isTest = ['localhost', '127.0.0.1'].includes(location.hostname);
  const relay = isTest ? location.origin + '/ntfy.sh/' : 'https://ntfy.sh/';
  const isApple = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  const isApp = location.hostname === 'appassets.androidplatform.net'; // the Android app shows a copy of this page: android/
  const app = isApp ? window.app : null, isAndroid = !isApp && /Android/.test(navigator.userAgent), project = 'https://github.com/101shreshth/ai-usage-widget/';
  const isInstalled = navigator.standalone === true || matchMedia('(display-mode: standalone)').matches;
  const byId = id => document.getElementById(id), main = byId('main');
  const jump = document.createElement('nav'); // not in index.html: a browser may still have an older one
  jump.id = 'jump'; jump.hidden = true; jump.setAttribute('aria-label', 'Parts of this page'); main.after(jump);
  const kept = { get: k => { try { return localStorage.getItem('ai-usage-' + k); } catch { return null; } },
    set: (k, v) => { try { v === null ? localStorage.removeItem('ai-usage-' + k) : localStorage.setItem('ai-usage-' + k, v); return true; } catch { return false; } } };

  // ---- the key ----
  let key = null, data = null, problem = null, phone = {}, days = Number(kept.get('days')) || 1, period = kept.get('period') || 'month', picked = {};
  const scanned = () => (/^#([A-Za-z0-9_-]{22})$/.exec(location.hash) || [])[1];
  function takeKey() {
    if (app) return takeLast();
    const fresh = scanned();
    if (fresh && fresh !== kept.get('key')) { kept.set('key', fresh); kept.set('last', null); data = null; }
    key = fresh || kept.get('key');
    // An iPhone keeps the whole address for the home screen and gives that page its own empty storage, so there the key must stay in it.
    if (fresh && !isApple && kept.get('key') === fresh) history.replaceState(null, '', location.pathname + location.search);
    if (isApple && !isInstalled && key && !fresh) history.replaceState(history.state, '', '#' + key);
    try { data = JSON.parse(kept.get('last')); } catch { data = null; }
  }
  /** In the app: the figures and the state of the line, as the app has them. */
  function takeLast() {
    try { phone = JSON.parse(app.state()); data = JSON.parse(app.last()); } catch { data = null; }
    key = phone.hasKey || null;
    if (phone.problem) problem = phone.problem;
  }
  const bytes = text => Uint8Array.from(atob(text.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
  async function derive(use, length) {
    const base = await crypto.subtle.importKey('raw', bytes(key + '=='), 'HKDF', false, ['deriveBits']);
    return new Uint8Array(await crypto.subtle.deriveBits({ name: 'HKDF', hash: 'SHA-256', salt: new Uint8Array(), info: new TextEncoder().encode(use) }, base, length * 8));
  }
  const aesOf = async (use, what) => crypto.subtle.importKey('raw', await derive(use, 32), 'AES-GCM', false, [what]);
  async function unlock(text) {
    const all = bytes(text), aes = await aesOf('figures', 'decrypt');
    const small = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: all.slice(0, 12) }, aes, all.slice(12));
    return JSON.parse(await new Response(new Blob([small]).stream().pipeThrough(new DecompressionStream('gzip'))).text());
  }
  async function lock(o) {
    const small = await new Response(new Blob([JSON.stringify(o)]).stream().pipeThrough(new CompressionStream('gzip'))).arrayBuffer(), iv = crypto.getRandomValues(new Uint8Array(12));
    return btoa(String.fromCharCode(...iv, ...new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, await aesOf('asks', 'encrypt'), small))));
  }

  // ---- getting the figures ----
  let isBusy = false, live = null;
  const topic = async use => 'aiu' + [...await derive(use || 'topic', 16)].map(b => b.toString(16).padStart(2, '0')).join('');
  /** True when a message held newer figures. Anyone could send to the address, but only the PC has the key. What doesn't open isn't from the PC. */
  async function take(message, used) {
    let fresh;
    try { fresh = await unlock(message.message); } catch { return false; }
    if (used !== key || fresh.version !== 1 || (data && fresh.at <= data.at)) return false;
    data = fresh;
    kept.set('last', JSON.stringify(data));
    hear();
    keepPush();
    return true;
  }
  /** While the page is open, what the PC sends comes at once, so that the steps of a task move as they happen. */
  async function listen() {
    live?.close();
    live = null;
    if (app || !key || document.hidden) return;
    const used = key, source = new EventSource(relay + await topic() + '/sse?since=latest');
    if (live || used !== key || document.hidden) return source.close();
    live = source;
    source.onmessage = async e => { let m; try { m = JSON.parse(e.data); } catch { return; } if (m.event === 'message' && await take(m, used)) { problem = null; draw(); } };
  }
  async function load() {
    if (app) { app.look(); return draw(); }
    if (!key || isBusy) return draw();
    isBusy = byId('again').disabled = true;
    const used = key;
    try {
      const res = await fetch(relay + await topic() + '/json?poll=1&since=latest', { cache: 'no-store', signal: AbortSignal.timeout(15000) });
      if (!res.ok) throw new Error('status ' + res.status);
      const messages = (await res.text()).split('\n').filter(Boolean).map(line => JSON.parse(line)).filter(m => m.event === 'message');
      problem = null;
      for (const m of messages) await take(m, used);
    } catch { problem = navigator.onLine === false ? 'This phone is offline.' : 'Couldn’t look for new figures.'; }
    isBusy = byId('again').disabled = false;
    draw();
  }

  // ---- asking the PC ----
  const asked = new Map(); // what is on its way, by the name under which the PC answers
  let said = null, askedAt = 0, signing = null, signedIn = null; // signing(wrong) is called when a sign-in on this phone ended
  const LOST = 'That didn’t reach your PC. Check this phone’s connection and try again.';
  /** Sends what was tapped. end(wrong) is called when the PC has done it, or says why not. */
  async function ask(what, o, end) {
    let id, wrong = null;
    if (app) { id = app.ask(JSON.stringify(o)); if (id[0] === '!') wrong = id; }
    else try {
      id = btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(9)))).replace(/\+/g, '-').replace(/\//g, '_');
      const res = await fetch(relay + await topic('asks-topic') + '?firebase=no', { method: 'POST', body: await lock({ ...o, id, at: new Date().toISOString() }), signal: AbortSignal.timeout(15000) });
      if (!res.ok) wrong = '!';
    } catch { wrong = '!'; }
    if (wrong) { said = wrong === '!wifi' ? 'To send a key, this phone has to be on the same Wi-Fi as your PC.' : LOST; end?.(said); return draw(); }
    const one = { what, service: o.service, end, isLate: false };
    asked.set(id, one);
    said = null;
    setTimeout(() => { if (asked.get(id) === one) { one.isLate = true; end?.('Your PC hasn’t answered. It may be off.'); draw(); } }, 3e4);
    setTimeout(() => asked.delete(id), 6e5);
    draw();
    hear();
  }
  /** Looks for the PC's answers among the newest figures. */
  function hear() {
    if (!phone.signedIn) signedIn = null;
    else if (phone.signedIn !== signedIn) {
      signedIn = phone.signedIn;
      if (signedIn[0] === '!') signing?.(signedIn.slice(1)); else asked.set(signedIn, { what: 'sign-in', end: wrong => signing?.(wrong), isLate: false });
    }
    for (const { id, wrong, open } of data?.heard || []) {
      const one = asked.get(id);
      if (!one) continue;
      asked.delete(id);
      if (wrong) said = wrong;
      one.end?.(wrong || null, open);
    }
  }

  // ---- notifications ----
  // In the app, the app does this. Here the browser's maker passes them on, for an iPhone Apple, and can't read them.
  const canPush = !isApp && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  let isPushing = false, hasLooked = false;
  const pushId = async to => btoa(String.fromCharCode(...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(to.endpoint))).slice(0, 6))).replace(/\+/g, '-').replace(/\//g, '_');
  const text64 = b => btoa(String.fromCharCode(...new Uint8Array(b))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  const pushLevel = () => canPush && Notification.permission === 'granted' && kept.get('push') || 'off';
  /** 'off', 'needs' for what needs the user, or 'steps' for each step too. */
  async function setPush(level) {
    // A browser only asks the user right after a tap, so this comes first.
    const may = level === 'off' ? null : Notification.requestPermission();
    isPushing = true;
    said = null;
    draw();
    const end = wrong => { isPushing = false; if (!wrong) kept.set('push', level === 'off' ? null : level); else said = wrong; draw(); };
    try {
      if (may && await may !== 'granted') return end(isApple ? 'Notifications are off for this page. Turn them on in the iPhone’s Settings, under Notifications, AI usage.' : 'Notifications are off for this page. Allow them in the browser’s settings for this site.');
      const to = await listenFor(level !== 'off');
      if (level === 'off') { if (to) { ask('push', { do: 'push', off: await pushId(to) }); await to.unsubscribe(); } return end(); }
      ask('push', tellOf(to, level), end);
    } catch { end('This browser can’t turn notifications on right now. Try again in a minute.'); }
  }
  const tellOf = (to, level) => ({ do: 'push', endpoint: to.endpoint, p256dh: text64(to.getKey('p256dh')), auth: text64(to.getKey('auth')), steps: level === 'steps' });
  /** The page's own address for notifications. One made for another PC, or before the PC turned this off, is worth nothing. */
  async function listenFor(isWanted) {
    await navigator.serviceWorker.register('push.js');
    const { pushManager } = await navigator.serviceWorker.ready, old = await pushManager.getSubscription();
    if (!isWanted) return old;
    if (old && text64(old.options.applicationServerKey || []) === data.push.key) return old;
    await old?.unsubscribe();
    return pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: bytes(data.push.key + '=') });
  }
  /** Once each time the page opens: does the PC still know this phone? */
  async function keepPush() {
    const level = pushLevel();
    if (hasLooked || isPushing || level === 'off' || !data.push) return;
    hasLooked = true;
    try { const to = await listenFor(true); if (!data.push.to.includes(await pushId(to))) ask('push', tellOf(to, level)); } catch { /* the next time */ }
  }
  /** Who opens the page has seen what they say. */
  async function clearPush() { try { for (const n of await (await navigator.serviceWorker.getRegistration())?.getNotifications() || []) n.close(); } catch { /* they stay */ } }

  const isAsked = (what, service) => [...asked.values()].some(a => a.what === what && a.service === service && !a.isLate);
  /** The button at the top: what has come since, and the PC reads everything again. */
  function again() {
    load();
    if (data && !data.off && (phone.isDirect || Date.now() - askedAt > 6e4)) { askedAt = Date.now(); ask('refresh', { do: 'refresh' }); }
  }
  /** The app couldn't send what was tapped. */
  window.failed = id => { const one = asked.get(id); asked.delete(id); said = LOST; one?.end?.(said); draw(); };
  /** What was tapped on the widget: a service, a part of the page, the settings, or nothing for the top, where the task is. */
  window.reveal = name => {
    if (!sheet.hidden) {
      if (sheet.querySelector('input')) return; // something may be typed there
      addEventListener('popstate', () => reveal(name), { once: true });
      return back();
    }
    if (name === 'Settings') return byId('more').click();
    const one = name && [...main.querySelectorAll('[data-part]')].find(e => e.dataset.part === name);
    if (one) one.scrollIntoView(); else scrollTo(0, 0);
  };
  window.news = () => { const before = data?.at; takeLast(); if (data?.at !== before) problem = phone.problem || null; hear(); draw(); };

  // ---- words ----
  const number = (n, o) => new Intl.NumberFormat(undefined, o).format(n);
  const tokens = n => number(n, { notation: 'compact', maximumFractionDigits: n >= 1e6 ? 1 : 0 });
  const money = n => '$' + number(n, n >= 100 ? { maximumFractionDigits: 0 } : { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const clock = t => new Intl.DateTimeFormat(undefined, { hour: 'numeric', minute: '2-digit' }).format(t);
  const hour = n => new Intl.DateTimeFormat(undefined, { hour: 'numeric' }).format(new Date(2000, 0, 1, n));
  const dayOf = (t, o) => new Intl.DateTimeFormat(undefined, o).format(t);
  const startOf = t => new Date(new Date(t).setHours(0, 0, 0, 0));
  function when(t) {
    const away = Math.round((startOf(t) - startOf(Date.now())) / 864e5);
    return away === 0 ? clock(t) : away === 1 ? 'tomorrow ' + clock(t) : away === -1 ? 'yesterday ' + clock(t) : away > 1 && away < 7 ? dayOf(t, { weekday: 'short' }) + ' ' + clock(t) : dayOf(t, { day: 'numeric', month: 'short' }) + ' ' + clock(t);
  }
  const span = ms => { const m = Math.max(1, Math.floor(ms / 6e4)); return m < 60 ? m + ' min' : m < 1440 ? Math.floor(m / 60) + ' h ' + (m % 60 ? m % 60 + ' min' : '') : Math.floor(m / 1440) + ' days'; };
  const STATES = { low: 'Running low', fast: 'Runs out early', almost: 'Almost used up', out: 'Used up' };

  /** A limit as it is now, which can be after the last message: one whose reset has passed is empty again. */
  function now(l) {
    const t = Date.now(), resets = l.resets ? Date.parse(l.resets) : null, isOver = resets !== null && resets <= t;
    return { ...l, resets, isOver, used: isOver ? 0 : l.used, state: isOver ? null : l.state, runsOut: l.runsOut ? Date.parse(l.runsOut) : null,
      gone: !isOver && resets && l.hours ? Math.min(1, Math.max(0, 1 - (resets - t) / (l.hours * 36e5))) : null };
  }

  // ---- drawing ----
  /** h('p.note', 'text', child…) makes an element. Text always goes in as text. */
  function h(what, ...inside) {
    const [tag, ...classes] = what.split('.'), e = document.createElement(tag);
    if (classes.length) e.className = classes.join(' ');
    e.append(...inside.flat(9).filter(x => x !== null && x !== undefined && x !== false));
    return e;
  }
  const colored = (e, slot) => { e.style.setProperty('--c', Number.isInteger(slot) && slot >= 0 && slot < 8 ? `var(--s${slot})` : 'var(--s)'); return e; };
  const dot = slot => colored(h('span.dot'), slot), part = (name, e) => { e.dataset.part = name; return e; };

  function meter(raw, slot) {
    const l = now(raw), fill = h('i'), bar = h('div.bar', fill);
    fill.style.width = Math.min(100, Math.max(0, l.used)) + '%';
    colored(bar, slot);
    if (l.state) bar.style.setProperty('--c', l.state === 'out' || l.state === 'almost' ? 'var(--crit)' : 'var(--warn)');
    if (l.gone !== null) { const mark = h('u'); mark.style.left = l.gone * 100 + '%'; bar.append(mark); }
    bar.setAttribute('role', 'img');
    bar.setAttribute('aria-label', `${Math.round(l.used)}% used` + (l.gone !== null ? `, ${Math.round(l.gone * 100)}% of the time has passed` : ''));
    const about = l.isOver ? 'Reset. New figures come when your PC sends them.' : [l.detail, l.resets && (l.resets - Date.now() < 864e5 ? 'Resets in ' + span(l.resets - Date.now()) : 'Resets ' + when(l.resets))].filter(Boolean).join('. ');
    return h('div.meter', h('div.pair', h('span', l.name), h('span', h('b', Math.round(l.used) + '%'), ' used')), bar, about && h('p.soft', about));
  }

  function answer() {
    const order = ['low', 'fast', 'almost', 'out'];
    const all = [...data.limits, ...data.services].flatMap(v => v.limits.map(l => now(l))), worst = all.filter(l => l.state && l.head).sort((a, b) => order.indexOf(b.state) - order.indexOf(a.state))[0];
    if (!worst) return all.length ? h('section.answer', h('h2', 'You’re on track'), h('p', 'Nothing is about to run out.')) : null;
    const resets = worst.resets ? when(worst.resets) : null, starts = worst.name === 'Credits' ? 'They start over' : worst.name === 'Monthly budget' ? 'A new month starts' : 'It resets';
    const text = worst.state === 'out' ? (resets ? 'You can go on ' + resets + '.' : 'Nothing is left.')
      : worst.state === 'fast' && worst.runsOut > Date.now() ? `At this speed it is used up ${when(worst.runsOut)}. ${starts} ${resets}.`
      : `${Math.max(1, 100 - Math.round(worst.used))}% is left.` + (resets ? ` ${starts} ${resets}.` : '');
    return h('section.answer.' + (worst.state === 'out' || worst.state === 'almost' ? 'crit' : 'warn'), h('h2', worst.head), h('p', text));
  }

  function provider(v) {
    const order = ['low', 'fast', 'almost', 'out'], state = v.limits.map(l => now(l).state).filter(Boolean).sort((a, b) => order.indexOf(b) - order.indexOf(a))[0];
    return part(v.name, h('section', h('h2', dot(v.slot), v.name, ' ', v.plan && h('small', v.plan), state && h('span.state', STATES[state] || '')),
      v.missing ? h('p.note', 'No limits yet. The widget on your PC says how to turn them on.') : [trouble(v), !v.limits.length && v.value && h('p.meter', h('b', v.value), ' ', h('span.soft', v.unit || '')), v.limits.map(l => meter(l, v.slot))],
      v.code === 'counter' && data.settings && count(v)));
  }

  /** The − and + of a message counter. */
  function count(v) {
    const waits = isAsked('tap', v.id), tap = (text, label, by) => { const b = button(text, () => ask('tap', { do: 'tap', service: v.id, by }), 'round'); b.setAttribute('aria-label', `${label} on ${v.name}`); b.dataset.focus = 'tap' + v.id + by; return b; };
    return h('div.count', tap('−', 'Take one message off', -1), tap('+', 'Count one message', 1), h('span.soft', waits ? 'Counting…' : 'Count a message'));
  }

  /** A choice of a few: [[value, text]…]. */
  function choice(name, items, value, pick) {
    return h('div.picks', items.map(([v, text]) => {
      const b = button(text, () => pick(v));
      b.setAttribute('aria-pressed', v === value);
      b.dataset.focus = name + v;
      return b;
    }));
  }
  function button(text, click, kind) { const b = h('button' + (kind ? '.' + kind : ''), text); b.type = 'button'; b.onclick = click; return b; }

  /** Columns, one for each hour or day, with the services on top of each other. Tapping one shows its figures. */
  function columns(name, series, label, words, ends, isLow) {
    const count = series[0].values.length, sums = Array.from({ length: count }, (_, i) => series.reduce((n, s) => n + s.values[i], 0)), most = Math.max(...sums) || 1, shown = picked[name] ?? null;
    const chart = h('div.chart' + (isLow ? '.low' : ''), sums.map((sum, i) => {
      const b = button(null, () => { picked[name] = shown === i ? null : i; draw(name, i); });
      b.append(...series.map(s => { const part = colored(h('i'), s.slot); part.style.height = s.values[i] / most * 94 + '%'; return s.values[i] > 0 ? part : null; }).filter(Boolean).reverse());
      b.setAttribute('aria-label', `${label(i)}: ${words(sum)}`); b.setAttribute('aria-pressed', i === shown);
      b.dataset.focus = name + i;
      return b;
    }));
    return [chart, h('div.ends', ends.map(e => h('span', e)))];
  }
  const sum = list => list.reduce((a, b) => a + b, 0);
  const keyOf = (series, shown, words) => h('div.key', series.map(s => h('span', dot(s.slot), s.name, h('b', words(shown === null ? sum(s.values) : s.values[shown])))));
  const table = (heads, rows) => rows.length > 0 && h('table', h('thead', h('tr', heads.map(x => h('th', x)))), h('tbody', rows.map(r => h('tr', r.map(x => h('td', x))))));
  /** The name of the day that is i days after the first, which comes as 2026-12-31. */
  const dayAt = (first, i) => dayOf(dateAt(first, i), { weekday: 'short', day: 'numeric', month: 'short' });
  const dateAt = (first, i) => { const [y, m, d] = first.split('-').map(Number); return new Date(y, m - 1, d + i); };

  const KINDS = ['New text it read', 'Text it wrote', 'Saved to read again', 'Read again'];
  function tokenPart() {
    const t = data.tokens;
    if (!t.series.length) return null;
    const period = days === 1 ? t.today : days === 7 ? t.week : t.month, count = days === 1 ? 24 : days, shown = picked.bar ?? null;
    const label = i => days === 1 ? `${hour(i)} to ${hour(i + 1)}` : dayAt(t.firstDay, 30 - days + i), series = t.series.map(s => ({ ...s, values: days === 1 ? s.hours : s.days.slice(-days) }));
    const total = sum(series.map(s => shown === null ? sum(s.values) : s.values[shown]));
    return part('Tokens', h('section', h('h2', 'Tokens'), choice('picks', [[1, 'Today'], [7, '7 days'], [30, '30 days']], days, n => { days = n; picked.bar = null; kept.set('days', n); draw('picks', n); }),
      h('div.sums', h('div', h('b', tokens(total)), h('span.soft', shown === null ? 'tokens' : label(shown))), shown === null && h('div', h('b', money(period.usd)), h('span.soft', 'at API prices'))),
      shown === null && h('p.note', 'What the same use would cost if you paid for each token. This is not a bill.'),
      columns('bar', series, label, n => tokens(n) + ' tokens', days === 1 ? [hour(0), hour(12), hour(24)] : [label(0), label(count - 1)]), keyOf(series, shown, tokens),
      table(['Model', 'Tokens', 'At API prices'], period.models.map(m => [m.name, tokens(m.tokens), m.usd === undefined ? 'no price' : money(m.usd)])),
      period.kinds && table(['Kind', 'Tokens', 'At API prices'], period.kinds.map(([n, usd], i) => [KINDS[i], tokens(n), money(usd)]))));
  }

  /** The money spent with the linked APIs, as they report it. */
  function costPart() {
    const c = data.costs, list = data.services.filter(s => s.kind === 'costs');
    if (!list.length) return null;
    if (!c) return part('API costs', h('section', h('h2', 'API costs'), list.map(service)));
    const last = c.series[0].days.length, today = dateAt(c.firstDay, last - 1), left = period === 'month' ? new Date(today.getFullYear(), today.getMonth() + 1, 0).getDate() - today.getDate() : 0; // the days to come stay empty
    const count = period === 'month' ? today.getDate() + left : period === 'week' ? 7 : 30, shown = picked.cost !== null && picked.cost < count ? picked.cost : null;
    const now = period === 'month' ? c.month : period === 'week' ? c.week : c.days30, series = c.series.map(s => ({ ...s, values: [...s.days.slice(left - count), ...Array(left).fill(0)] })), label = i => dayAt(c.firstDay, last + left - count + i);
    const apart = period === 'month' && c.apart ? c.apart.usd : 0;
    return part('API costs', h('section', h('h2', 'API costs'), choice('costs', [['month', 'This month'], ['week', '7 days'], ['days30', '30 days']], period, p => { period = p; picked.cost = null; kept.set('period', p); draw('costs', p); }),
      h('div.sums', h('div', h('b', money(shown === null ? now.usd + apart : sum(series.map(s => s.values[shown])))), h('span.soft', shown === null ? 'spent' : label(shown)))),
      c.apart && h('p.note', period === 'month' ? `${c.apart.names} only in the total: no daily figures are shared.` : `Without ${c.apart.names}: no daily figures are shared.`),
      columns('cost', series, label, money, [label(0), label(count - 1)]), keyOf(series, shown, money),
      table(c.series.length > 1 ? ['Model', 'Service', 'Spent'] : ['Model', 'Spent'], now.models.map(m => c.series.length > 1 ? [m.name, m.from || '', money(m.usd)] : [m.name, money(m.usd)])), list.map(service)));
  }

  /** Credits, or the budget of an API. */
  function service(s) {
    const name = 'use' + (s.id || s.name), shown = picked[name] ?? null, days = s.uses?.days, count = n => number(n, { maximumFractionDigits: n < 100 ? 1 : 0 });
    const first = days && new Date(startOf(Date.now()).getTime() - 29 * 864e5 + 432e5), iso = first && `${first.getFullYear()}-${first.getMonth() + 1}-${first.getDate()}`;
    return part(s.name, h('div.item', h('div.pair', h('span', dot(s.slot), s.name), s.value && h('span', h('b', s.value), ' ', h('span.soft', s.unit || ''))), trouble(s), s.limits.map(l => meter(l, s.slot)),
      days && h('div.meter', h('div.pair', h('span', shown === null ? 'Used in the last 30 days' : dayAt(iso, shown)), h('b', count(shown === null ? sum(days) : days[shown]))),
        columns(name, [{ ...s, values: days }], i => dayAt(iso, i), n => count(n) + ' credits', [dayAt(iso, 0), 'Today'], true)),
      s.uses && table(['Used for', 'Credits'], s.uses.top.map(u => [u.name, count(u.credits)]))));
  }
  const trouble = s => s.problem ? h('p.trouble', s.problem, s.refused && s.id && data.settings && button('Paste a new key', () => change(s.id), 'link')) : s.needsFix && h('p.note', 'This needs a look in the widget on your PC.');

  function credits() {
    const list = data.services.filter(s => s.kind === 'credits');
    return list.length ? part('Credits', h('section', h('h2', 'Credits'), list.map(service))) : null;
  }

  /** What Claude Code and Codex work on, with the steps of the first. The PC sends it while it happens. */
  const isAtWork = t => t.state === 'works' || t.state === 'asks';
  function taskPart(at) {
    const list = Date.now() - at > 3 * 36e5 ? [] : (data.tasks || []).filter(t => isAtWork(t) || Date.now() - Date.parse(t.last) < 18e5);
    if (!list.length) return null;
    const isOld = Date.now() - at > 35 * 6e4, busy = list.some(isAtWork);
    return h('section', h('h2', busy ? (isOld ? 'Was working on' : 'Working on') : 'Last worked on', isOld && h('span.state', 'as of ' + when(at))), list.map((t, i) => {
      const from = t.from || 0, steps = t.steps || [], now = steps.find(s => s.state === 'now') || steps[t.step - 1 - from];
      const state = t.state === 'asks' ? 'Needs you' : isAtWork(t) ? (t.count ? `Step ${t.step} of ${t.count}` : 'since ' + clock(Date.parse(t.started))) : (t.state === 'paused' ? `Paused at step ${t.step} of ${t.count}, ` : 'Finished ') + when(Date.parse(t.last));
      const bar = isAtWork(t) && t.count > 0 && colored(h('div.parts', Array.from({ length: t.count }, (_, n) => h('i' + (n < from ? '.done' : steps[n - from]?.state ? '.' + (steps[n - from].state === 'done' ? 'done' : 'now') : '')))), t.slot);
      if (bar) { bar.setAttribute('role', 'img'); bar.setAttribute('aria-label', `Step ${t.step} of ${t.count}`); }
      const row = s => { const e = h('li' + (s === now ? '.now' : s.state === 'done' ? '.done' : ''), s.text); if (s === now) e.setAttribute('aria-current', 'step'); return e; };
      const plan = isAtWork(t) && steps.length > 0 && (i === 0 ? colored(h('ol.steps', from > 0 && h('li.done', from + ' earlier'), steps.map(row), t.count > from + steps.length && h('li', t.count - from - steps.length + ' more')), t.slot) : now && h('p.soft', now.text));
      return h('div.item', h('div.pair', h('span', dot(t.slot), h('b', t.title)), h(t.state === 'asks' ? 'span.asks' : 'span.soft', state)), bar, plan, isAtWork(t) && (t.count > 0 || t.doing) && h('p.soft', [t.app, t.doing && t.doing[0].toLowerCase() + t.doing.slice(1), t.count > 0 && 'started ' + when(Date.parse(t.started))].filter(Boolean).join(', ')));
    }), data.moreTasks > 0 && h('p.note', data.moreTasks + ' more on your PC'));
  }

  /** How to get this onto the home screen: the widget on Android, an icon elsewhere. */
  function tip() {
    if (isApp && !phone.isPlaced) return h('section.tip', h('p', h('b', 'See this on your home screen')), button('Add the widget', () => app.add(), 'link'));
    if (isApp) return phone.hasNotes || kept.get('noNotes') ? null : h('section.tip.wide', h('p', h('b', 'Follow the task on your lock screen'), h('br'), h('span.soft', 'Also when it needs you, and what runs out.')),
      h('div', button('Turn on', () => app.notes(true), 'link'), button('Not now', () => { kept.set('noNotes', '1'); draw(); }, 'quiet')));
    if (isInstalled && canPush && data.push && pushLevel() === 'off' && !kept.get('noNotes')) return h('section.tip.wide', h('p', h('b', 'Hear when it needs you'), h('br'), h('span.soft', 'A notification when Claude or Codex waits for you, and before something runs out.')),
      h('div', isPushing ? h('span.soft', 'Turning on…') : button('Turn on', () => setPush('needs'), 'link'), button('Not now', () => { kept.set('noNotes', '1'); draw(); }, 'quiet')));
    if (location.hash !== '#open' && (isInstalled && !isAndroid || kept.get('tip'))) return null;
    const close = button(isAndroid ? 'Not now' : 'Got it', () => { kept.set('tip', '1'); if (location.hash) history.replaceState(null, '', location.pathname); draw(); }, 'quiet');
    if (!isAndroid) return h('section.tip', h('p', h('b', 'Keep this on your home screen'), h('br'), h('span.soft', isApple ? 'Tap Share, then Add to Home Screen. Open it there, and it can also notify you.' : 'Tap ⋮, then Add to Home screen.')), close);
    const get = h('a.main', 'Get the app'), open = h('a', 'Open it'), got = location.hash === '#open' || kept.get('got');
    get.href = project + 'releases/download/v1.4.1/AiUsage-Android.apk';
    get.onclick = () => { kept.set('got', '1'); setTimeout(draw, 800); };
    // Opens the app with the key. A phone without the app goes to the guide instead, and the key stays here.
    open.href = `intent://connect/${key}#Intent;scheme=aiusage;package=aiusage.widget;S.browser_fallback_url=${encodeURIComponent(project + 'blob/v1.4.1/docs/phone.md#android-widget')};end`;
    if (got) { get.className = ''; get.textContent = 'Get it again'; open.className = 'main'; }
    return h('section.tip.wide', h('p', h('b', got ? 'Now connect the app' : 'Get the live widget'), h('br'), h('span.soft', got ? 'Once it is installed, tap Open it. There is nothing to type.' : 'Your tasks and limits on your home screen, and on your lock screen while a task runs. Android asks once whether your browser may install it.')), h('div', got ? [open, get] : [get, open], close));
  }

  function empty(title, text) { return h('div.empty', h('b', title), text); }

  /** The part at the top of the screen. It stays there when something above it gets longer or shorter. */
  const topPart = () => [...main.querySelectorAll('[data-part]')].map(e => ({ name: e.dataset.part, box: e.getBoundingClientRect() })).filter(e => e.box.top < 2 && e.box.bottom > 2).pop();
  function draw(group, n) {
    const age = byId('age'), held = !main.hidden && scrollY > 0 && topPart();
    jump.hidden = true;
    byId('again').hidden = !key;
    byId('more').hidden = !key || !data || !!data.off || !data.settings && !isApp && !isApple && !(canPush && data.push);
    byId('again').classList.toggle('busy', isAsked('refresh'));
    age.textContent = '';
    if (!byId('sheet').hidden) fill?.();
    if (!key) {
      const connect = isApp && h('a.main', 'I have scanned it'), box = empty('Scan the code on your PC', 'Right-click the AI Usage widget, choose Show on your phone, and point this phone’s camera at the code.' + (isApp ? ' If you did that already, connect this app with one tap:' : ''));
      // An iPhone should keep the key with the page on the home screen. Should one not, its user is a tap away all the same.
      if (isApple && isInstalled) box.append(h('p.meter', 'Or open this page in Safari, tap the button at the top right, then Copy the link, and come back here.'), button('Paste the link', () => navigator.clipboard.readText().then(t => { const k = /#([A-Za-z0-9_-]{22})\s*$/.exec(t); if (k) location.hash = k[1]; }, () => {}), 'wide'));
      if (connect) { connect.href = phone.connect; box.append(h('p.meter', connect)); }
      return main.replaceChildren(box);
    }
    if (!data) return main.replaceChildren(empty(problem ? 'No figures yet' : isBusy ? 'Looking for your figures…' : 'Waiting for your PC', problem || 'The figures come when the widget on your PC sends them. Keep the PC on and connected.'));
    if (data.off) return main.replaceChildren(empty('Turned off on your PC', 'To see your figures here again, turn on the Phone page in the widget’s settings and scan the new code.'));
    const at = Date.parse(data.at), old = Date.now() - at;
    const isLive = phone.isDirect;
    age.className = isLive ? 'live' : '';
    age.textContent = isLive ? 'Live' : old < 9e4 ? 'Updated just now' : old < 36e5 ? `Updated ${span(old)} ago` : `Updated ${when(at)}`;
    try {
      const isTipFirst = isAndroid || isApple || isApp && phone.isPlaced, tasks = taskPart(at), isBusyNow = (data.tasks || []).some(isAtWork);
      main.replaceChildren(...[
        problem && h('p.note', problem + (phone.problem ? '' : ' These are the last figures it got.')),
        note(), isTipFirst && tip(),
        !problem && !isLive && old > 75 * 6e4 && h('p.note', `Your PC hasn’t sent anything since ${when(at)}. It may be off.`),
        isBusyNow && tasks, answer(), ...data.limits.map(provider), !isBusyNow && tasks, tokenPart(), credits(), costPart(), !isTipFirst && tip(),
      ].filter(Boolean));
      const parts = ['Tokens', 'Credits', 'API costs'].filter(n => main.querySelector(`[data-part="${n}"]`));
      jump.hidden = !parts.length || !byId('sheet').hidden;
      if (jump.childElementCount !== parts.length + 1) jump.replaceChildren(...['Overview', ...parts].map(n => button(n, () => reveal(n))));
      if (group) main.querySelector(`[data-focus="${group}${n}"]`)?.focus({ preventScroll: true });
      const same = held && [...main.querySelectorAll('[data-part]')].find(e => e.dataset.part === held.name);
      if (same) scrollBy(0, same.getBoundingClientRect().top - held.box.top);
    } catch { main.replaceChildren(empty('This page is out of date', 'Close it and open it again to read what your PC sends now.')); }
  }

  /** What became of the last thing that was tapped, when it didn't simply happen. */
  function note() {
    const late = [...asked.values()].some(a => a.isLate), text = said || (late ? 'Your PC hasn’t answered. It may be off. What you counted or changed is done when it is back on, for up to 12 hours.' : null);
    return text && h('section.tip', h('p', text), button('OK', () => { said = null; for (const [id, a] of asked) if (a.isLate) asked.delete(id); draw(); }, 'link'));
  }

  // ---- settings ----
  const sheet = byId('sheet');
  let stood = 0; // where the figures were scrolled to. The browser would do this by itself, but at a moment of its own
  history.scrollRestoration = 'manual';
  /** A real widget for the iPhone. Apple takes those only from apps, so the free app Scriptable shows it: see iphone-widget.js. */
  let widgetText = null, hasWidget = false;
  async function readyWidget() {
    if (!isApple || widgetText) return;
    try { const res = await fetch('iphone-widget.js'); if (res.ok) widgetText = await res.text(); } catch { /* the next time */ }
    fill?.();
  }
  function widgetPart() {
    const to = (text, address) => { const a = h('a', text); a.href = address; a.rel = 'noreferrer'; return a; };
    const copy = button(hasWidget ? 'Copied' : 'Copy the widget', () => navigator.clipboard.writeText(widgetText.replace("'your key'", `'${key}'`)).then(() => { hasWidget = true; fill?.(); }, () => {}), 'wide');
    copy.disabled = !widgetText; // Safari copies only right after a tap, so the text has to be here already
    return h('section', h('h2', 'Home screen widget'), h('p.note', 'With the free app Scriptable, also for the lock screen. iOS decides when a widget may look for new figures, so this one can be a while behind. For each step as it happens, use the notifications.'),
      h('ol.how', h('li', 'Get ', to('Scriptable', 'https://apps.apple.com/app/scriptable/id1405459188'), ' from the App Store.'), h('li', 'Copy the widget:', copy), h('li', 'Open ', to('a new script', 'scriptable:///add'), ', paste, and tap Done.'), h('li', 'Add a Scriptable widget to your home screen, touch and hold it, tap Edit Widget, and choose the script.')),
      h('p.note', 'The copied text holds your key. Don’t pass it on.'));
  }

  let hasCopied = false, fill = null; // draws the open part of the sheet again, when that is safe: never while something is being typed
  function show(title, back, redraw) {
    const isNew = sheet.hidden;
    if (isNew) stood = scrollY;
    fill = redraw;
    main.hidden = jump.hidden = document.querySelector('header').hidden = true;
    sheet.hidden = false;
    if (isNew) history.pushState({ sheet: 1 }, '');
    const b = button('', back, 'back');
    b.setAttribute('aria-label', 'Back');
    sheet.replaceChildren(h('div.head', b, h('h1', title)));
    scrollTo(0, 0);
    b.focus({ preventScroll: true });
  }
  function hide() { fill = null; sheet.hidden = true; main.hidden = document.querySelector('header').hidden = false; sheet.replaceChildren(); draw(); byId('more').focus({ preventScroll: true }); scrollTo(0, stood); }
  const back = () => history.back();
  function body(...parts) {
    const all = () => [...sheet.querySelectorAll('button')], at = all().indexOf(document.activeElement);
    sheet.replaceChildren(sheet.firstChild, ...parts.flat(9).filter(Boolean));
    if (at > 0) all()[at]?.focus({ preventScroll: true });
  }

  function toggle(text, about, isOn, set, waits) {
    const b = button(null, () => set(!isOn), 'switch');
    b.append(h('span', h('b', text), h('small', waits ? 'Saving…' : about)), h('i'));
    b.setAttribute('role', 'switch'); b.setAttribute('aria-checked', isOn); b.disabled = waits;
    return b;
  }
  const mine = () => [...data.limits, ...data.services].filter(v => v.id);

  function settings() {
    show('Settings', back, list);
    list();
    readyWidget();
    function list() {
      const s = data?.settings, row = (v, text, click) => { const b = button(null, click, 'row'); b.append(h('span', dot(v.slot), v.name), h('span.soft', text)); return b; };
      const set = (name, isOn) => ask('set-' + name, { do: 'set', [name]: isOn });
      body(
        said && h('section.tip', h('p', said)),
        isApp && h('section', h('h2', 'This phone'),
          toggle('Notifications', 'The task in progress on your lock screen, when it needs you, and what runs out', !!phone.hasNotes, isOn => app.notes(isOn)),
          !phone.isPlaced && button('Add the widget', () => app.add(), 'wide'),
          phone.newer && button('Update the app to ' + phone.newer, () => app.update(), 'wide'),
          phone.problem && h('p.note', phone.problem),
          h('p.note', `Version ${phone.version}. ` + (phone.isDirect ? 'Connected to your PC over your Wi-Fi.' : 'Connected through ntfy.sh. On the same Wi-Fi as your PC it connects directly.'))),
        canPush && data.push && h('section', h('h2', 'This phone'), h('p.label', 'Notify me'),
          choice('push', [['off', 'Never'], ['needs', 'What matters'], ['steps', 'Each step']], pushLevel(), setPush),
          h('p.note', isPushing ? 'Saving…' : 'What matters: when Claude or Codex waits for you, and before something runs out. Each step: also when the task moves on.')),
        isApple && !isInstalled && h('section', h('h2', 'This phone'), h('p.note', 'To get notifications, tap Share, then Add to Home Screen, and open it there. If that page asks for the code, copy the link here and paste it there.'),
          button(hasCopied ? 'Copied' : 'Copy the link', () => navigator.clipboard.writeText(location.origin + location.pathname + '#' + key).then(() => { hasCopied = true; list(); }, () => {}), 'wide')),
        isApple && widgetPart(),
        s && h('section', h('h2', 'Your PC'),
          toggle('Alerts', 'Before a limit, your credits or a budget run out', s.alerts, isOn => set('alerts', isOn), isAsked('set-alerts')),
          toggle('Show tasks', 'What Claude Code and Codex work on, and the steps', s.tasks, isOn => set('tasks', isOn), isAsked('set-tasks'))),
        s && h('section', h('h2', 'Services'), mine().map(v => row(v, 'Change', () => change(v.id))), !mine().length && h('p.note', 'Claude Code and Codex show by themselves. Add others here.'), button('Add a service', add, 'wide')));
    }
  }

  const PERIODS = [['5h', '5 hours'], ['day', 'Day'], ['week', 'Week'], ['month', 'Month']];
  function field(text, value, type) {
    const input = h('input'), label = h('label', text, input);
    input.type = type || 'text'; input.value = value ?? ''; input.autocomplete = 'off';
    if (type === 'number') { input.inputMode = 'decimal'; input.min = 0; input.step = 'any'; }
    return [label, input];
  }
  /** The fields of a service. kind is missing away from the Wi-Fi: then the key can't be changed. */
  function form(title, kind, v, goBack) {
    show(title, goBack, null);
    const isCounter = (kind?.code || v?.code) === 'counter', [nameRow, name] = field('Name on the widget', v?.name || (isCounter ? 'Gemini' : kind.title));
    const [limitRow, limit] = field((kind?.limit || (isCounter ? 'Messages allowed' : 'Limit')) + (isCounter ? '' : ' (optional)'), v?.budget, 'number'), keys = (kind?.keys || []).map(k => field(k, '', 'password'));
    let every = v?.period || 'day';
    const wrong = h('p.trouble'), about = h('p.note', kind?.about || ''), periods = h('div'), drawPeriods = () => periods.replaceChildren(h('p.label', 'That many every'), choice('every', PERIODS, every, p => { every = p; drawPeriods(); }));
    drawPeriods();
    wrong.setAttribute('role', 'alert');
    name.maxLength = 30;
    const save = button(v ? 'Save' : 'Add', () => {
      const typed = keys.map(([, k]) => k.value.trim()), n = limit.value === '' ? null : Number(limit.value);
      if (!name.value.trim()) return wrong.replaceChildren('Give it a name.');
      if (typed.some(Boolean) && !typed.every(Boolean) || !v && keys.length && !typed.every(Boolean)) return wrong.replaceChildren('Paste the ' + kind.keys[typed.findIndex(k => !k)].toLowerCase() + '.');
      if (isCounter && !(n > 0)) return wrong.replaceChildren('Type how many messages are allowed.');
      const o = { do: v ? 'change' : 'add', name: name.value.trim(), limit: n, ...(v ? { service: v.id } : { code: kind.code }), ...(isCounter ? { period: every } : {}), ...(typed.some(Boolean) ? { key: typed.join(':') } : {}) };
      save.disabled = true; save.textContent = typed.some(Boolean) ? 'Checking…' : 'Saving…'; wrong.replaceChildren();
      ask('save', o, problem => { if (!save.isConnected) return; if (!problem) { for (const [, k] of keys) k.value = ''; return settings(); } said = null; wrong.replaceChildren(problem); save.disabled = false; save.textContent = v ? 'Save' : 'Add'; });
    }, 'wide.main');
    let isSure = false;
    const remove = v && button('Remove', () => {
      if (!isSure) { isSure = true; remove.textContent = 'Remove for good'; return; }
      remove.disabled = true;
      ask('remove', { do: 'remove', service: v.id }, problem => { if (!remove.isConnected) return; if (!problem) return settings(); said = null; wrong.replaceChildren(problem); remove.disabled = false; });
    }, 'wide');
    const page = kind?.keys && kind.page && h('a', 'Get it on their website');
    if (page) { page.href = kind.page; page.target = '_blank'; page.rel = 'noreferrer'; }
    body(h('section', about, nameRow, (kind ? kind.limit : v?.budget !== undefined || isCounter) && limitRow, isCounter && periods,
      keys.length > 0 && [v && h('p.note', 'Leave the key empty to keep the one you have.'), keys.map(([row]) => row), kind.step && h('p.note', kind.step), page && h('p.meter', page), h('p.note', 'The key goes straight to your PC over your own Wi-Fi, encrypted. It is kept there, not on this phone.')],
      wrong, save, v?.code === 'higgsfield' && canSignIn() && button('Sign in again', () => signIn(v, () => change(v.id)), 'wide'), remove));
  }
  /** Higgsfield: the user signs in on its own page, in the phone's browser. The PC makes the address, and keeps the sign-in. */
  function signIn(v, goBack) {
    show(v ? 'Sign in again' : 'Add Higgsfield', () => { signing = null; goBack(); }, null);
    const wrong = h('p.trouble'), fail = why => { signing = null; said = null; go.disabled = false; go.textContent = 'Sign in'; wrong.replaceChildren(why); };
    wrong.setAttribute('role', 'alert');
    const go = button('Sign in', () => {
      const port = app.signIn(v?.id || '');
      if (!port) return fail('That didn’t work. Try again.');
      go.disabled = true; go.textContent = 'Opening Higgsfield…'; wrong.replaceChildren();
      signing = problem => { if (!go.isConnected) return; if (problem) return fail(problem); signing = null; settings(); };
      ask('sign-in', { do: 'sign-in', port }, (problem, page) => {
        if (!go.isConnected) return;
        if (problem) return fail(problem);
        if (!page || !app.visit(page)) return fail('This phone couldn’t open Higgsfield’s page.');
        go.textContent = 'Waiting for you to sign in…';
      });
    }, 'wide.main');
    body(h('section', h('p.note', 'Higgsfield’s own page opens in your browser. Sign in there, then come back here. Your PC keeps the sign-in, and this app never sees your password.'), wrong, go));
  }
  const canSignIn = () => phone.isDirect && !!app?.signIn;
  function change(id) {
    const v = mine().find(x => x.id === id);
    if (!v) return settings();
    form('Change ' + v.name, (data.kinds || []).find(k => k.code === v.code), v, sheet.hidden ? back : settings);
  }
  const COUNTER = { code: 'counter', title: 'Message counter', about: 'For Gemini, Grok, Perplexity and others: tap + for each message', limit: 'Messages allowed' };
  function add() {
    show('Add a service', settings, null);
    const kinds = [...data.kinds || [COUNTER]].sort((a, b) => (b.code === 'wispr-flow') - (a.code === 'wispr-flow'));
    body(h('section.list', kinds.filter(k => k.code !== 'wispr-flow' || data.wispr).map(k => {
      const onPc = k.needs === 'Sign in' && !canSignIn(), b = button(null, () => k.needs === 'Sign in' ? signIn(null, add) : k.code === 'wispr-flow' ? ask('save', { do: 'add', code: k.code, name: k.title }, settings) : form('Add ' + k.title, k, null, add), 'row');
      b.append(h('span.two', h('b', k.title), h('small', onPc ? 'You sign in once on your PC: right-click the widget, then Add a service' : k.about)), h('span.soft', onPc ? '' : k.needs || ''));
      b.disabled = onPc;
      return b;
    })), !data.kinds && h('p.note', isApp ? 'To add a service with a key, connect this phone to the same Wi-Fi as your PC.' : 'Services with a key are added on your PC, or in the Android app on your Wi-Fi: this page never sends a key.'));
  }

  // ---- start ----
  // The one for iPhones names no start page. The phone then takes the address as it is, with the key.
  if (!isApp) { const link = document.createElement('link'); link.rel = 'manifest'; link.href = (isApple ? 'iphone' : 'manifest') + '.webmanifest'; document.head.append(link); }
  byId('again').onclick = again;
  byId('more').onclick = settings;
  addEventListener('popstate', () => { if (!sheet.hidden) hide(); });
  addEventListener('hashchange', () => { if (scanned()) { takeKey(); load(); listen(); } });
  document.addEventListener('visibilitychange', () => { if (!document.hidden) { load(); if (canPush) clearPush(); } listen(); });
  setInterval(() => { if (document.hidden) return; if (app) draw(); else { load(); if (live?.readyState === 2) listen(); } }, app ? 3e4 : 12e4);
  takeKey();
  draw();
  load();
  listen();
  if (canPush) clearPush();
}
