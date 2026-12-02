// 量截图上的真实像素：某块底色上到底压着什么字色，对比度是多少。
// 存在的理由：ToastProbe 的对比度审计读的是 WPF 控件**属性**上的前景/背景，
// 而模板真正画出来的那个 TextBlock 未必用这份值 —— 0.7.31 用户报"选中按钮看不清"就是这个差。
// 用法：node tools/shot-contrast.mjs <png> [--bg 89b4fa,b4befe] [--tol 5] [--min 1200]
import fs from 'node:fs';
import zlib from 'node:zlib';

const file = process.argv[2];
if (!file) {
  console.error('用法：node tools/shot-contrast.mjs <png> [--bg 89b4fa,b4befe]');
  process.exit(2);
}

const arg = (name, dflt) => {
  const i = process.argv.indexOf('--' + name);
  return i > 0 ? process.argv[i + 1] : dflt;
};
const tol = Number(arg('tol', 5));
const minArea = Number(arg('min', 1200));
const bgs = (arg('bg', '89b4fa,b4befe') + '')
  .split(',')
  .map(s => {
    const h = s.trim().replace('#', '');
    return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
  });

function decodePng(buf) {
  if (buf.readUInt32BE(0) !== 0x89504e47) throw new Error('不是 PNG');
  let p = 8;
  let ihdr = null;
  const idat = [];
  while (p < buf.length) {
    const len = buf.readUInt32BE(p);
    const type = buf.toString('ascii', p + 4, p + 8);
    const body = buf.subarray(p + 8, p + 8 + len);
    if (type === 'IHDR') {
      ihdr = {
        w: body.readUInt32BE(0), h: body.readUInt32BE(4),
        depth: body[8], color: body[9], interlace: body[12],
      };
    } else if (type === 'IDAT') idat.push(body);
    else if (type === 'IEND') break;
    p += 12 + len;
  }
  if (ihdr.depth !== 8) throw new Error('只支持 8 位深度，这份是 ' + ihdr.depth);
  if (ihdr.interlace !== 0) throw new Error('不支持隔行 PNG');
  const ch = { 0: 1, 2: 3, 3: 1, 4: 2, 6: 4 }[ihdr.color];
  if (!ch) throw new Error('未知颜色类型 ' + ihdr.color);
  const raw = zlib.inflateSync(Buffer.concat(idat));
  const stride = ihdr.w * ch;
  const out = Buffer.alloc(stride * ihdr.h);
  let pos = 0;
  const paeth = (a, b, c) => {
    const pp = a + b - c, pa = Math.abs(pp - a), pb = Math.abs(pp - b), pc = Math.abs(pp - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
  };
  for (let y = 0; y < ihdr.h; y++) {
    const ft = raw[pos++];
    for (let x = 0; x < stride; x++) {
      const v = raw[pos++];
      const a = x >= ch ? out[y * stride + x - ch] : 0;
      const b = y > 0 ? out[(y - 1) * stride + x] : 0;
      const c = x >= ch && y > 0 ? out[(y - 1) * stride + x - ch] : 0;
      let val;
      if (ft === 0) val = v;
      else if (ft === 1) val = v + a;
      else if (ft === 2) val = v + b;
      else if (ft === 3) val = v + ((a + b) >> 1);
      else if (ft === 4) val = v + paeth(a, b, c);
      else throw new Error('未知滤波类型 ' + ft);
      out[y * stride + x] = val & 0xff;
    }
  }
  return { ...ihdr, ch, px: out, stride };
}

const img = decodePng(fs.readFileSync(file));
const at = (x, y) => {
  const i = y * img.stride + x * img.ch;
  return img.ch >= 3 ? [img.px[i], img.px[i + 1], img.px[i + 2]] : [img.px[i], img.px[i], img.px[i]];
};
console.log(`PNG ${img.w}x${img.h} 通道 ${img.ch}`);

const chan = c => {
  const s = c / 255;
  return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
};
const lum = p => 0.2126 * chan(p[0]) + 0.7152 * chan(p[1]) + 0.0722 * chan(p[2]);
const ratio = (p, q) => {
  const a = Math.max(lum(p), lum(q)), b = Math.min(lum(p), lum(q));
  return (a + 0.05) / (b + 0.05);
};
const hex = p => '#' + p.map(v => v.toString(16).padStart(2, '0')).join('');

for (const t of bgs) {
  const isT = (x, y) => {
    const p = at(x, y);
    return Math.abs(p[0] - t[0]) <= tol && Math.abs(p[1] - t[1]) <= tol && Math.abs(p[2] - t[2]) <= tol;
  };
  const seen = new Uint8Array(img.w * img.h);
  const blocks = [];

  for (let sy = 0; sy < img.h && blocks.length < 12; sy++) {
    for (let sx = 0; sx < img.w; sx++) {
      const id = sy * img.w + sx;
      if (seen[id] || !isT(sx, sy)) { seen[id] = 1; continue; }
      const q = [[sx, sy]];
      seen[id] = 1;
      let n = 0, minX = sx, maxX = sx, minY = sy, maxY = sy;
      while (q.length) {
        const [x, y] = q.pop();
        n++;
        if (x < minX) minX = x; if (x > maxX) maxX = x;
        if (y < minY) minY = y; if (y > maxY) maxY = y;
        for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const nx = x + dx, ny = y + dy;
          if (nx < 0 || ny < 0 || nx >= img.w || ny >= img.h) continue;
          const nid = ny * img.w + nx;
          if (seen[nid]) continue;
          seen[nid] = 1;
          if (isT(nx, ny)) q.push([nx, ny]);
        }
      }
      if (n >= minArea) blocks.push({ minX, maxX, minY, maxY, n });
    }
  }

  console.log(`\n=== 底色 ${hex(t)}：${blocks.length} 块（≥${minArea} 像素）`);
  for (const b of blocks) {
    const hist = new Map();
    for (let y = b.minY; y <= b.maxY; y++) {
      for (let x = b.minX; x <= b.maxX; x++) {
        const p = at(x, y);
        const key = ((p[0] / 14) | 0) + '|' + ((p[1] / 14) | 0) + '|' + ((p[2] / 14) | 0);
        hist.set(key, (hist.get(key) ?? 0) + 1);
      }
    }
    let bgKey = null, bgN = -1;
    for (const [k, v] of hist) if (v > bgN) { bgN = v; bgKey = k; }
    const bg = bgKey.split('|').map(v => Number(v) * 14);
    let best = bg, bestR = 0, bestN = 0;
    for (const [k, v] of hist) {
      if (v < 10) continue;
      const p = k.split('|').map(x => Number(x) * 14);
      const r = ratio(p, bg);
      if (r > bestR) { bestR = r; best = p; bestN = v; }
    }
    const area = (b.maxX - b.minX + 1) * (b.maxY - b.minY + 1);
    const top = [...hist.entries()].sort((a, c) => c[1] - a[1]).slice(0, 8)
      .map(([k, v]) => `${k.split('|').map(x => (Number(x) * 14).toString(16).padStart(2, '0')).join('')}×${v}`);
    console.log(`  块 (${b.minX},${b.minY})-(${b.maxX},${b.maxY}) ${b.maxX - b.minX + 1}x${b.maxY - b.minY + 1} 实心度 ${(b.n / area * 100).toFixed(0)}%`
      + ` 底=${hex(bg)} 最不像底的色=${hex(best)} 对比 ${bestR.toFixed(2)}:1 该色像素 ${bestN}（占块 ${(bestN / area * 100).toFixed(1)}%） 色族 ${hist.size}`);
    console.log(`     前 8 色族（十六进制×像素数）：${top.join('  ')}`);
  }
}
