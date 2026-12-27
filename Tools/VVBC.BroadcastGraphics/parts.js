// Broadcast overlay parts: every function returns markup with inline styles, 1920x1080 px units.
// Shared by the artboards (node) and the motion film (browser).
(function (root) {
const C = {
  ink: '#0A131B', ink2: '#12212D', ink3: '#1B303F', line: '#33495A', mute: '#AFC1CD', text: '#F4F8FA',
  gold: '#FFD36E', goldHi: '#FFE6A3', goldLo: '#E9B23C',
  ball: '#4FD98A', strike: '#FFD23F', out: '#FF6152', off: '#1A2C39', offRing: '#5F7D91',
  team: { away: { hi: '#C23F2E', lo: '#9F2B1E', dk: '#7E2015' }, home: { hi: '#2B65CB', lo: '#1D4BA2', dk: '#163A80' } },
};
const F = "'Barlow Semi Condensed','Noto Sans JP',sans-serif";
const ADV = [0.2,0.311,0.352,0.651,0.508,0.795,0.654,0.169,0.329,0.329,0.38,0.462,0.238,0.37,0.247,0.444,0.511,0.319,0.499,0.487,0.544,0.488,0.488,0.451,0.49,0.482,0.319,0.274,0.462,0.462,0.462,0.479,0.786,0.577,0.545,0.536,0.547,0.511,0.49,0.54,0.554,0.246,0.518,0.558,0.499,0.631,0.59,0.547,0.531,0.527,0.543,0.52,0.526,0.554,0.555,0.783,0.553,0.546,0.485,0.381,0.444,0.381,0.448,0.472,0.226,0.487,0.505,0.486,0.505,0.492,0.342,0.498,0.497,0.237,0.235,0.491,0.227,0.755,0.497,0.503,0.508,0.508,0.354,0.457,0.335,0.496,0.478,0.698,0.488,0.464,0.416,0.36,0.194,0.36,0.512];
const width = (s, size) => { let w = 0; for (const ch of String(s)) { const c = ch.codePointAt(0); w += c >= 32 && c < 127 ? ADV[c - 32] : (c >= 0xFF61 && c <= 0xFF9F ? 0.5 : 1); } return w * size; };
const css = o => Object.entries(o).filter(([, v]) => v !== undefined && v !== null && v !== false).map(([k, v]) => k.replace(/[A-Z]/g, m => '-' + m.toLowerCase()) + ':' + (typeof v === 'number' && !/^(opacity|z-index|font-weight|line-height|flex)$/.test(k.replace(/[A-Z]/g, m => '-' + m.toLowerCase())) ? v + 'px' : v)).join(';');
const box = (o, inner = '', key) => `<div${key ? ` data-k="${key}"` : ''} style="${css({ position: 'absolute', boxSizing: 'border-box', ...o })}">${inner}</div>`;
// One line of text in a box: centred on the capitals' height; longer text is condensed (down to `min`), then made smaller.
const text = (s, o) => {
  const { x = 0, y = 0, w = 100, h = 40, size = 24, color = C.text, align = 'left', min = 0.62, skew, ls, shadow, key, dy = 0, op } = o;
  let fs = size, sx = 1; const need = width(s, size) + (ls ? ls * String(s).length : 0);
  if (need > w) { sx = w / need; if (sx < min) { fs = size * sx / min; sx = min; } }
  const jc = align === 'left' ? 'flex-start' : align === 'right' ? 'flex-end' : 'center';
  const tf = [sx !== 1 ? `scaleX(${sx.toFixed(3)})` : '', skew ? `skewX(${skew}deg)` : ''].filter(Boolean).join(' ');
  return `<div style="${css({ position: 'absolute', left: x, top: y + dy, width: w, height: h, display: 'flex', alignItems: 'center', justifyContent: jc, opacity: op })}"><span${key ? ` data-k="${key}"` : ''} style="${css({ display: 'block', whiteSpace: 'nowrap', fontFamily: F, fontWeight: 700, fontSize: +fs.toFixed(1), lineHeight: 1, color, letterSpacing: ls, transform: tf || undefined, transformOrigin: align === 'left' ? 'left center' : align === 'right' ? 'right center' : 'center', textShadow: shadow, fontVariantNumeric: 'tabular-nums' })}">${s}</span></div>`;
};
const grad = (a, b, deg = 180) => `linear-gradient(${deg}deg, ${a} 0%, ${b} 100%)`;
const tri = (x, y, s, up, color) => `<svg width="${s}" height="${s * 0.78}" viewBox="0 0 18 14" aria-hidden="true" style="position:absolute;left:${x}px;top:${y}px"><path d="${up ? 'M9 0L18 14H0Z' : 'M9 14L0 0H18Z'}" fill="${color}"></path></svg>`;
const shade = 'inset 0 1px 0 rgba(255,255,255,0.14)';
const drop = '0 6px 18px rgba(0,0,0,0.42)';

// ---------------------------------------------------------------- score bug, 460 x 172 (core 460 x 104)
const BUG = { w: 460, core: 104, strip: 34, x: 1412, bottom: 1044 };
function lamps(x, y, n, lit, color, d, step) {
  let s = ''; for (let i = 0; i < n; i++) s += box({ left: x + i * step, top: y, width: d, height: d, borderRadius: '50%', background: i < lit ? color : C.off, border: i < lit ? 'none' : `2px solid ${C.offRing}`, boxShadow: i < lit ? 'inset 0 2px 2px rgba(255,255,255,0.45)' : undefined }); return s;
}
function bases(x, y, side, gap, on) {
  const r = (side + gap) * Math.SQRT1_2, pos = [[r, r], [0, 0], [-r, r]]; let s = '';
  for (let i = 0; i < 3; i++) s += box({ left: +(x + pos[i][0] - side / 2).toFixed(1), top: +(y + pos[i][1] - side / 2).toFixed(1), width: side, height: side, transform: 'rotate(45deg)', background: on[i] ? grad(C.goldHi, C.goldLo, 135) : C.off, border: on[i] ? 'none' : `2px solid ${C.offRing}` });
  return s;
}
function teamRow(side, t, y, offense) {
  const c = C.team[side], h = 52;
  return box({ left: 0, top: y, width: 270, height: h, background: offense ? C.ink3 : C.ink2 },
    box({ left: 0, top: 0, width: 204, height: h, background: grad(c.hi, c.lo), boxShadow: shade }) +
    (offense ? box({ left: 0, top: 0, width: 8, height: h, background: grad(C.goldHi, C.goldLo) }) : '') +
    text(t.name, { x: 20, y: 0, w: 176, h, size: 29 }) +
    text(t.runs, { x: 204, y: 0, w: 66, h, size: 50, align: 'center', min: 0.8, key: side + 'Runs', dy: -1 }));
}
function core(s) {
  const half = s.half === 'top';
  return box({ left: 0, top: 0, width: BUG.w, height: BUG.core, background: grad(C.ink2, C.ink), overflow: 'hidden' },
    teamRow('away', s.away, 0, half && !s.final) + teamRow('home', s.home, 52, !half && !s.final) +
    box({ left: 0, top: 51, width: 270, height: 2, background: C.ink }) + box({ left: 0, top: 0, width: BUG.w, height: 2, background: C.ink }) +
    box({ left: 270, top: 0, width: 2, height: 104, background: C.line }) + box({ left: 356, top: 10, width: 1, height: 84, background: C.line }) +
    bases(314, 21, 22, 4, s.bases) +
    tri(half ? 290 : 290, 78, 17, half, C.gold) + text(s.inning, { x: 312, y: 66, w: 34, h: 36, size: 36, align: 'left', min: 0.8 }) +
    ['B', 'S', 'O'].map((l, i) => text(l, { x: 366, y: 7 + i * 30, w: 18, h: 30, size: 24, align: 'center', color: C.text })).join('') +
    lamps(388, 13, 3, s.balls, C.ball, 19, 22) + lamps(388, 43, 2, s.strikes, C.strike, 19, 22) + lamps(388, 73, 2, s.outs, C.out, 19, 22) +
    (s.plate ? box({ left: 272, top: 0, width: 188, height: 104, background: grad('#D2392A', '#A92418'), boxShadow: shade }, text(s.plate, { x: 8, y: 0, w: 172, h: 104, size: 56, align: 'center', dy: -1 }), 'plate') : ''), 'core');
}
function strips(s) {
  const def = s.half === 'top' ? 'home' : 'away', off = s.half === 'top' ? 'away' : 'home';
  const row = (y, side, chip, name, right, key) => box({ left: 0, top: y, width: BUG.w, height: 34, background: key === 'pRow' ? '#1A2D3B' : '#132430' },
    box({ left: 0, top: 0, width: 36, height: 34, background: grad(C.team[side].hi, C.team[side].lo) }) + text(chip, { x: 0, y: 0, w: 36, h: 34, size: 25, align: 'center' }) +
    text(name, { x: 48, y: 0, w: 284, h: 34, size: 25 }) + right, key);
  const count = s.pitcher.count == null ? '' : text(s.pitcher.count, { x: 330, y: 0, w: 54, h: 34, size: 28, align: 'right', color: C.text }) + text('PITCHES', { x: 390, y: 0, w: 60, h: 34, size: 17, color: C.mute, dy: 2 });
  const pos = text(s.batter.pos, { x: 380, y: 0, w: 68, h: 34, size: 25, align: 'right', color: C.gold });
  return box({ left: 0, top: 0, width: BUG.w, height: 68, clipPath: 'polygon(14px 0, 100% 0, 100% 100%, 0 100%, 0 14px)' },
    row(0, def, 'P', s.pitcher.name, count, 'pRow') + row(34, off, s.batter.order, s.batter.name, pos, 'bRow') +
    box({ left: 0, top: 33, width: BUG.w, height: 1, background: C.line }) + box({ left: 0, top: 0, width: BUG.w, height: 3, background: grad(C.goldHi, C.goldLo, 90) }), 'strips');
}
function speed(p) {
  return box({ left: 0, top: -12, width: BUG.w, height: 46, background: grad(C.goldHi, C.goldLo), boxShadow: '0 4px 10px rgba(0,0,0,0.35), inset 0 1px 0 rgba(255,255,255,0.6)', clipPath: 'polygon(14px 0, 100% 0, 100% 100%, 0 100%, 0 14px)' },
    text(p.type.toUpperCase(), { x: 22, y: 0, w: 220, h: 46, size: 32, color: C.ink }) +
    text(p.kmh, { x: 240, y: 0, w: 130, h: 46, size: 46, align: 'right', color: C.ink, dy: -1 }) + text('km/h', { x: 380, y: 0, w: 68, h: 46, size: 26, color: C.ink, dy: 4 }), 'speed');
}
function bug(s, o = {}) {
  const h = s.strips === false ? BUG.core : BUG.core + 68;
  return box({ left: o.x ?? BUG.x, top: (o.bottom ?? BUG.bottom) - h, width: BUG.w, height: h, transform: o.scale ? `scale(${o.scale})` : undefined, transformOrigin: 'left top' },
    box({ left: 0, top: s.strips === false ? 0 : 6, width: BUG.w, height: s.strips === false ? h : h - 6, boxShadow: drop }, '', 'bugShadow') +
    (s.strips === false ? '' : strips(s)) + (s.speed ? speed(s.speed) : '') +
    box({ left: 0, top: h - BUG.core, width: BUG.w, height: BUG.core }, core(s) + (s.strips === false || s.film ? box({ left: 0, top: 0, width: BUG.w, height: 3, background: grad(C.goldHi, C.goldLo, 90) }, '', 'coreLine') : '')), 'bug');
}
// ---------------------------------------------------------------- pitch panel, bottom left: zone seen from the center camera + list of the at-bat
// Colour = family, tip = the way the ball breaks (right-hander; mirrored for a left-hander), long tip = the big sideways break.
const PT = {
  '4-SEAM': { c: '#F03A2A' }, '2-SEAM': { c: '#FDB92A', a: 0, ink: 1 }, SINKER: { c: '#FDB92A', a: 45, ink: 1 }, CUTTER: { c: '#FDB92A', a: 180, ink: 1 },
  SLIDER: { c: '#22945F', a: 180 }, SWEEPER: { c: '#22945F', a: 180, long: 1 }, CURVE: { c: '#2E87FC', a: 135 }, SPLIT: { c: '#B93BB0', a: 90 }, CHANGE: { c: '#B93BB0', a: 45 },
  KNUCKLE: { c: '#9AA7B0', ink: 1 }, '': { c: '#5F7D91' },
};
const PP = { x: 48, bottom: 1044, w: 240, h: 288, lw: 204, row: 34, tile: 88, zx: 57, zy: 34, zw: 126, zh: 162 };
function pmark(n, type, d, o = {}) {
  const t = PT[type] || PT[''], r = d / 2, pad = 18, S = d + pad * 2, m = S / 2, ring = o.ring || C.ink, rw = o.rw ?? 3; let sh;
  if (t.a === undefined) sh = `<circle cx="${m}" cy="${m}" r="${r}"`;
  else { const L = r * (t.long ? 1.95 : 1.6), k = Math.acos(r / L), a = (o.left ? 180 - t.a : t.a) * Math.PI / 180, pt = (R, q) => `${(m + R * Math.cos(q)).toFixed(1)} ${(m + R * Math.sin(q)).toFixed(1)}`;
    sh = `<path d="M${pt(L, a)}L${pt(r, a + k)}A${r} ${r} 0 1 1 ${pt(r, a - k)}Z"`; }
  const halo = o.halo ? `${sh} fill="none" stroke="${C.ink}" stroke-width="${rw * 2 + 5}" stroke-linejoin="round"></${t.a === undefined ? 'circle' : 'path'}>` : '';
  return box({ left: +(o.x - m).toFixed(1), top: +(o.y - m).toFixed(1), width: S, height: S },
    `<svg width="${S}" height="${S}" viewBox="0 0 ${S} ${S}" aria-hidden="true" style="position:absolute;left:0px;top:0px">${halo}${sh} fill="${t.c}" stroke="${ring}" stroke-width="${rw}" stroke-linejoin="round" paint-order="stroke"></${t.a === undefined ? 'circle' : 'path'}></svg>` +
    (n === '' ? '' : text(n, { x: pad, y: pad, w: d, h: d, size: Math.round(d * 0.72), color: t.ink ? C.ink : '#FFFFFF', align: 'center', min: 0.75 })), o.key);
}
function ground(d) {
  const w = PP.w, h = PP.h, hz = 216, lit = d.bats === 'L' ? 0 : d.bats === 'none' ? -1 : 1, tc = C.team[d.side || 'home'];
  const bx = [[[6, 278], [56, 278], [68, 232], [30, 232]], [[184, 278], [234, 278], [210, 232], [172, 232]]].map((q, i) => `<path d="M${q.map(p => p.join(' ')).join('L')}Z" fill="${i === lit ? tc.hi : 'none'}" fill-opacity="${i === lit ? 0.85 : 0}" stroke="${i === lit ? '#DCE6EC' : '#6E8898'}" stroke-width="2"></path>`).join('');
  return box({ left: 0, top: hz, width: w, height: h - hz, background: 'linear-gradient(180deg, rgba(58,81,96,0) 0%, rgba(58,81,96,0.75) 100%)' }) + `<svg width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" aria-hidden="true" style="position:absolute;left:0px;top:0px">${bx}<path d="M76 266L164 266L158 252L120 238L82 252Z" fill="#E6EDF1"></path><path d="M76 266L164 266L164 270L76 270Z" fill="#9FB2BE"></path></svg>`;
}
const ppos = (p, d = 30, left) => { const t = PT[p.t] || PT[''], g = 6, r = d / 2, L = r * (t.long ? 1.95 : 1.6), c = t.a === undefined ? 0 : Math.cos(t.a * Math.PI / 180) * (left ? -1 : 1), k = (v, e) => v < 0 ? v * e : v > 1 ? 1 + (v - 1) * e : v;
  const lo = g + Math.max(r, -c * L), hi = PP.w - g - Math.max(r, c * L);
  return [Math.min(hi, Math.max(lo, PP.zx + PP.zw * k(p.x, 0.8))), Math.min(PP.zy + PP.zh + 32, Math.max(g + r, PP.zy + PP.zh * k(p.y, 0.55)))]; };
function trail(p, left) {
  const [x, y] = ppos(p, 38, left), t = PT[p.t] || PT[''], s = left ? -1 : 1, a = t.a === undefined ? [-0.25 * s, 0.97] : [Math.cos(t.a * Math.PI / 180) * 0.62 * s, 0.78], x0 = 120 + 74 * s, y0 = Math.min(12, y - 74), cx = Math.min(PP.w - 14, Math.max(14, x - a[0] * 92)), cy = y - a[1] * 92; let o = '';
  for (let i = 0; i < 9; i++) { const q = i / 10, d = 5 + i * 0.95, X = (1 - q) * (1 - q) * x0 + 2 * q * (1 - q) * cx + q * q * x, Y = (1 - q) * (1 - q) * y0 + 2 * q * (1 - q) * cy + q * q * y; if (Math.hypot(X - x, Y - y) < 24) continue;
    o += box({ left: +(X - d / 2).toFixed(1), top: +(Y - d / 2).toFixed(1), width: +d.toFixed(1), height: +d.toFixed(1), borderRadius: '50%', background: '#FFFFFF', opacity: +(0.25 + 0.075 * i).toFixed(2) }, '', 'dot' + i); }
  return box({ left: 0, top: 0, width: PP.w, height: PP.h }, o, 'trail');
}
function pzone(d) {
  const list = d.pitches, n = list.length; let cells = '';
  for (let r = 0; r < 3; r++) for (let c = 0; c < 3; c++) cells += box({ left: PP.zx + c * 42 + 1, top: PP.zy + r * 54 + 1, width: 40, height: 52, background: 'rgba(214,228,236,0.17)' });
  const older = list.slice(0, -1).map((p, i) => { const [x, y] = ppos(p, 30, d.left); return pmark(i + 1, p.t, 30, { x, y, left: d.left, key: 'mark' + i }); }).join('');
  const last = n ? (() => { const p = list[n - 1], [x, y] = ppos(p, 38, d.left); return pmark(n, p.t, 38, { x, y, left: d.left, ring: '#FFFFFF', rw: 3.5, halo: 1, key: 'mark' + (n - 1) }); })() : '';
  return box({ left: 0, top: 0, width: PP.w, height: PP.h, background: 'linear-gradient(180deg, rgba(20,37,50,0.94) 0%, rgba(10,19,27,0.94) 100%)', clipPath: 'polygon(0 0, calc(100% - 14px) 0, 100% 14px, 100% 100%, 0 100%)' },
    ground(d) + cells + box({ left: PP.zx - 3, top: PP.zy - 3, width: PP.zw + 6, height: PP.zh + 6, border: `3px solid ${C.text}` }) + (d.fresh ? trail(list[n - 1], d.left) : '') + older + last +
    box({ left: 0, top: 0, width: PP.w, height: 3, background: grad(C.goldHi, C.goldLo, 90) }), 'pzone');
}
function ptile(p, n, left, gold) {
  const w = PP.lw, nm = p.t || '', c1 = gold ? C.ink : C.text;
  return box({ left: 0, top: 0, width: w, height: PP.tile, background: gold ? grad(C.goldHi, C.goldLo) : grad('#21394A', '#1A2D3B'), boxShadow: gold ? 'inset 0 1px 0 rgba(255,255,255,0.6)' : shade },
    pmark(n, p.t, 36, { x: (PT[p.t] || {}).a === undefined || Math.cos(PT[p.t].a * Math.PI / 180) * (left ? -1 : 1) < 0.1 ? 38 : 33, y: 44, left, ring: gold ? C.ink : '#FFFFFF', rw: 3 }) +
    (nm ? text(nm, { x: 74, y: 7, w: 124, h: 32, size: 28, color: c1 }) : '') +
    text(p.kmh, { x: 73, y: nm ? 35 : 20, w: 74, h: 48, size: 48, color: gold ? C.ink : C.gold }) + text('km/h', { x: 73 + (p.kmh < 100 ? 50 : 75), y: nm ? 41 : 26, w: 50, h: 48, size: 22, color: gold ? C.ink : C.mute }), gold ? 'tileGold' : 'tileDark');
}
function plist(d) {
  const n = d.pitches.length, w = PP.lw; if (!n) return '';
  const old = d.pitches.slice(0, -1).map((p, i) => [p, i + 1]).slice(-5), h = old.length * PP.row + PP.tile;
  const rows = old.map(([p, k], i) => box({ left: 0, top: i * PP.row, width: w, height: PP.row, background: i % 2 ? '#132430' : '#1A2D3B', borderBottom: `1px solid ${C.ink}` },
    pmark(k, p.t, 24, { x: 28, y: 17, left: d.left, rw: 2 }) + (p.t ? text(p.t, { x: 56, y: 0, w: 88, h: PP.row, size: 22 }) : '') + text(p.kmh, { x: 142, y: 0, w: 48, h: PP.row, size: 26, align: 'right' }))).join('');
  const cut = 'polygon(0 0, calc(100% - 14px) 0, 100% 14px, 100% 100%, 0 100%)', rh = old.length * PP.row, last = d.pitches[n - 1], prev = d.pitches[n - 2];
  return box({ left: PP.w, top: PP.h - h, width: w, height: h, overflow: 'hidden' },
    (old.length ? box({ left: 0, top: 0, width: w, height: rh, clipPath: cut }, rows + box({ left: 0, top: 0, width: w, height: 3, background: C.goldLo }), 'stack') : '') +
    box({ left: 0, top: rh, width: w, height: PP.tile, clipPath: old.length ? undefined : cut }, (d.film && d.fresh && prev ? ptile(prev, n - 1, d.left, false).replace('tileDark', 'tileOld') : '') + (d.fresh && !d.film ? '' : ptile(last, n, d.left, false)) + (d.fresh ? ptile(last, n, d.left, true) : ''), 'tile'), 'plist');
}
function pitchPanel(d, o = {}) {
  const n = d.pitches.length, lh = n ? Math.min(n - 1, 5) * PP.row + PP.tile : 0;
  return box({ left: o.x ?? PP.x, top: (o.bottom ?? PP.bottom) - PP.h, width: PP.w + (n ? PP.lw : 0), height: PP.h, transform: o.scale ? `scale(${o.scale})` : undefined, transformOrigin: 'left bottom' },
    box({ left: 0, top: 6, width: PP.w, height: PP.h - 6, boxShadow: drop }) + (n ? box({ left: PP.w, top: PP.h - lh + 8, width: PP.lw, height: lh - 8, boxShadow: drop }, '', 'lshadow') : '') + pzone(d) + plist(d), 'pp');
}
// ---------------------------------------------------------------- lower third, 860 wide
const LOW = { x: 48, bottom: 1044, w: 860 };
function lower(d, o = {}) {
  const c = C.team[d.side], main = 92, sub = d.kind === 'intro' ? (d.today && d.today.length ? 46 : 0) : d.kind === 'hr' ? 104 : 62, h = 36 + main + sub, tabW = Math.min(420, width(d.team, 24) + 56);
  let subHtml = '';
  if (d.kind === 'intro' && sub) {
    let x = 122; subHtml = text('TODAY', { x: 24, y: 0, w: 80, h: 46, size: 24, color: C.gold });
    d.today.forEach((r, i) => { const w = width(r.t, 25); subHtml += (i ? box({ left: x - 17, top: 13, width: 1, height: 20, background: C.line }) : '') + text(r.t, { x, y: 0, w: w + 4, h: 46, size: 25, color: r.hit ? C.gold : C.text }); x += w + 34; });
    subHtml = box({ left: 0, top: 36 + main, width: LOW.w, height: 46, background: '#1A2D3B' }, box({ left: 0, top: 0, width: LOW.w, height: 1, background: C.line }) + subHtml, 'sub');
  }
  if (d.kind === 'out') subHtml = box({ left: 0, top: 36 + main, width: LOW.w, height: 62, background: grad('#D2392A', '#A92418'), boxShadow: shade }, text(d.result, { x: 24, y: 0, w: 420, h: 62, size: 46, skew: -8 }) + (d.pitch ? text(d.pitch, { x: 440, y: 0, w: 396, h: 62, size: 30, align: 'right' }) : ''), 'sub');
  if (d.kind === 'hr') subHtml = box({ left: 0, top: 36 + main, width: LOW.w, height: 62, background: grad(C.goldHi, C.goldLo), boxShadow: 'inset 0 1px 0 rgba(255,255,255,0.6)' }, text(d.result, { x: 24, y: 0, w: 812, h: 62, size: 48, color: C.ink, skew: -8 }), 'sub') +
    box({ left: 0, top: 36 + main + 62, width: LOW.w, height: 42, background: '#1A2D3B' }, d.stats.map((t, i) => (i ? box({ left: 287 * i, top: 11, width: 1, height: 20, background: C.line }) : '') + text(t[0], { x: 24 + 287 * i, y: 0, w: 120, h: 42, size: 22, color: C.mute, dy: 1 }) + text(t[1], { x: 24 + 287 * i + width(t[0], 22) + 14, y: 0, w: 140, h: 42, size: 29 })).join(''), 'sub2');
  return box({ left: o.x ?? LOW.x, top: (o.bottom ?? LOW.bottom) - h, width: LOW.w, height: h },
    box({ left: 0, top: 36, width: LOW.w, height: h - 36, boxShadow: drop }, '', 'lowShadow') +
    box({ left: 0, top: 0, width: tabW, height: 37, background: grad(c.hi, c.lo), clipPath: 'polygon(0 0, calc(100% - 37px) 0, 100% 100%, 0 100%)' }, text(d.team, { x: 24, y: 0, w: tabW - 56, h: 36, size: 24 }), 'tab') +
    box({ left: 0, top: 36, width: LOW.w, height: main, background: grad('#16293700'.slice(0, 7), C.ink), overflow: 'hidden' },
      box({ left: 0, top: 0, width: 92, height: main, background: grad(c.hi, c.dk), boxShadow: shade }) + text(d.order, { x: 0, y: 3, w: 92, h: main - 3, size: 72, align: 'center', key: 'lowOrder', dy: -1 }) +
      text(d.name, { x: 116, y: 3, w: 510, h: main - 3, size: 54, key: 'lowName' }) +
      text(`BATTING ${d.order}${['TH', 'ST', 'ND', 'RD'][d.order] || 'TH'}`, { x: 640, y: 15, w: 196, h: 30, size: 23, align: 'right', color: C.mute }) + text(d.posLong, { x: 640, y: 46, w: 196, h: 34, size: 30, align: 'right', color: C.gold }) +
      box({ left: 0, top: 0, width: LOW.w, height: 3, background: grad(C.goldHi, C.goldLo, 90) }), 'lowMain') + subHtml, 'lower');
}
// ---------------------------------------------------------------- home run band, full width
function hrBand(d) {
  const c = C.team[d.side], word = (x, o) => text('HOME RUN', { x, y: 0, w: 560, h: 104, size: 112, skew: -8, align: 'center', min: 0.9, ...o });
  let ghosts = ''; for (let i = -2; i <= 3; i++) if (i) ghosts += word(426 + i * 620, { color: 'rgba(255,255,255,0.17)' });
  return box({ left: 0, top: 940, width: 1920, height: 104, boxShadow: '0 -8px 28px rgba(0,0,0,0.35)', background: `linear-gradient(90deg, ${c.dk} 0%, ${c.hi} 37%, ${c.dk} 74%)`, overflow: 'hidden' },
    box({ left: 0, top: 0, width: 1920, height: 104 }, box({ left: 0, top: 0, width: 1920, height: 104, WebkitMaskImage: 'linear-gradient(90deg, #000 0px, #000 300px, transparent 440px, transparent 972px, #000 1112px)', maskImage: 'linear-gradient(90deg, #000 0px, #000 300px, transparent 440px, transparent 972px, #000 1112px)' }, box({ left: 0, top: 0, width: 1920, height: 104 }, ghosts, 'hrGhost')) + word(426, { color: '#FFFFFF', shadow: '0 4px 0 rgba(10,19,27,0.55)', key: 'hrWord' })) +
    box({ left: 0, top: 0, width: 1920, height: 5, background: grad(C.goldHi, C.goldLo) }) + box({ left: 0, top: 99, width: 1920, height: 5, background: grad(C.goldHi, C.goldLo) }), 'hr');
}
// ---------------------------------------------------------------- score band, full width
function scoreBand(d) {
  const side = (k, x) => { const c = C.team[k], on = d.scored === k, l = k === 'away';
    return box({ left: x, top: 0, width: 960, height: 104, background: on ? `linear-gradient(${l ? 90 : 270}deg, ${c.dk} 0%, ${c.hi} 100%)` : `linear-gradient(${l ? 90 : 270}deg, ${C.ink} 0%, ${c.dk} 100%)` },
      text(d[k].name, { x: l ? 96 : 330, y: 0, w: 534, h: 104, size: 64, align: l ? 'right' : 'left', color: on ? C.text : '#D5DEE4' })); };
  const num = (k, x) => text(d[k].runs, { x, y: -36, w: 190, h: 136, size: 170, align: 'center', min: 0.7, color: d.scored === k ? C.gold : C.text, shadow: `0 0 2px ${C.ink}, 0 5px 0 ${C.ink}, 0 5px 12px rgba(0,0,0,0.55)`, key: 'band_' + k });
  return box({ left: 0, top: 940, width: 1920, height: 104 },
    box({ left: 0, top: 0, width: 1920, height: 104, boxShadow: '0 -8px 28px rgba(0,0,0,0.35)', overflow: 'hidden' }, side('away', 0) + side('home', 960) +
      box({ left: 0, top: 0, width: 1920, height: 4, background: grad(C.goldHi, C.goldLo) }) + box({ left: 0, top: 100, width: 1920, height: 4, background: grad(C.goldHi, C.goldLo) }), 'bandBody') +
    box({ left: 890, top: 25, width: 140, height: 54, background: C.ink, border: `2px solid ${C.gold}` }, tri(d.inning > 9 ? 24 : 36, 15, 24, d.half === 'top', C.gold) + text(d.inning, { x: d.inning > 9 ? 60 : 72, y: -2, w: 60, h: 54, size: 46 }), 'bandChip') +
    num('away', 672) + num('home', 1058) +
    (d.plus ? box({ left: d.scored === 'home' ? 1222 : 598, top: -40, width: 100, height: 41, background: grad(C.goldHi, C.goldLo) }, text('+' + d.plus, { x: 0, y: 0, w: 100, h: 40, size: 36, color: C.ink, align: 'center' }), 'bandPlus') : ''), 'band');
}
// ---------------------------------------------------------------- line score
function lineScore(d, o) {
  const w = o.w, nameW = o.nameW ?? 320, tot = 84, rowH = o.rowH ?? 58, head = 38, n = d.innings.length, area = w - nameW - tot * 3 - 6, cw = area / n;
  let s = box({ left: 0, top: 0, width: w, height: head, background: '#1A2D3B' });
  d.innings.forEach((r, i) => { const x = nameW + cw * i, cur = d.current === i;
    s += (cur ? box({ left: x, top: 0, width: cw, height: head + rowH * 2, background: '#254E60' }) : '') + text(d.first ? d.first + i : i + 1, { x, y: 0, w: cw, h: head, size: 25, align: 'center', color: cur ? '#8FE4FA' : C.mute });
    ['away', 'home'].forEach((k, j) => { const v = r[j]; if (v !== null) s += text(v, { x, y: head + rowH * j, w: cw, h: rowH, size: 42, align: 'center', color: v === 'X' ? C.mute : v > 0 ? C.gold : C.text }); }); });
  const tx = w - tot * 3; s += box({ left: tx - 6, top: 0, width: 6, height: head + rowH * 2, background: C.gold });
  ['R', 'H', 'E'].forEach((l, i) => { s += text(l, { x: tx + tot * i, y: 0, w: tot, h: head, size: 25, align: 'center', color: i ? C.mute : C.gold }); ['away', 'home'].forEach((k, j) => { s += text(d.totals[k][i], { x: tx + tot * i, y: head + rowH * j, w: tot, h: rowH, size: i ? 42 : 50, align: 'center', color: i ? C.text : C.gold }); }); });
  const rows = ['away', 'home'].map((k, j) => box({ left: 0, top: head + rowH * j, width: nameW, height: rowH, background: grad(C.team[k].hi, C.team[k].lo), boxShadow: shade }, text(d[k].name, { x: 24, y: 0, w: nameW - 40, h: rowH, size: 34 }))).join('');
  return box({ left: o.x, top: o.y, width: w, height: head + rowH * 2, background: grad(C.ink2, C.ink), boxShadow: drop, overflow: 'hidden' }, s + rows + box({ left: 0, top: head + rowH, width: w, height: 2, background: C.ink }) + box({ left: nameW, top: head + rowH, width: w - nameW, height: 1, background: C.line }), o.key || 'line');
}
const tabBar = (t, x, y, w, o = {}) => box({ left: x, top: y, width: w, height: 40, background: o.bg || grad(C.goldHi, C.goldLo), clipPath: 'polygon(0 0, calc(100% - 40px) 0, 100% 100%, 0 100%)' }, text(t, { x: 24, y: 0, w: w - 64, h: 40, size: 28, color: o.color || C.ink }), o.key);
function breakPanel(d) {
  const y = 890, h = 154;
  const next = box({ left: 1402, top: y, width: 470, height: h, background: grad(C.ink2, C.ink), boxShadow: drop }, d.next.map((p, i) => box({ left: 0, top: i * 51.33, width: 470, height: 51.33, background: i % 2 ? '#132430' : '#1A2D3B' }, box({ left: 0, top: 0, width: 52, height: 52, background: grad(C.team[d.nextSide].hi, C.team[d.nextSide].lo) }) + text(p.order, { x: 0, y: 0, w: 52, h: 51, size: 36, align: 'center' }) + text(p.name, { x: 70, y: 0, w: 300, h: 51, size: 33 }) + text(p.pos, { x: 380, y: 0, w: 72, h: 51, size: 28, align: 'right', color: C.gold }))).join(''), 'next');
  return tabBar(d.title, 48, y - 40, 330, { key: 'lineTab' }) + tabBar(d.nextTitle, 1402, y - 40, 330, { bg: grad(C.team[d.nextSide].hi, C.team[d.nextSide].lo), color: C.text, key: 'nextTab' }) + lineScore(d, { x: 48, y, w: 1330, nameW: 330 }) + next;
}
// ---------------------------------------------------------------- lineups before the game, final result
function lineups(d) {
  const panel = (k, x) => { const c = C.team[k], t = d[k], w = 888;
    return box({ left: x, top: 178, width: w, height: 794, background: grad('#132430', C.ink), boxShadow: drop },
      box({ left: 0, top: 0, width: w, height: 96, background: `linear-gradient(90deg, ${c.hi} 0%, ${c.dk} 100%)`, boxShadow: shade }, text(t.name, { x: 32, y: 0, w: 640, h: 96, size: 56 }) + text(k === 'away' ? 'AWAY' : 'HOME', { x: 690, y: 0, w: 166, h: 96, size: 30, align: 'right', color: 'rgba(255,255,255,0.86)' })) +
      t.list.map((p, i) => box({ left: 0, top: 96 + i * 68, width: w, height: 68, background: i % 2 ? 'rgba(255,255,255,0.045)' : 'transparent' }, text(i + 1, { x: 24, y: 0, w: 60, h: 68, size: 46, align: 'center', color: C.text }) + text(p[0], { x: 108, y: 0, w: 96, h: 68, size: 34, color: C.gold }) + text(p[1], { x: 216, y: 0, w: 640, h: 68, size: 42 }))).join('') +
      box({ left: 0, top: 96 + 9 * 68, width: w, height: 86, background: '#1F3646', borderTop: `2px solid ${C.gold}` }, text('PITCHER', { x: 32, y: 0, w: 160, h: 84, size: 28, color: C.gold }) + text(t.pitcher, { x: 216, y: 0, w: 640, h: 84, size: 46 })), 'lu_' + k); };
  return box({ left: 48, top: 84, width: 1824, height: 78 }, text('STARTING LINEUPS', { x: 0, y: 0, w: 1200, h: 78, size: 76, shadow: '0 3px 10px rgba(0,0,0,0.6)' })) + panel('away', 48) + panel('home', 984);
}
const tabWin = (k, y) => { const l = k === 'away'; return box({ left: l ? 48 : 1692, top: y - 48, width: 180, height: 49, background: grad(C.goldHi, C.goldLo), clipPath: l ? 'polygon(0 0, calc(100% - 49px) 0, 100% 100%, 0 100%)' : 'polygon(49px 0, 100% 0, 100% 100%, 0 100%)' }, text('WIN', { x: l ? 0 : 40, y: 0, w: 140, h: 49, size: 40, color: C.ink, align: 'center' }), 'win'); };
function finalPanel(d) {
  const y = 674, side = (k, x) => { const c = C.team[k], win = d.winner === k, l = k === 'away';
    return box({ left: x, top: 0, width: 912, height: 196, background: win ? `linear-gradient(${l ? 90 : 270}deg, ${c.lo} 0%, ${c.hi} 100%)` : `linear-gradient(${l ? 90 : 270}deg, ${C.ink} 0%, ${c.dk} 100%)`, boxShadow: shade },
      text(d[k].name, { x: l ? 40 : 300, y: 0, w: 572, h: 196, size: 66, align: l ? 'right' : 'left', color: win ? C.text : '#C9D4DB' }) +
      text(d[k].runs, { x: l ? 640 : 72, y: 0, w: 200, h: 196, size: 190, align: 'center', min: 0.7, color: win ? C.gold : '#D5DEE4', dy: -4, shadow: '0 6px 0 rgba(10,19,27,0.55)' })); };
  return box({ left: 48, top: y, width: 1824, height: 196, boxShadow: drop, overflow: 'hidden' }, side('away', 0) + side('home', 912) + box({ left: 0, top: 0, width: 1824, height: 5, background: grad(C.goldHi, C.goldLo) }), 'final') + tabWin(d.winner, y) +
    box({ left: 872, top: y + 66, width: 176, height: 64, background: C.ink, border: `2px solid ${C.gold}` }, text('FINAL', { x: 0, y: -2, w: 172, h: 64, size: 46, align: 'center', color: C.gold })) +
    lineScore(d, { x: 48, y: y + 212, w: 1824, nameW: 440, rowH: 60, key: 'line' });
}
root.P = { C, F, BUG, PP, PT, LOW, width, css, box, text, grad, tri, bases, lamps, bug, speed, pmark, pitchPanel, lower, hrBand, scoreBand, lineScore, breakPanel, lineups, finalPanel, tabBar, core, strips };
})(typeof window !== 'undefined' ? window : globalThis);
