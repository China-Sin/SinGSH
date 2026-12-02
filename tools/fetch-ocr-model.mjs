// 把 PP-OCR 的识别模型和字典下到 models/ —— 只走本机代理，不落任何系统目录
import fs from 'node:fs';
import path from 'node:path';

const base = 'https://www.modelscope.cn/models/supersong/onnxocr_model/resolve/master/';
const files = {
  'ppocrv5_rec.onnx': 'models/ppocrv5/rec/rec.onnx',
  'ppocrv4_rec.onnx': 'models/ppocrv4/rec/rec.onnx',
  'ppocr_keys_v1.txt': 'models/ch_ppocr_server_v2.0/ppocr_keys_v1.txt',
};

const dir = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..', 'models');
fs.mkdirSync(dir, { recursive: true });

for (const [name, rel] of Object.entries(files)) {
  const to = path.join(dir, name);
  if (fs.existsSync(to) && fs.statSync(to).size > 1024) {
    console.log(`已有 ${name} ${(fs.statSync(to).size / 1048576).toFixed(1)}MB，跳过`);
    continue;
  }
  const t0 = Date.now();
  const r = await fetch(base + rel);
  if (!r.ok) { console.log(`${name} 下载失败 HTTP ${r.status}`); continue; }
  const buf = Buffer.from(await r.arrayBuffer());
  fs.writeFileSync(to, buf);
  console.log(`${name} ← ${rel}  ${(buf.length / 1048576).toFixed(1)}MB  ${((Date.now() - t0) / 1000).toFixed(1)}s`);
}

const keys = fs.readFileSync(path.join(dir, 'ppocr_keys_v1.txt'), 'utf8').split(/\r?\n/);
console.log(`字典 ${keys.length} 行；前 12 个字符：${keys.slice(0, 12).join('')}；含「雷 泽 丽 莎 柯 莱」= ${['雷','泽','丽','莎','柯','莱'].map(c => keys.includes(c) ? c + '✓' : c + '✗').join(' ')}`);
