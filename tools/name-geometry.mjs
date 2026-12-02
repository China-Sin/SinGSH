// 把队伍栏每一行「有哪些东西、各占哪几像素」量清楚，用来定新的裁剪框。
// 白字=名字和◀；彩=战技图标和头像；绿=血条。三者分开量，别混成一个"亮块"。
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

const cls = (x, y) => {
  const i = y * img.stride + x * img.ch;
  const r = img.px[i], g = img.px[i + 1], b = img.px[i + 2];
  const mn = Math.min(r, g, b), mx = Math.max(r, g, b);
  if (mn > 185 && mx - mn < 45) return 'W';
  if (g > 130 && g - r > 45 && g - b > 45) return 'G';
  return '.';
};

const img = decode(fs.readFileSync(process.argv[2]));
const H = img.h, W = img.w;
// 名字中心上下各找 90px 的窗口，按槽位分段
const slots = [535, 717.5, 899.5, 1082].map((c) => c * H / 2160);

function bbox(x0, x1, y0, y1, want) {
  let l = 1e9, r = -1, t = 1e9, b = -1;
  for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
    if (cls(x, y) === want) { l = Math.min(l, x); r = Math.max(r, x); t = Math.min(t, y); b = Math.max(b, y); }
  }
  return r < 0 ? null : { l, r, t, b };
}

console.log(`图 ${W}x${H}`);
slots.forEach((c, i) => {
  const y0 = Math.round(c - 90 * H / 2160), y1 = Math.round(c + 90 * H / 2160);
  const name = bbox(3300, 3535, y0, y1, 'W');
  const bar = bbox(3300, 3535, y0, y1, 'G');
  const icon = bbox(3100, 3299, y0, y1, 'W');
  const iconAny = (() => { let r = -1, l = 1e9, t = 1e9, b = -1; for (let y = y0; y <= y1; y++) for (let x = 3100; x <= 3299; x++) { const i2 = y * img.stride + x * img.ch; const rr = img.px[i2], gg = img.px[i2 + 1], bb = img.px[i2 + 2]; if (Math.max(rr, gg, bb) > 120) { r = Math.max(r, x); l = Math.min(l, x); t = Math.min(t, y); b = Math.max(b, y); } } return r < 0 ? null : { l, r, t, b }; })();
  const portrait = (() => { let l = 1e9, r = -1, t = 1e9, b = -1; for (let y = y0; y <= y1; y++) for (let x = 3536; x <= 3760; x++) { const i2 = y * img.stride + x * img.ch; const rr = img.px[i2], gg = img.px[i2 + 1], bb = img.px[i2 + 2]; if (Math.min(rr, gg, bb) > 185 && Math.max(rr, gg, bb) - Math.min(rr, gg, bb) < 45) { l = Math.min(l, x); r = Math.max(r, x); t = Math.min(t, y); b = Math.max(b, y); } } return r < 0 ? null : { l, r, t, b }; })();
  console.log(`\n槽 ${i + 1}（背景行名字中心按 ${c.toFixed(1)} 找）`);
  for (const [k, o] of [['名字白字', name], ['血条绿', bar], ['图标左簇(白)', icon], ['图标左簇(任意亮)', iconAny], ['头像右簇(白)', portrait]]) {
    console.log('  ' + k.padEnd(16, '　') + (o ? `x=${o.l}..${o.r} y=${o.t}..${o.b} 相对中心 ${o.t - c >= 0 ? '+' : ''}${(o.t - c).toFixed(1)}..${(o.b - c).toFixed(1)}` : '无'));
  }
});
