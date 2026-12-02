// 找遮罩自己画的那串红/蓝数字在截图上的哪儿 —— 如果它压在 OCR 要读的那一条带里，
// 就等于程序把自己的名字盖住了，读成乱码是必然的。
import fs from 'node:fs';
import zlib from 'node:zlib';

function decode(buf) {
  let p = 8, ihdr = null; const idat = [];
  while (p < buf.length) {
    const len = buf.readUInt32BE(p), type = buf.toString('ascii', p + 4, p + 8);
    const body = buf.subarray(p + 8, p + 8 + len);
    if (type === 'IHDR') ihdr = { w: body.readUInt32BE(0), h: body.readUInt32BE(4), color: body[9] };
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

const img = decode(fs.readFileSync(process.argv[2]));
const cells = new Map();

for (let y = 0; y < img.h; y++) {
  for (let x = 0; x < img.w; x++) {
    const i = y * img.stride + x * img.ch;
    const r = img.px[i], g = img.px[i + 1], b = img.px[i + 2];
    let kind = null;
    if (r > 195 && g < 95 && b < 95) kind = '红';
    else if (b > 195 && r < 110 && g > 60 && g < 190) kind = '蓝';
    if (!kind) continue;
    const key = `${kind}x${Math.floor(x / 40) * 40}y${Math.floor(y / 40) * 40}`;
    cells.set(key, (cells.get(key) ?? 0) + 1);
  }
}

const hot = [...cells].filter(([, n]) => n >= 60).sort((a, b) => b[1] - a[1]);
console.log(`图 ${img.w}x${img.h}  强红/强蓝聚集格（≥60px，40px 一格）共 ${hot.length} 格`);
for (const [k, n] of hot.slice(0, 40)) console.log('  ' + k + ' = ' + n);
