// Writes the broadcast graphics' plates, marks and lamps from the design (parts.js) into one
// transparent image at twice the design size, and the sprite table next to it:
//   node Tools/VVBC.BroadcastGraphics/export.js
// -> Packages/org.vvbc.core/Runtime/Textures/BroadcastGraphics.png and BroadcastGraphics.json
//    (name, x, y, w, h from the top left and the 9-slice border, in image pixels).
// VVBC > Broadcast > Rebuild Graphics imports both. The texts are not in the image: they are
// TextMeshPro labels. Needs Chrome (cdp.js).
const fs = require('fs'), os = require('os'), path = require('path');
require('./parts.js');
const cdp = require('./cdp.js');
const { P } = globalThis, { C, box, grad } = P;
const OUT = path.join(__dirname, '../../Packages/org.vvbc.core/Runtime/Textures');
const SCALE = 2, SIDE = 1024, GAP = 4;
const SHADE = 'inset 0 1px 0 rgba(255,255,255,0.14)', SHINE = 'inset 0 1px 0 rgba(255,255,255,0.6)', DROP = '0 6px 18px rgba(0,0,0,0.42)';
const CUT = 'polygon(0 0, calc(100% - 14px) 0, 100% 14px, 100% 100%, 0 100%)';

// Unity mixes in linear light, the design in sRGB: a dark plate or shadow you can see through needs
// more alpha there to look the same, 1 - (1 - a)^2.2.
const LINEAR = Array.from({ length: 65 }, (_, i) => (1 - Math.pow(1 - i / 64, 2.2)).toFixed(4)).join(' ');
const dark = html => `<div style="position:absolute;inset:0;filter:url(#linear)">${html}</div>`;

const sprites = [], add = (name, w, h, html, border = 0) => sprites.push({ name, w, h, html, border });
const team = { name: '', runs: '' };
const state = half => ({ half, inning: '', away: team, home: team, balls: 0, strikes: 0, outs: 0, bases: [0, 0, 0], pitcher: { name: '', count: null }, batter: { order: '', name: '', pos: '' } });

// Score bug.
for (const half of ['top', 'bot']) {
  add('Core_' + half, 460, 104, P.core(state(half)));
  add('Strips_' + half, 460, 68, P.strips(state(half)));
}
add('GoldLine', 460, 3, box({ left: 0, top: 0, width: 460, height: 3, background: grad(C.goldHi, C.goldLo, 90) }));
add('Base', 34, 34, box({ left: 6, top: 6, width: 22, height: 22, transform: 'rotate(45deg)', background: grad(C.goldHi, C.goldLo, 135) }));
for (const [name, color] of [['Ball', C.ball], ['Strike', C.strike], ['Out', C.out]]) add('Lamp_' + name, 21, 21, P.lamps(1, 1, 1, 1, color, 19, 22));
add('Shadow', 120, 120, dark(box({ left: 30, top: 30, width: 60, height: 60, boxShadow: DROP })), 54);

// Pitch panel: the zone by the batter's side and team, the list's rows and tiles, the path's dot.
for (const bats of ['L', 'R']) for (const side of ['away', 'home'])
  add(`Zone_${bats}_${side}`, 240, 288, dark(`<div class="zone" style="position:absolute;left:-48px;top:-756px">${P.pitchPanel({ pitches: [], bats, side })}</div>`));
const row = (color, cut) => box({ left: 0, top: 0, width: 204, height: 34, clipPath: cut ? CUT : undefined }, box({ left: 0, top: 0, width: 204, height: 34, background: color, borderBottom: `1px solid ${C.ink}` }) + (cut ? box({ left: 0, top: 0, width: 204, height: 3, background: C.goldLo }) : ''));
add('Row_first', 204, 34, row('#1A2D3B', true));
add('Row_even', 204, 34, row('#1A2D3B'));
add('Row_odd', 204, 34, row('#132430'));
const tile = (gold, cut) => box({ left: 0, top: 0, width: 204, height: 88, clipPath: cut ? CUT : undefined, background: gold ? grad(C.goldHi, C.goldLo) : grad('#21394A', '#1A2D3B'), boxShadow: gold ? SHINE : SHADE });
add('Tile_dark', 204, 88, tile(false)); add('Tile_dark_cut', 204, 88, tile(false, true));
add('Tile_gold', 204, 88, tile(true)); add('Tile_gold_cut', 204, 88, tile(true, true));
add('Dot', 16, 16, box({ left: 1, top: 1, width: 14, height: 14, borderRadius: '50%', background: '#FFFFFF' }));

// Pitch marks in the order of PitchType, then the unknown type: on the zone, the newest pitch, on the dark and on the gold tile.
const TYPES = ['4-SEAM', '2-SEAM', 'SINKER', 'CUTTER', 'SLIDER', 'SWEEPER', 'CURVE', 'SPLIT', 'CHANGE', 'KNUCKLE', ''];
// Each cell is the mark's circle and `pad` around it (the halo of the long tip needs more), its centre in the cell's.
for (const [name, d, pad, look] of [['Zone', 30, 18, {}], ['Last', 38, 24, { ring: '#FFFFFF', rw: 3.5, halo: 1 }], ['Dark', 36, 18, { ring: '#FFFFFF', rw: 3 }], ['Gold', 36, 18, { ring: C.ink, rw: 3 }]])
  TYPES.forEach((type, i) => add(`Mark${name}_${i}`, d + pad * 2, d + pad * 2, P.pmark('', type, d, { x: d / 2 + pad, y: d / 2 + pad, left: false, ...look })));

// Shelves, highest first.
let x = GAP, y = GAP, shelf = 0;
for (const s of [...sprites].sort((a, b) => b.h - a.h || b.w - a.w)) {
  if (x + s.w + GAP > SIDE) { x = GAP; y += shelf + GAP; shelf = 0; }
  s.x = x; s.y = y; x += s.w + GAP; shelf = Math.max(shelf, s.h);
}
if (y + shelf + GAP > SIDE) throw new Error('the sprites do not fit: ' + (y + shelf + GAP));

(async () => {
  const work = fs.mkdtempSync(path.join(os.tmpdir(), 'vvbc-broadcast-'));
  const html = '<!doctype html><meta charset=utf-8><style>body{margin:0}span{visibility:hidden}svg{overflow:visible}.zone>div>div:first-child{display:none}</style>' +
    `<svg width="0" height="0" style="position:absolute"><filter id="linear" x="0" y="0" width="1" height="1" color-interpolation-filters="sRGB"><feComponentTransfer><feFuncA type="table" tableValues="${LINEAR}"/></feComponentTransfer></filter></svg>` +
    sprites.map(s => `<div style="position:absolute;left:${s.x}px;top:${s.y}px;width:${s.w}px;height:${s.h}px;overflow:hidden">${s.html}</div>`).join('');
  fs.writeFileSync(path.join(work, 'atlas.html'), html);
  const b = await cdp.open(work, 9341);
  await b.size(SIDE, SIDE, SCALE);
  await b.send('Emulation.setDefaultBackgroundColorOverride', { color: { r: 0, g: 0, b: 0, a: 0 } });
  await b.go('file:///' + work.replace(/\\/g, '/') + '/atlas.html');
  await b.shot(path.join(work, 'plain.png'), { clip: { x: 0, y: 0, width: SIDE, height: SIDE, scale: 1 } });
  // The plates stand edge to edge: their outermost pixels go on into the gap, or the picture behind
  // shows through along the joints where Unity mixes an edge with the empty pixels next to it.
  const plates = sprites.filter(s => /^(Core|Strips|GoldLine|Zone|Row|Tile)/.test(s.name)).map(s => [s.x, s.y, s.w, s.h].map(v => v * SCALE));
  const edge = GAP * SCALE / 2, size = SIDE * SCALE;
  fs.writeFileSync(path.join(work, 'edges.html'), `<!doctype html><meta charset=utf-8><style>body{margin:0}canvas,img{display:block;position:absolute;left:0;top:0}</style><img src="plain.png"><canvas width="${size}" height="${size}"></canvas><script>
onload = () => { const i = document.querySelector('img'), g = document.querySelector('canvas').getContext('2d'), e = ${edge}; g.imageSmoothingEnabled = false;
for (const [x, y, w, h] of ${JSON.stringify(plates)}) for (const [sx, sw, dx, dw] of [[x, 1, x - e, e], [x, w, x, w], [x + w - 1, 1, x + w, e]]) for (const [sy, dy] of [[y, y - e], [y + h - 1, y + h]]) g.drawImage(i, sx, sy, sw, 1, dx, dy, dw, e);
for (const [x, y, w, h] of ${JSON.stringify(plates)}) for (const [sx, dx] of [[x, x - e], [x + w - 1, x + w]]) g.drawImage(i, sx, y, 1, h, dx, y, e, h); }</script>`);
  await b.size(size, size, 1);
  await b.go('file:///' + work.replace(/\\/g, '/') + '/edges.html');
  await b.shot(path.join(OUT, 'BroadcastGraphics.png'), { clip: { x: 0, y: 0, width: size, height: size, scale: 1 } });
  await b.close();
  const table = sprites.map(s => ({ name: s.name, x: s.x * SCALE, y: s.y * SCALE, w: s.w * SCALE, h: s.h * SCALE, border: s.border * SCALE }));
  fs.writeFileSync(path.join(OUT, 'BroadcastGraphics.json'), JSON.stringify({ size: SIDE * SCALE, scale: SCALE, sprites: table }, null, 1) + '\n');
  console.log(sprites.length + ' sprites, lowest at ' + (y + shelf + GAP) + ' of ' + SIDE);
})();
