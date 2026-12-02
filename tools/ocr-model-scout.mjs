// 一次性侦察：把可用的 PP-OCR rec ONNX 模型和字典的确切下载地址找出来（顺便看体积）
async function j(url) {
  try {
    const r = await fetch(url, { headers: { 'user-agent': 'node-spike', accept: 'application/json' } });
    if (!r.ok) return 'HTTP ' + r.status;
    return await r.json();
  } catch (e) { return 'ERR ' + e.message; }
}

const show = (label, v, pick) => {
  if (typeof v === 'string') { console.log(`${label}: ${v}`); return; }
  try { console.log(`${label}: ${pick(v)}`); } catch (e) { console.log(`${label}: 解析失败 ${e.message} —— 原始 ${JSON.stringify(v).slice(0, 200)}`); }
};

show('GH releases', await j('https://api.github.com/repos/RapidAI/RapidOCR/releases?per_page=5'),
  a => a.flatMap(x => (x.assets ?? []).filter(y => /rec|keys|dict/i.test(y.name)).map(y => `${x.tag_name}/${y.name} ${(y.size / 1048576).toFixed(1)}MB`)).join(', ').slice(0, 900));

for (const p of ['', 'recognition', 'recognition/ch_PP-OCRv4_rec_mobile_onnx', 'recognition/ch_PP-OCRv5_rec_mobile_onnx']) {
  show(`HF monkt/paddleocr-onnx /${p || '(root)'}`, await j('https://huggingface.co/api/models/monkt/paddleocr-onnx/tree/main/' + p),
    t => t.map(x => x.type === 'directory' ? x.path + '/' : `${x.path} ${((x.size ?? 0) / 1048576).toFixed(1)}MB`).join(', ').slice(0, 700));
}

show('ModelScope supersong/onnxocr_model 文件', await j('https://www.modelscope.cn/api/v1/models/supersong/onnxocr_model/repo/files?Recursive=true'),
  v => { const l = (v.Data?.Files ?? v.data?.files ?? v.Files ?? []); return l.filter(f => /rec|keys/i.test(f.Path)).map(f => `${f.Path} ${(f.Size / 1048576).toFixed(1)}MB`).join(', ').slice(0, 900) || JSON.stringify(v).slice(0, 300); });
