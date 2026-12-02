// 自动定位截图里队伍栏那四行名字的框 —— 不再按 16:9 比例猜（上一轮就是这么切错的）。
// 做法：名字是半透明白字，在画面右侧一条竖直带里按行统计"接近纯白"的像素数，成带的就是文字行。
import fs from 'node:fs';
import zlib from 'node:zlib';

const file = process.argv[2];

function decode(buf) {
  let p = 8, ihdr = null; const idat = [];
  while (p < buf.length) {
    const len = buf.readUInt32BE(p), type = buf.toString('ascii', p + 4, p + 8);
    const body = buf.subarray(p + 8, p + 8 + len);
    if (type === 'IHDR') ihdr = { w: body.readUInt32BE(0), h: body.readUInt32BE(4), depth: body[8], color: body[9], interlace: body[12] };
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
console.log(`图 ${img.w}x${img.h}（宽高比 ${(img.w / img.h).toFixed(2)}）通道 ${img.ch}`);

// 只看右侧 0.70~0.95 宽度这一条竖直带（名字都在那里）
const x0 = Math.floor(img.w * 0.70), x1 = Math.floor(img.w * 0.95);
const rows = [];
for (let y = 0; y < img.h; y++) {
  let n = 0;
  for (let x = x0; x < x1; x++) {
    const [r, g, b] = at(x, y);
    if (r > 205 && g > 205 && b > 205) n++;
  }
  rows.push(n);
}

const thr = 8;
const bands = [];
let s = -1;
for (let y = 0; y < img.h; y++) {
  if (rows[y] >= thr) { if (s < 0) s = y; }
  else if (s >= 0) { if (y - s >= 12) bands.push([s, y]); s = -1; }
}
if (s >= 0) bands.push([s, img.h]);

// 合并相邻带、丢掉太矮的
const merged = [];
for (const b of bands) {
  if (merged.length && b[0] - merged.at(-1)[1] < 8) { merged.at(-1)[1] = b[1]; continue; }
  merged.push([...b]);
}

for (const [a, z] of merged.filter(([a2, z2]) => z2 - a2 >= 16)) {
  // 这一带里，水平方向哪些列有白字 ⇒ 定出左右边界
  let l = img.w, r = 0;
  for (let x = x0; x < x1; x++) {
    let n = 0;
    for (let y = a; y < z; y++) { const [rr, gg, bb] = at(x, y); if (rr > 205 && gg > 205 && bb > 205) n++; }
    if (n > 0) { l = Math.min(l, x); r = Math.max(r, x); }
  }
  const pad = 4;
  console.log(`带 y=${a}..${z} 高=${z - a} 文字列 x=${l}..${r} 宽=${r - l}  ⇒ 建议框 ${l - pad},${a - pad} ${r - l + pad * 2}x${z - a + pad * 2}`);
}
