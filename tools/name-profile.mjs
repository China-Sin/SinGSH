// 逐列量名字：把一行带里「接近纯白」的像素按列统计，打出连续段。
// 目的：看名字的字形到底压在哪些 x 上，和程序用的条带（右沿距屏幕右 0.132h、宽 0.1343h）对不对得上。
import fs from 'node:fs';
import zlib from 'node:zlib';

const file = process.argv[2];
const x0 = +(process.argv[3] ?? 3150), x1 = +(process.argv[4] ?? 3700);

function decode(buf) {
  let p = 8, ihdr = null; const idat = [];
  while (p < buf.length) {
    const len = buf.readUInt32BE(p), type = buf.toString('ascii', p + 4, p + 8);
    const body = buf.subarray(p + 8, p + 8 + len);
    if (type === 'IHDR') ihdr = { w: body.readUInt32BE(0), h: body.readUInt32BE(4), depth: body[8], color: body[9] };
    else if (type === 'IDAT') idat.push(body);
    else if (type === 'IEND') break;
    p += 12 + len;
  }
  const ch = { 0: 1, 2: 3, 3: 1, 4: 2, 6: 4 }[ihdr.color];
  const raw = zlib.inflateSync(Buffer.concat(idat));
  const stride = ihdr.w * ch, px = Buffer.alloc(stride * ihdr.h);
  let pos = 0;
  const paeth = (a, b, c) => { const q = a + b - c, pa = Math.abs(q - a), pb = Math.abs(q - b), pc = Math.abs(q - c); return pa <= pb && pa <= pc ? a : pb <= pc ? b : c; };
  for (let y = 0; y < ihdr.h; y++) {
    const ft = raw[pos++];
    for (let x = 0; x < stride; x++) {
      const v = raw[pos++];
      const a = x >= ch ? px[y * stride + x - ch] : 0;
      const b = y > 0 ? px[(y - 1) * stride + x] : 0;
      const c = x >= ch && y > 0 ? px[(y - 1) * stride + x - ch] : 0;
      px[y * stride + x] = (ft === 0 ? v : ft === 1 ? v + a : ft === 2 ? v + b : ft === 3 ? v + ((a + b) >> 1) : v + paeth(a, b, c)) & 0xff;
    }
  }
  return { ...ihdr, ch, px, stride };
}

const img = decode(fs.readFileSync(file));
const at = (x, y) => { const i = y * img.stride + x * img.ch; return [img.px[i], img.px[i + 1], img.px[i + 2]]; };

// 半透明白字：三通道都高、且彼此接近（彩色图标不满足）
const white = (x, y) => { const [r, g, b] = at(x, y); const mn = Math.min(r, g, b), mx = Math.max(r, g, b); return mn > 190 && mx - mn < 40; };

const bands = [];
let s = -1;
for (let y = 460; y < 1200; y++) {
  let n = 0;
  for (let x = x0; x < x1; x++) if (white(x, y)) n++;
  if (n >= 6) { if (s < 0) s = y; }
  else if (s >= 0) { if (y - s >= 20) bands.push([s, y]); s = -1; }
}
if (s >= 0) bands.push([s, 1200]);

const stripR = img.w - Math.round(img.h * 0.132);
const stripW = Math.round(img.h * 0.1343);
const stripL = stripR - stripW;
console.log(`图 ${img.w}x${img.h}  程序条带 x=${stripL}..${stripR} 宽=${stripW}`);

for (const [a, z] of bands) {
  const runs = [];
  let rs = -1;
  for (let x = x0; x < x1; x++) {
    let n = 0;
    for (let y = a; y < z; y++) if (white(x, y)) n++;
    if (n > 0) { if (rs < 0) rs = x; }
    else if (rs >= 0) { runs.push([rs, x - 1]); rs = -1; }
  }
  if (rs >= 0) runs.push([rs, x1 - 1]);
  const gapMerge = [];
  for (const r of runs) {
    if (gapMerge.length && r[0] - gapMerge.at(-1)[1] <= 6) { gapMerge.at(-1)[1] = r[1]; continue; }
    gapMerge.push([...r]);
  }
  console.log(`\n带 y=${a}..${z} 高=${z - a}`);
  for (const [l, r] of gapMerge) {
    const inStrip = l >= stripL && r <= stripR;
    const clipped = r > stripR && l < stripR ? '被右沿切' : l < stripL && r > stripL ? '横跨左沿' : l > stripR ? '整段在条带右边外' : r < stripL ? '整段在条带左边外' : inStrip ? '完整在条带内' : '?';
    console.log(`  段 x=${l}..${r} 宽=${r - l + 1}  ${clipped}`);
  }
}
