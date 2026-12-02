// 只量名字：横向限定在「名字区」（避开左边的技能图标和右边的人物头像），
// 先按行找出文字带，再对每条带量列范围，最后和程序用的裁剪框逐行对比。
import fs from 'node:fs';
import zlib from 'node:zlib';

const file = process.argv[2];
const NAME_L = +(process.argv[3] ?? 3300), NAME_R = +(process.argv[4] ?? 3535);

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
const white = (x, y) => { const i = y * img.stride + x * img.ch; const r = img.px[i], g = img.px[i + 1], b = img.px[i + 2]; return Math.min(r, g, b) > 190 && Math.max(r, g, b) - Math.min(r, g, b) < 40; };

// 程序那套比例
const stripW = Math.round(img.h * 0.1343);
const stripH = Math.max(18, Math.round(img.h * 0.042));
const stripL = img.w - Math.round(img.h * 0.132) - stripW;
const stripR = stripL + stripW;

const prof = [];
for (let y = 0; y < img.h; y++) { let n = 0; for (let x = NAME_L; x <= NAME_R; x++) if (white(x, y)) n++; prof.push(n); }

const bands = [];
let s = -1;
for (let y = 400; y < 1300; y++) {
  if (prof[y] >= 4) { if (s < 0) s = y; }
  else if (s >= 0) { if (y - s >= 18) bands.push([s, y - 1]); s = -1; }
}

console.log(`图 ${img.w}x${img.h}  名字测量区 x=${NAME_L}..${NAME_R}`);
console.log(`程序条带 x=${stripL}..${stripR}（宽 ${stripW}）  高 ${stripH}`);
bands.sort((a, b) => a[0] - b[0]);
bands.forEach(([a, z], i) => {
  const slot = i + 1;
  const boxY = Math.round(2160 * (0.246 + (slot - 1) * 0.0865) - stripH / 2.0);
  let l = 1e9, r = -1;
  for (let x = NAME_L; x <= NAME_R; x++) { let n = 0; for (let y = a; y <= z; y++) if (white(x, y)) n++; if (n > 0) { l = Math.min(l, x); r = Math.max(r, x); } }
  const coverY = (a >= boxY && z <= boxY + stripH - 1);
  const coverX = (l >= stripL && r <= stripR);
  console.log(
    `\n第 ${slot} 行  名字 y=${a}..${z}（高 ${z - a + 1}，中心 ${((a + z) / 2).toFixed(1)}）  x=${l}..${r}（宽 ${r - l + 1}）` +
    `\n  程序框  y=${boxY}..${boxY + stripH - 1}（中心 ${(boxY + stripH / 2 - 0.5).toFixed(1)}）  x=${stripL}..${stripR}` +
    `\n  纵向：上边${a - boxY >= 0 ? '余' : '缺'}${Math.abs(a - boxY)}px，下边${boxY + stripH - 1 - z >= 0 ? '余' : '缺'}${Math.abs(boxY + stripH - 1 - z)}px` +
    `\n  横向：左边${l - stripL >= 0 ? '余' : '缺'}${Math.abs(l - stripL)}px，右边${stripR - r >= 0 ? '余' : '缺'}${Math.abs(stripR - r)}px` +
    `${coverY && coverX ? '  ✓ 完整包住' : '  ✗ 包不住'}`
  );
});
