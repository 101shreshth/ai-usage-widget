// AI Usage Widget for the iPhone and iPad. Paste it into the free app Scriptable, then add a Scriptable widget and choose it.
// The phone page puts your key in the next line. Whoever has the key can see your figures, so don't pass this text on.
const KEY = 'your key';
// It gets the last message of your PC from ntfy.sh, opens it here with the key, and draws it. It sends nothing.
// iOS decides when a widget may look again, so steps are not live here. The notifications of the phone page are.
const PAGE = 'https://101shreshth.github.io/ai-usage-widget/phone/', RELAY = 'https://ntfy.sh/';

// ---- opening the message: HKDF and AES-256-GCM as in Phone.cs, and gzip. Scriptable has none of them. ----
const primes = (() => { const p = []; for (let n = 2; p.length < 64; n++) if (p.every(x => n % x)) p.push(n); return p; })();
const part = x => (x - Math.floor(x)) * 4294967296 | 0;
function sha256(bytes) {
  const h = primes.slice(0, 8).map(p => part(Math.sqrt(p))), k = primes.map(p => part(Math.cbrt(p))), w = new Int32Array(64);
  const all = new Uint8Array((bytes.length + 72) >> 6 << 6), turn = (x, n) => x >>> n | x << 32 - n;
  all.set(bytes); all[bytes.length] = 128;
  new DataView(all.buffer).setUint32(all.length - 4, bytes.length * 8);
  for (let at = 0; at < all.length; at += 64) {
    for (let i = 0; i < 64; i++) {
      if (i < 16) { const j = at + i * 4; w[i] = all[j] << 24 | all[j + 1] << 16 | all[j + 2] << 8 | all[j + 3]; continue; }
      const a = w[i - 15], b = w[i - 2];
      w[i] = w[i - 16] + (turn(a, 7) ^ turn(a, 18) ^ a >>> 3) + w[i - 7] + (turn(b, 17) ^ turn(b, 19) ^ b >>> 10);
    }
    let [a, b, c, d, e, f, g, l] = h;
    for (let i = 0; i < 64; i++) {
      const x = l + (turn(e, 6) ^ turn(e, 11) ^ turn(e, 25)) + (e & f ^ ~e & g) + k[i] + w[i] | 0, y = (turn(a, 2) ^ turn(a, 13) ^ turn(a, 22)) + (a & b ^ a & c ^ b & c) | 0;
      [a, b, c, d, e, f, g, l] = [x + y | 0, a, b, c, d + x | 0, e, f, g];
    }
    [a, b, c, d, e, f, g, l].forEach((v, i) => { h[i] = h[i] + v | 0; });
  }
  return h.flatMap(v => [v >>> 24, v >>> 16 & 255, v >>> 8 & 255, v & 255]);
}
function hmac(key, bytes) {
  const pad = x => Array.from({ length: 64 }, (_, i) => (key[i] || 0) ^ x);
  return sha256([...pad(92), ...sha256([...pad(54), ...bytes])]);
}
const derive = (key, use, length) => hmac(hmac([], key), [...use].map(c => c.charCodeAt(0)).concat(1)).slice(0, length);

const twice = x => (x << 1 ^ (x >> 7) * 283) & 255;
const sbox = (() => {
  const s = [99];
  for (let p = 1, q = 1, i = 0; i < 255; i++) {
    p = p ^ twice(p); // times 3, while q is divided by 3
    q ^= q << 1; q ^= q << 2; q ^= q << 4; q &= 255; if (q & 128) q ^= 9;
    s[p] = (q ^ (q << 1 | q >> 7) ^ (q << 2 | q >> 6) ^ (q << 3 | q >> 5) ^ (q << 4 | q >> 4)) & 255 ^ 99;
  }
  return s;
})();
function aes256(key) {
  const w = [...key];
  for (let i = 32, r = 1; i < 240; i += 4) {
    let t = w.slice(i - 4, i);
    if (i % 32 === 0) { t = [sbox[t[1]] ^ r, sbox[t[2]], sbox[t[3]], sbox[t[0]]]; r = twice(r); } else if (i % 32 === 16) t = t.map(b => sbox[b]);
    for (let j = 0; j < 4; j++) w.push(w[i - 32 + j] ^ t[j]);
  }
  return block => {
    let s = block.map((b, i) => b ^ w[i]);
    for (let round = 1; round < 15; round++) {
      const t = s.map((_, i) => sbox[s[(i + i % 4 * 4) % 16]]);
      if (round < 14) for (let c = 0; c < 16; c += 4) { const [a, b, d, e] = t.slice(c, c + 4), x = a ^ b ^ d ^ e; t[c] = a ^ x ^ twice(a ^ b); t[c + 1] = b ^ x ^ twice(b ^ d); t[c + 2] = d ^ x ^ twice(d ^ e); t[c + 3] = e ^ x ^ twice(e ^ a); }
      s = t.map((b, i) => b ^ w[round * 16 + i]);
    }
    return s;
  };
}
/** The text inside, or null when it wasn't closed with this key. Anyone could send to the address, but only your PC has the key. */
function unseal(all, key) {
  const aes = aes256(key), nonce = all.slice(0, 12), box = all.slice(12, -16), open = [], count = n => [...nonce, n >>> 24, n >>> 16 & 255, n >>> 8 & 255, n & 255];
  const words = b => [0, 4, 8, 12].map(i => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]), h = words(aes(Array(16).fill(0)));
  let sum = [0, 0, 0, 0];
  const add = block => {
    const x = words(block).map((v, i) => v ^ sum[i]), v = [...h];
    sum = [0, 0, 0, 0];
    for (let i = 0; i < 128; i++) {
      if (x[i >> 5] >>> 31 - i % 32 & 1) for (let j = 0; j < 4; j++) sum[j] ^= v[j];
      const last = v[3] & 1;
      for (let j = 3; j; j--) v[j] = v[j] >>> 1 | v[j - 1] << 31;
      v[0] = v[0] >>> 1 ^ (last ? 0xe1000000 : 0);
    }
  };
  for (let i = 0; i < box.length; i += 16) {
    const block = box.slice(i, i + 16), mask = aes(count(2 + i / 16));
    add(Array.from({ length: 16 }, (_, j) => block[j] || 0));
    block.forEach((b, j) => open.push(b ^ mask[j]));
  }
  const bits = box.length * 8;
  add([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, bits >>> 24, bits >>> 16 & 255, bits >>> 8 & 255, bits & 255]);
  const mask = words(aes(count(1))), seal = words(all.slice(-16));
  return sum.every((v, i) => (v ^ mask[i]) === seal[i]) ? open : null;
}
function gunzip(b) {
  const out = [], base = (first, more) => more.map(n => { const at = first; first += 1 << n; return at; });
  let at = 10, bit = 0; // the PC writes the shortest kind of header
  const bits = n => { let v = 0; for (let i = 0; i < n; i++) { v |= (b[at] >> bit & 1) << i; if (++bit === 8) { bit = 0; at++; } } return v; };
  const tree = lengths => { const codes = new Map(); let code = 0; for (let n = 1; n < 16; n++) { lengths.forEach((l, i) => { if (l === n) codes.set(n << 16 | code++, i); }); code <<= 1; } return codes; };
  const read = codes => { let code = 0; for (let n = 1; n < 16; n++) { code = code << 1 | bits(1); const v = codes.get(n << 16 | code); if (v !== undefined) return v; } throw new Error('This message is damaged.'); };
  const moreLength = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0], moreBack = Array.from({ length: 30 }, (_, i) => Math.max(0, (i >> 1) - 1));
  const length = base(3, moreLength), back = base(1, moreBack), fixed = [...Array(144).fill(8), ...Array(112).fill(9), ...Array(24).fill(7), ...Array(8).fill(8)];
  length[28] = 258;
  for (let isLast = 0; !isLast;) {
    isLast = bits(1);
    const kind = bits(2);
    if (kind === 0) { if (bit) { bit = 0; at++; } const n = b[at] | b[at + 1] << 8; out.push(...b.slice(at + 4, at + 4 + n)); at += 4 + n; continue; }
    let long = tree(fixed), far = tree(Array(30).fill(5));
    if (kind === 2) {
      const n = bits(5) + 257, m = bits(5) + 1, k = bits(4) + 4, small = Array(19).fill(0), l = [];
      for (let i = 0; i < k; i++) small[[16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15][i]] = bits(3);
      for (const t = tree(small); l.length < n + m;) { const s = read(t); if (s < 16) l.push(s); else l.push(...Array(s === 16 ? bits(2) + 3 : s === 17 ? bits(3) + 3 : bits(7) + 11).fill(s === 16 ? l[l.length - 1] : 0)); }
      long = tree(l.slice(0, n)); far = tree(l.slice(n));
    }
    for (let s; (s = read(long)) !== 256;) {
      if (s < 256) { out.push(s); continue; }
      const n = length[s - 257] + bits(moreLength[s - 257]), d = read(far), from = back[d] + bits(moreBack[d]);
      for (let i = 0; i < n; i++) out.push(out[out.length - from]);
    }
  }
  return out;
}
const utf8 = b => decodeURIComponent(b.map(x => '%' + (x < 16 ? '0' : '') + x.toString(16)).join(''));
const bytesOf = text => Array.from(Data.fromBase64String(text).getBytes());

let asOf = null; // when it last heard from ntfy.sh, as what it shows holds until then
/** The newest figures, or the last ones when there is no connection. */
async function figures() {
  const key = bytesOf(KEY.replace(/-/g, '+').replace(/_/g, '/') + '=='), topic = 'aiu' + derive(key, 'topic', 16).map(x => (x < 16 ? '0' : '') + x.toString(16)).join(''), name = 'ai-usage-' + topic.slice(3, 11);
  let last = Keychain.contains(name) ? JSON.parse(Keychain.get(name)) : null;
  try {
    const ask = new Request(RELAY + topic + '/json?poll=1&since=latest');
    ask.timeoutInterval = 12;
    for (const line of (await ask.loadString()).split('\n').filter(Boolean)) {
      const m = JSON.parse(line), open = m.event === 'message' ? unseal(bytesOf(m.message), derive(key, 'figures', 32)) : null;
      if (!open) continue;
      const fresh = JSON.parse(utf8(gunzip(open)));
      if (!last || fresh.at > last.at) { last = fresh; Keychain.set(name, JSON.stringify(fresh)); }
    }
    asOf = Date.now();
  } catch (e) { /* the last ones, with their time */ }
  return last;
}

// ---- what to show, as on the Android widget: see Figures.java ----
const STATES = ['low', 'fast', 'almost', 'out'], now = Date.now(), time = iso => new Date(iso).getTime(), list = x => x || [];
function when(t) {
  const day = x => new Date(new Date(x).toDateString()).getTime(), away = Math.round((day(t) - day(now)) / 864e5), d = new Date(t);
  return away === 0 ? d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : away === 1 ? 'tomorrow' : d.toLocaleDateString([], away > 1 && away < 7 ? { weekday: 'short' } : { day: 'numeric', month: 'short' });
}
function tasksOf(f) {
  const age = now - time(f.at);
  return age > 3 * 36e5 ? [] : list(f.tasks).filter(t => isAtWork(t) ? age < 35 * 6e4 : now - time(t.last) < 30 * 6e4);
}
const isAtWork = t => t.state === 'works' || t.state === 'asks';
function rowsOf(f) {
  return [...list(f.limits), ...list(f.services)].flatMap(v => {
    if (!list(v.limits).length) return v.value ? [{ slot: v.slot, name: v.name, value: v.value, note: v.unit || '', need: -1 }] : [];
    return v.limits.map(l => {
      const isOver = l.resets && time(l.resets) <= now, used = isOver ? 0 : Math.max(0, Math.min(100, l.used)), state = isOver ? null : l.state;
      return { slot: v.slot, name: v.name, detail: l.name, used, state, value: Math.round(used) + '%', note: isOver ? 'has reset' : l.resets ? 'until ' + when(time(l.resets)) : l.detail || '', need: (STATES.indexOf(state) + 1) * 1000 + used };
    });
  });
}
/** Those closest to their end, in the usual order, so that none jumps around. */
const most = (rows, count) => { const keep = [...rows].sort((a, b) => b.need - a.need).slice(0, count); return rows.filter(r => keep.includes(r)); };

// ---- drawing ----
const two = (light, dark) => Color.dynamic(new Color(light), new Color(dark)), ink = two('#191919', '#efefef'), soft = two('#5f5f5f', '#a6a6a6'), warn = new Color('#fbb315'), faint = new Color('#8a8a8a', 0.28);
const SLOTS = ['#338ced', '#f0692a', '#00ae8c', '#e29a08', '#e8679b', '#0a9a1d', '#8069ea', '#ec5555'], colorOf = (slot, alpha = 1) => new Color(SLOTS[slot] || '#8a8a8a', alpha);
const family = config.widgetFamily || 'medium', isLock = family.startsWith('accessory');
function text(to, words, size, { bold, color = ink, lines = 1 } = {}) {
  const t = to.addText(words);
  t.font = bold ? Font.semiboldSystemFont(size) : Font.systemFont(size);
  t.textColor = isLock ? Color.white() : color;
  t.lineLimit = lines;
  t.minimumScaleFactor = 0.85;
  return t;
}
function line(to, gap = 5) { const s = to.addStack(); s.layoutHorizontally(); s.centerAlignContent(); s.spacing = gap; return s; }
/** A bar of parts as a picture, which takes the width there is: [how wide, its color] each. */
function bar(to, parts, gap, wide) {
  const d = new DrawContext(), W = wide * 4, H = 16, all = parts.reduce((n, p) => n + p[0], 0), room = W - gap * 4 * (parts.length - 1);
  let x = 0;
  d.size = new Size(W, H); d.opaque = false; d.respectScreenScale = false;
  for (const [n, color] of parts) {
    const width = room * n / all, p = new Path(), r = Math.min(8, width / 2);
    if (width > 0.5) { p.addRoundedRect(new Rect(x, 0, width, H), r, r); d.addPath(p); d.setFillColor(color); d.fillPath(); }
    x += width + gap * 4;
  }
  const i = to.addImage(d.getImage());
  i.resizable = true;
  i.applyFittingContentMode();
}
const WIDE = { small: 130, accessoryRectangular: 150 }[family] || 310;
const dot = (to, slot, size = 9) => { const s = to.addStack(); s.size = new Size(size, size); s.cornerRadius = size / 2; s.backgroundColor = colorOf(slot); };
const stepOf = t => t.count ? list(t.steps)[t.step - 1 - (t.from || 0)] : null;
const where = t => t.state === 'asks' ? 'Needs you' : t.state === 'done' ? 'Finished' : t.state === 'paused' ? 'Paused' : t.count ? `Step ${t.step} of ${t.count}` : 'At work';

/** A widget can't be live, so it says from when the step is. */
const stamp = t => `${where(t)}, ${when(asOf)}`;

function task(w, t, room) {
  const head = line(w), steps = list(t.steps), at = t.step - 1 - (t.from || 0);
  dot(head, t.slot);
  text(head, family !== 'small' && t.title.length > 30 ? t.title.slice(0, 29).trim() + '…' : t.title, 13, { bold: true }); // so that the step has its room
  head.addSpacer();
  const asks = t.state === 'asks', look = { bold: asks, color: asks ? ink : soft };
  if (family !== 'small') text(head, stamp(t), 12, look);
  w.addSpacer(6);
  if (t.count) { bar(w, Array.from({ length: t.count }, (_, i) => [1, i < t.step - 1 || t.state === 'done' ? colorOf(t.slot) : i === t.step - 1 ? colorOf(t.slot, 0.55) : faint]), t.count > 20 ? 1 : 2, WIDE); w.addSpacer(5); }
  if (family === 'small') {
    text(w, stamp(t), 12, look);
    const s = stepOf(t);
    if (s) text(w, s.text, 13, { bold: true, lines: 2 });
    return;
  }
  for (let i = Math.max(0, Math.min(at - 1, steps.length - room)), end = i + room; i < Math.min(steps.length, end); i++) {
    const s = line(w, 6), is = steps[i].state;
    text(s, i === at ? '●' : is === 'done' ? '✓' : '○', 11, { color: i === at ? colorOf(t.slot) : soft });
    text(s, steps[i].text, 12, { bold: i === at, color: i === at ? ink : soft });
    s.addSpacer();
    w.addSpacer(2);
  }
}
function limit(w, r) {
  const s = line(w);
  dot(s, r.slot, 8);
  text(s, r.name, 12, { bold: true });
  if (r.detail && family !== 'small') text(s, r.detail, 12, { color: soft });
  s.addSpacer();
  if (r.note && family !== 'small') text(s, r.note, 11, { color: soft });
  text(s, r.value, 12, { bold: true });
  if (r.used === undefined) return;
  w.addSpacer(3);
  bar(w, [[r.used, r.state ? r.state === 'out' ? new Color('#d94a48') : warn : colorOf(r.slot)], [100 - r.used, faint]].filter(p => p[0] > 0), 0, WIDE);
}
function footer(w, f) {
  const s = line(w), isOld = now - time(f.at) > 75 * 6e4; // the PC sends at least once an hour while it is on
  s.addSpacer();
  text(s, (isOld ? 'Your PC was last on ' : 'As of ') + when(isOld ? time(f.at) : asOf), 10, { color: soft });
}

function onLockScreen(w, t, rows) {
  const r = [...rows].sort((a, b) => b.need - a.need)[0], s = t && stepOf(t);
  if (family === 'accessoryInline') { w.addText(t ? (t.count ? `${t.step}/${t.count} ` : '') + (t.state === 'asks' ? 'Needs you: ' : '') + (s ? s.text : t.title) : r ? `${r.name} ${r.value}` : 'AI usage'); return; }
  if (family === 'accessoryCircular') {
    w.addAccessoryWidgetBackground = true;
    const big = text(w, t ? t.state === 'asks' ? '!' : t.count ? `${t.step}/${t.count}` : '…' : r ? r.value : '–', 17, { bold: true }), small = text(w, t ? 'step' : r ? r.name : '', 9);
    big.centerAlignText(); small.centerAlignText();
    return;
  }
  if (t) { text(w, t.title, 13, { bold: true }); text(w, where(t) + (s ? ': ' + s.text : ''), 12, { lines: 2 }); return; }
  if (!r) { text(w, 'AI usage', 13, { bold: true }); text(w, 'Nothing to show yet', 12); return; }
  text(w, `${r.name} ${r.value}`, 13, { bold: true });
  if (r.used !== undefined) { w.addSpacer(2); bar(w, [[r.used, Color.white()], [100 - r.used, new Color('#ffffff', 0.3)]].filter(p => p[0] > 0), 0, WIDE); w.addSpacer(2); }
  text(w, [r.detail, r.note].filter(Boolean).join(', '), 11);
}

function draw(f) {
  const w = new ListWidget(), tasks = f && !f.off ? tasksOf(f) : [], rows = f && !f.off ? rowsOf(f) : [], t = tasks.find(isAtWork);
  w.url = PAGE + '#' + KEY;
  w.refreshAfterDate = new Date(now + (t ? 5 : 15) * 6e4);
  if (isLock) { onLockScreen(w, t, rows); return w; }
  w.backgroundColor = two('#ffffff', '#1c1c1c');
  w.setPadding(13, 14, 11, 14);
  if (!f || f.off || f.version !== 1) {
    text(w, 'AI usage', 14, { bold: true });
    w.addSpacer(4);
    text(w, !f ? 'Waiting for your PC. If this stays, copy the widget from the phone page again.' : f.off ? 'The phone part is turned off on your PC.' : 'This widget is too old for your PC. Copy it from the phone page again.', 12, { color: soft, lines: 5 });
    return w;
  }
  const show = t || tasks[0], isBig = family === 'large' || family === 'extraLarge';
  if (show) {
    task(w, show, isBig ? 6 : 3);
    if (isBig) for (const more of tasks.filter(x => x !== show).slice(0, 2)) { w.addSpacer(7); const s = line(w); dot(s, more.slot); text(s, more.title, 13, { bold: true }); s.addSpacer(); text(s, where(more), 12, { color: soft }); }
    w.addSpacer();
  }
  const chosen = most(rows, isBig ? show ? 4 : 9 : show ? show.count ? 1 : 2 : family === 'small' ? 3 : 4);
  chosen.forEach((r, i) => { if (i) w.addSpacer(7); limit(w, r); });
  if (!show) w.addSpacer();
  if (isBig || !show) { w.addSpacer(5); footer(w, f); }
  return w;
}

const last = await figures();
asOf ??= last ? time(last.at) : now;
const widget = draw(last);
if (config.runsInWidget) Script.setWidget(widget);
else await widget.presentMedium(); // opened in the app: shows how it will look
Script.complete();
