// The colours of the 18 team patterns (docs/development/team-colors.md), worked out from two or three colours each.
//   node team_colors.js          writes them into StadiumColorsBehaviour.cs (between its "team colours" marks)
//   node team_colors.js --check  only compares, and lists the lowest contrast of every pair of roles that meet
const fs = require('fs'), path = require('path');
const FILE = path.resolve(__dirname, '../../Packages/org.vvbc.core/Runtime/Match/StadiumColorsBehaviour.cs');

// Name, main colour, accent (words and numbers on dark), dark end (else made from the main colour), the least brightness of a surface.
// The order is the pattern's number: TeamColorRules.PatternName, and the number that is synced.
const PATTERNS = [
  ['ORANGE', '#f97709', '#ffd21f', '#0c0806'], ['YELLOW', '#fce300', '#fce300', '#060606'], ['RED', '#e70012', '#ffffff'],
  ['CRIMSON', '#7d001a', '#f8b500'], ['PINK', '#c7004e', '#ffc2d8', '#160309'], ['PURPLE', '#5f259f', '#c4ced4'],
  ['BLUE', '#003377', '#8db8ff'], ['NAVY GOLD', '#004583', '#ecb819'], ['NAVY RED', '#01214b', '#ff6f62'],
  ['OCEAN', '#016299', '#7fd0ff'], ['SKY', '#6cace4', '#f5d130', '#0c2340'], ['TEAL', '#008489', '#30ced8'],
  ['GREEN', '#00a051', '#fff100', '#0f1350'], ['FOREST', '#003831', '#efb21e'], ['GOLD', '#a27b0a', '#e6c35a', '#000019'],
  ['BROWN', '#473729', '#ffc425', '#17110d'], ['BLACK', '#1b1b1d', '#ff4a45', '#050505', .011], ['WHITE', '#e5e1e6', '#ffffff', '#101820'],
];
const INK = '#0e1618', WHITE = '#ffffff';

const bytes = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16) / 255);
const hex = v => '#' + v.map(x => Math.round(Math.min(1, Math.max(0, x)) * 255).toString(16).padStart(2, '0')).join('');
const linear = x => x <= .04045 ? x / 12.92 : ((x + .055) / 1.055) ** 2.4;
const seen = x => x <= .0031308 ? x * 12.92 : 1.055 * x ** (1 / 2.4) - .055;
const sum = v => .2126 * v[0] + .7152 * v[1] + .0722 * v[2];
const brightness = h => sum(bytes(h).map(linear));
const contrast = (a, b) => { const x = brightness(a), y = brightness(b); return (Math.max(x, y) + .05) / (Math.min(x, y) + .05); };
const mix = (a, b, k) => { const x = bytes(a), y = bytes(b); return hex(x.map((v, i) => v + (y[i] - v) * k)); };

// The same colour at another brightness; yellow leans towards amber as it gets darker, so that it does not turn olive.
function at(h, want) {
  let v = bytes(h).map(linear);
  if (want < sum(v)) {
    const [r, g, b] = v;
    if (r > b * 4 && g > r * .3) v = [r, g * (g > r * .5 ? .72 : 1), b];
  }
  const scale = want / sum(v);
  v = v.map(x => x * scale);
  const top = Math.max(...v);
  if (top > 1) {
    v = v.map(x => x / top);
    const k = (want - sum(v)) / (1 - sum(v));
    v = v.map(x => x + (1 - x) * k);
  }
  return hex(v.map(seen));
}
const between = (h, low, high) => brightness(h) < low ? at(h, low) : brightness(h) > high ? at(h, high) : h;

// In the order of TeamColorRules.Role*.
const ROLES = ['Surface', 'Stripe', 'OnSurface', 'Panel', 'Side', 'OnSide', 'Accent', 'Row', 'RowQuiet', 'BandDark', 'BandPeak', 'BandWord', 'Cloth', 'OnCloth', 'DarkCloth', 'OnDarkCloth'];
// LED bands: a glow between the dark end and the team's colour, the words on it.
function bandOf(main, accent, end, floor, light) {
  const peak = between(main, Math.max(.022, floor), light ? .075 : .155);
  return [end, peak, contrast(accent, peak) >= 3 ? accent : WHITE];
}
// The crowd's clothes: the main colour itself, only a very dark one a little brighter, so that the folds stay visible.
function clothOf(name, main, accent, end) {
  const cloth = name === 'BLACK' ? '#26262a' : between(main, .04, 1);
  let dark = end, k = 0;
  while (brightness(dark) < .011) dark = mix(end, WHITE, k += .005);
  const on = contrast(cloth, WHITE) >= 3.4 ? WHITE : dark;
  return [cloth, on, dark, contrast(cloth, dark) >= 4.5 ? cloth : contrast(accent, dark) >= 4.5 ? accent : WHITE];
}
function rolesOf([name, main, accent, dark, floor = .045]) {
  const surface = between(main, floor, 1), onSurface = contrast(surface, WHITE) >= 3.4 ? WHITE : INK;
  const end = dark || at(main, .004);
  // A yellow, sky or white team: its dark panels are nearly black instead of a muddy shade of it.
  const light = brightness(main) > .36 && onSurface === INK;
  const side = light ? surface : between(main, floor < .045 ? .03 : .06, .17), row = between(main, .06, .17);
  let lift = .16;
  while (contrast(mix(surface, WHITE, lift), onSurface) < 3.05) lift -= .01;
  return [surface, mix(surface, WHITE, lift), onSurface, light ? mix(end, main, .1) : between(main, Math.min(.03, floor), .06),
    side, light ? onSurface : WHITE, accent, row, mix('#000000', row, .59), ...bandOf(main, accent, end, floor, light), ...clothOf(name, main, accent, end)];
}
module.exports = { PATTERNS, ROLES, rolesOf, contrast };
if (require.main !== module) return;

const table = PATTERNS.map(rolesOf);
const lines = table.map((roles, i) => '        ' + roles.map(h => '0x' + h.slice(1)).join(', ') + ',   // ' + i + ' ' + PATTERNS[i][0]).join('\n');
const source = fs.readFileSync(FILE, 'utf8'), marks = /(        \/\/ <team colours>[^\n]*\n)[\s\S]*?(        \/\/ <\/team colours>)/;
if (!marks.test(source)) throw new Error('no team colours marks in ' + FILE);
const made = source.replace(marks, (_, a, b) => a + lines + '\n' + b);
// What stands on what: the movies (back-screen-movies.md) and the boards. Every pair of every pattern has to reach 3.
const R = Object.fromEntries(ROLES.map((r, i) => [r, i]));
const MEET = [['OnSurface', 'Surface'], ['OnSurface', 'Stripe'], ['OnSide', 'Side'], [WHITE, 'Panel'], ['Accent', 'Panel'], ['Accent', INK], ['Accent', '#24353a'],
  ['#14201f', 'Accent'], [WHITE, 'Row'], ['#f6f7f3', 'RowQuiet'], ['#93a5a6', 'RowQuiet'], ['#f4efdf', 'Panel'],
  [WHITE, 'BandPeak'], ['BandWord', 'BandPeak'], ['OnCloth', 'Cloth'], ['OnDarkCloth', 'DarkCloth']];
let low = false;
for (const [on, ground] of MEET) {
  const of = (x, i) => x[0] === '#' ? x : table[i][R[x]];
  const values = table.map((_, i) => contrast(of(on, i), of(ground, i))), least = Math.min(...values);
  low = low || least < 3;
  console.log(`${on} on ${ground}: ${least.toFixed(2)} (${PATTERNS[values.indexOf(least)][0]})${least < 3 ? '   TOO LOW' : ''}`);
}
if (process.argv.includes('--check')) console.log(made === source ? 'StadiumColorsBehaviour.cs is current' : 'StadiumColorsBehaviour.cs DIFFERS: run node team_colors.js');
else fs.writeFileSync(FILE, made);
if (low || process.argv.includes('--check') && made !== source) process.exitCode = 1;
