// 把截图上的一块区域裁出来放大另存，好让我自己看清楚"用户到底看见什么"。
// 用法：node tools/shot-crop.mjs <png> <x> <y> <w> <h> <out.png> [放大倍数]
import fs from 'node:fs';
import zlib from 'node:zlib';

const [file, x0, y0, w0, h0, out, kRaw] = process.argv.slice(2);
const [x, y, w, h] = [x0, y0, w0, h0].map(Number);
const k = Number(kRaw || 3);

function decode(buf) {
  let p = 8, ihdr = null;
  const idat = [];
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
  for (let yy = 0; yy < ihdr.h; yy++) {
    const ft = raw[pos++];
    for (let xx = 0; xx < stride; xx++) {
      const v = raw[pos++];
      const a = xx >= ch ? px[yy * stride + xx - ch] : 0;
      const b = yy > 0 ? px[(yy - 1) * stride + xx] : 0;
      const c = xx >= ch && yy > 0 ? px[(yy - 1) * stride + xx - ch] : 0;
      px[yy * stride + xx] = (ft === 0 ? v : ft === 1 ? v + a : ft === 2 ? v + b : ft === 3 ? v + ((a + b) >> 1) : v + paeth(a, b, c)) & 0xff;
    }
  }
  return { ...ihdr, ch, px, stride };
}

function encodeRGB(w2, h2, rgb) {
  const stride = w2 * 3, raw = Buffer.alloc((stride + 1) * h2);
  for (let yy = 0; yy < h2; yy++) {
    raw[yy * (stride + 1)] = 0;
    rgb.copy(raw, yy * (stride + 1) + 1, yy * w2 * 3, yy * w2 * 3 + w2 * 3);
  }
  const chunk = (type, data) => {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
    const crcTable = encodeRGB.crc || (encodeRGB.crc = (() => {
      const t = [];
      for (let n = 0; n < 256; n++) { let c = n; for (let i = 0; i < 8; i++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; }
      return t;
    })());
    let crc = 0xffffffff;
    for (const b of body) crc = crcTable[(crc ^ b) & 0xff] ^ (crc >>> 8);
    const tail = Buffer.alloc(4); tail.writeUInt32BE((crc ^ 0xffffffff) >>> 0);
    return Buffer.concat([len, body, tail]);
  };
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(w2, 0); ihdr.writeUInt32BE(h2, 4);
  ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0)),
  ]);
}

const src = decode(fs.readFileSync(file));
const out2 = Buffer.alloc(w * k * h * k * 3);
for (let yy = 0; yy < h * k; yy++) {
  for (let xx = 0; xx < w * k; xx++) {
    const sy = Math.min(src.h - 1, y + Math.floor(yy / k)), sx = Math.min(src.w - 1, x + Math.floor(xx / k));
    const i = sy * src.stride + sx * src.ch, o = (yy * w * k + xx) * 3;
    out2[o] = src.px[i]; out2[o + 1] = src.px[i + 1]; out2[o + 2] = src.px[i + 2];
  }
}
fs.writeFileSync(out, encodeRGB(w * k, h * k, out2));
console.log(`裁 (${x},${y}) ${w}x${h} 放大 ${k}x ⇒ ${out}`);
