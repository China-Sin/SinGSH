// 把两张截图的四行队伍栏各裁一条，纵向拼成一张小图，方便我直接看清「名字到底印在哪」。
// 每条都打上程序用的裁剪框边界（红=左右沿，黄=上下沿）。
import fs from 'node:fs';
import zlib from 'node:zlib';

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

function encodeRGB(w, h, rgb) {
  const stride = w * 3, raw = Buffer.alloc((stride + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (stride + 1)] = 0; rgb.copy(raw, y * (stride + 1) + 1, y * w * 3, y * w * 3 + w * 3); }
  const table = [];
  for (let n = 0; n < 256; n++) { let c = n; for (let i = 0; i < 8; i++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; table[n] = c >>> 0; }
  const chunk = (type, data) => {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
    let crc = 0xffffffff;
    for (const b of body) crc = table[(crc ^ b) & 0xff] ^ (crc >>> 8);
    const tail = Buffer.alloc(4); tail.writeUInt32BE((crc ^ 0xffffffff) >>> 0);
    return Buffer.concat([len, body, tail]);
  };
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4);
  ihdr[8] = 8; ihdr[9] = 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

const CW = 560, X0 = 3140, CH = 96, GAP = 6;
const items = [];

for (const tag of ['namepos-1', 'namepos-2']) {
  const src = decode(fs.readFileSync(`data/${tag}.png`));
  const stripW = Math.round(src.h * 0.1343), stripH = Math.max(18, Math.round(src.h * 0.042));
  const stripL = src.w - Math.round(src.h * 0.132) - stripW;
  for (let slot = 1; slot <= 4; slot++) {
    const boxY = Math.round(src.h * (0.246 + (slot - 1) * 0.0865) - stripH / 2);
    items.push({ src, tag, slot, boxY, stripL, stripW, stripH });
  }
}

const H = items.length * (CH + GAP);
const canvas = Buffer.alloc(CW * H * 3);
for (let i = 0; i < CW * H * 3; i += 3) { canvas[i] = 20; canvas[i + 1] = 20; canvas[i + 2] = 30; }

for (let n = 0; n < items.length; n++) {
  const it = items[n];
  for (let y = 0; y < CH; y++) {
    for (let x = 0; x < CW; x++) {
      const sx = X0 + x, sy = it.boxY - 3 + y;
      if (sx >= it.src.w || sy >= it.src.h) continue;
      const si = sy * it.src.stride + sx * it.src.ch, di = (n * (CH + GAP) + y) * CW * 3 + x * 3;
      canvas[di] = it.src.px[si]; canvas[di + 1] = it.src.px[si + 1]; canvas[di + 2] = it.src.px[si + 2];
    }
  }
  const off = (l) => l - X0;
  for (const [x, col] of [[off(it.stripL), [255, 60, 60]], [off(it.stripL + it.stripW - 1), [255, 60, 60]]]) {
    for (let y = 0; y < CH; y++) { const i = (n * (CH + GAP) + y) * CW * 3 + x * 3; canvas[i] = col[0]; canvas[i + 1] = col[1]; canvas[i + 2] = col[2]; }
  }
  for (const [y, col] of [[3 + 0, [240, 220, 40]], [3 + it.stripH - 1, [240, 220, 40]]]) {
    for (let x = 0; x < CW; x++) { const i = (n * (CH + GAP) + y) * CW * 3 + x * 3; canvas[i] = col[0]; canvas[i + 1] = col[1]; canvas[i + 2] = col[2]; }
  }
}

const out = `data/namepos-montage.png`;
fs.writeFileSync(out, encodeRGB(CW, H, canvas));
console.log(`${out} ${CW}x${H}  顺序：${items.map(i => i.tag.slice(-1) + '-' + i.slot).join(' ')}`);
