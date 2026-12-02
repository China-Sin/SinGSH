// 给数值表补「元素属性」：双风共鸣（≥2 个风 ⇒ E 冷却 ×0.95）需要知道每个角色是什么元素。
// 表里原本只有 E/Q 两段，没有元素 —— 这是 0.7.34 的前置数据。
// 抓法沿用 fetch-chars.mjs：20 个标题打包一次请求（BWIKI 单页连续请求会被限流打 567）。
// 权威来源 = 角色页 infobox 的 `|元素属性=风` 那一行，不靠记忆、不靠第三方转述。
import fs from 'node:fs';
import path from 'node:path';

const API = 'https://wiki.biligame.com/ys/api.php?';
const HEADERS = { 'User-Agent': 'Mozilla/5.0 (SkillTimer data sync)' };
const ELEMENTS = ['火', '水', '风', '雷', '草', '冰', '岩'];

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..');
const table = JSON.parse(fs.readFileSync(path.join(root, 'src/SkillTimer/characters.json'), 'utf8')).characters;
const names = Object.keys(table);
console.log(`表里 ${names.length} 个角色，开始按 20 个一批抓页面正文`);

async function batch(titles) {
  const url = API + 'action=query&prop=revisions&rvprop=content&rvslots=main&formatversion=2&redirects=1&format=json&titles='
    + titles.map(t => encodeURIComponent(t)).join('%7C');
  for (let tryI = 0; tryI < 4; tryI++) {
    const r = await fetch(url, { headers: HEADERS });
    if (!r.ok) { console.log(`  HTTP ${r.status}，第 ${tryI + 1} 次重试`); await new Promise(s => setTimeout(s, 2500 * (tryI + 1))); continue; }
    return r.json();
  }
  throw new Error('这一批抓不下来：' + titles.slice(0, 3).join(','));
}

const found = new Map();

for (let i = 0; i < names.length; i += 20) {
  const part = names.slice(i, i + 20);
  const j = await batch(part);
  for (const p of j.query.pages) {
    const text = p.revisions?.[0]?.slots?.main?.content ?? '';
    const m = /\|\s*元素属性\s*=\s*([^\s|}<]+)/.exec(text);
    if (p.missing !== undefined) { console.log(`  ⚠ 页面不存在：${p.title}`); continue; }
    if (!m) { console.log(`  ⚠ 页内没有「元素属性」字段：${p.title}`); continue; }
    const el = m[1].trim();
    if (!ELEMENTS.includes(el)) { console.log(`  ⚠ 元素值不认识：${p.title} → 「${el}」`); continue; }
    if (found.has(p.title) && found.get(p.title) !== el) console.log(`  ⚠ 同一角色两个元素：${p.title} ${found.get(p.title)} / ${el}`);
    found.set(p.title, el);
  }
  console.log(`  已抓 ${Math.min(i + 20, names.length)}/${names.length}（本批命中 ${part.filter(n => found.has(n)).length}）`);
}

const missing = names.filter(n => !found.has(n));
const byElement = {};
for (const [n, e] of found) byElement[e] = (byElement[e] ?? 0) + 1;

console.log(`\n命中 ${found.size}/${names.length}；分布 ${Object.entries(byElement).map(([k, v]) => k + '=' + v).join(' ')}`);
if (missing.length) console.log('没拿到的：' + missing.join('、'));

fs.writeFileSync(path.join(root, 'data/elements.json'), JSON.stringify(Object.fromEntries(found), null, 1) + '\n', 'utf8');
console.log('写出 data/elements.json');
