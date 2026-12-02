// 从 BWIKI 整理自动拾取白名单：只收「野外采集 / 怪物掉落 / 宝箱」来源的素材图鉴。
// 只读 wiki，不改游戏。输出 data/items-whitelist.json + data/items-audit.md。
//
// 2026-10-20 改版：BWIKI 对「一次打包 20 个长标题」会直接回 HTML（不是 JSON），
// 第一版因此静默丢过页（落落莓、琉璃百合）。现在：
//   ① 每批只带 8 个标题，URL 短，不再触发网关；
//   ② 拉到一页就进缓存 data/items-cache.json，被限流后重跑能接着抓；
//   ③ 失败不再静默丢：逐条列进审计，退出码非 0。
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';

const ROOT = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..');
const OUT_DIR = path.join(ROOT, 'data');
const CACHE = path.join(OUT_DIR, 'items-cache.json');
const PROXY = 'http://127.0.0.1:7897';
const API = 'https://wiki.biligame.com/ys/api.php?';
const YATTA = 'https://gi.yatta.moe/api/v2/chs/material';
const RELIQUARY = 'https://gi.yatta.moe/api/v2/chs/reliquary';
const RELIC_CACHE = path.join(OUT_DIR, 'reliquary-cache.json');
const WEAPON = 'https://gi.yatta.moe/api/v2/chs/weapon';
const UA = 'Mozilla/5.0 (SkillTimer item sync)';
const SLEEP_MS = 4000;
const BATCH = 8;
const SKIP_WIKI = process.argv.includes('--skip-wiki');

fs.mkdirSync(OUT_DIR, { recursive: true });

let cache = { categories: {}, pages: {} };

try {
  cache = JSON.parse(fs.readFileSync(CACHE, 'utf8'));
} catch {
  cache.pages = cache.pages || {};
  cache.categories = cache.categories || {};
}

const saveCache = () => fs.writeFileSync(CACHE, JSON.stringify(cache));

const sleepSync = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
const enc = encodeURIComponent;

function api(params) {
  const url = API + params;

  for (let attempt = 1; attempt <= 4; attempt++) {
    try {
      const out = execFileSync('curl.exe', [
        '-s', '--max-time', '40', '-x', PROXY, '-A', UA, url,
      ], { encoding: 'utf8', timeout: 90000 });

      if (!out.trim()) {
        throw new Error('空响应');
      }

      if (!out.trimStart().startsWith('{')) {
        throw new Error('返回了 HTML（被网关限流）');
      }

      const json = JSON.parse(out);

      if (json.error) {
        throw new Error(json.error.info || JSON.stringify(json.error));
      }

      return json;
    } catch (e) {
      const wait = 12000 * attempt;
      console.error(`请求失败（第 ${attempt} 次）：${e.message}，${wait}ms 后重试`);
      sleepSync(wait);
    }
  }

  return null;
}

const CATEGORIES = [
  'Category:食材',
  'Category:材料',
  'Category:角色与武器培养素材',
  'Category:消耗品',
  'Category:宝箱/额外素材',
];

function categoryPages(category) {
  if (Array.isArray(cache.categories[category])) {
    return cache.categories[category];
  }

  const titles = [];
  let cont = '';

  for (let page = 0; page < 20; page++) {
    const json = api('action=query&list=categorymembers&cmlimit=500&cmtype=page&format=json'
      + '&cmtitle=' + enc(category) + cont);

    if (!json) {
      break;
    }

    for (const m of json.query?.categorymembers || []) {
      titles.push(m.title);
    }

    if (!json.continue?.cmcontinue) {
      break;
    }

    cont = '&cmcontinue=' + enc(json.continue.cmcontinue);
    sleepSync(SLEEP_MS);
  }

  cache.categories[category] = titles;
  saveCache();
  return titles;
}

/** 返回 { ok, byTitle }；ok=false 表示这一批没拿到（调用方绝不能把它当“页面不存在”）。 */
function revisionBatch(titles) {
  const json = api('action=query&prop=revisions&rvprop=content&rvslots=main&formatversion=2&redirects=1&format=json'
    + '&titles=' + titles.map(enc).join('%7C'));

  if (!json) {
    return { ok: false, byTitle: new Map() };
  }

  const pages = json.query?.pages || [];
  const byTitle = new Map();

  for (const p of pages) {
    const text = p.revisions?.[0]?.slots?.main?.content;
    byTitle.set(p.title, text ?? '');
  }

  return { ok: true, byTitle };
}

function field(text, name) {
  const re = new RegExp(`^\\|${name}=([\\s\\S]*?)(?=\\n\\||\\n\\}\\})`, 'm');
  const m = text.match(re);
  return m ? m[1].trim() : '';
}

function classify(source) {
  const tags = [];

  if (/野外采集|采集获得|植物采集|采集/.test(source)) {
    tags.push('采集');
  }

  if (/动物掉落|怪物掉落|普通怪物掉落|精英怪物掉落|首领掉落|[Bb]oss掉落|击败.*掉落/.test(source)) {
    tags.push('怪物掉落');
  }

  if (/宝箱/.test(source)) {
    tags.push('宝箱');
  }

  return tags;
}

const all = new Map();
const skipped = [];
const failedTitles = [];

// 真机核对（2026-10-26）：F 提示永远是生物名「蝴蝶」，翅膀是捕捉后入包的物品、从不出现在提示里，
// 留在名单里只会让蝴蝶永远匹不上。晶核同理：来源是「捕捉晶蝶」，F 提示是各元素晶蝶名（已在名单）。
// WIKI 缓存里有这两页素材页，重跑会把它们加回来，这里挡掉。
const EXCLUDE = new Set(['蝴蝶翅膀', '晶核']);

// 上一轮的成品先装进来：WIKI 被限流时可以靠它 + 游戏数据补全覆盖，不会把清单清空。
try {
  const prev = JSON.parse(fs.readFileSync(path.join(OUT_DIR, 'items-whitelist.json'), 'utf8'));

  for (const item of prev.items || []) {
    all.set(item.name, item);
  }

  console.log(`读入上一轮清单 ${all.size} 条`);
} catch {
  // 第一次跑没有旧文件
}

// ── 真机点名补录 ────────────────────────────────────────────────────────────
// WIKI 的「来源 / 能否捕捉」字段判不出来的拾取名：用户在真机上看到过 F 提示，就按名字补进来。
// 2026-11-08 用户点名：番茄、固晶甲虫、萤火虫（挪德卡莱萤类，BWIKI 生物志的正名是「月萤虫」）。
const MANUAL_ADD = [
  {
    name: '番茄',
    type: '食材',
    source: '真机 F 提示与农田/菜地拾取；BWIKI 来源字段只写杂货店购买（蝴蝶同类缺口）',
    tags: ['采集'],
  },
  {
    name: '固晶甲虫',
    type: '野生生物',
    source: '真机 F 提示；BWIKI 生物志：纳塔 5.0、种类=虫、能否捕捉=不能',
    tags: ['生物'],
  },
  {
    name: '萤火虫',
    type: '野生生物',
    source: '真机 F 提示（用户口径）；挪德卡莱萤类，BWIKI 生物志正名「月萤虫」',
    tags: ['生物'],
  },
  {
    name: '月萤虫',
    type: '野生生物',
    source: 'BWIKI 生物志：挪德卡莱、种类=虫、能否捕捉=不能（萤火虫的 Wiki 正名）',
    tags: ['生物'],
  },
];

for (const item of MANUAL_ADD) {
  const prev = all.get(item.name);

  if (prev) {
    for (const t of item.tags) {
      if (!prev.tags.includes(t)) {
        prev.tags.push(t);
      }
    }
    continue;
  }

  all.set(item.name, { name: item.name, type: item.type, source: item.source, tags: [...item.tags] });
}

console.log(`真机点名补录 ${MANUAL_ADD.length} 条：${MANUAL_ADD.map(i => i.name).join('、')}`);

function processPage(title, text) {
  if (!text.includes('{{素材图鉴')) {
    return;
  }

  const name = field(text, '名称') || title;

  if (EXCLUDE.has(name)) {
    return;
  }

  const type = field(text, '类型');
  const source = field(text, '来源').replace(/\s+/g, ' ');
  const tags = classify(source);

  if (tags.length === 0) {
    skipped.push({ name, type, source, reason: '来源里没有采集/掉落/宝箱' });
    return;
  }

  const prev = all.get(name);

  if (prev) {
    for (const t of tags) {
      if (!prev.tags.includes(t)) {
        prev.tags.push(t);
      }
    }
    if (!prev.source.includes(source)) {
      prev.source += '；' + source;
    }
    return;
  }

  all.set(name, { name, type, source, tags });
}

let requestCount = 0;

for (const category of CATEGORIES) {
  if (SKIP_WIKI) {
    console.log('--skip-wiki：跳过 WIKI 抓取，用上一轮清单 + 游戏数据补全');
    break;
  }

  const titles = categoryPages(category);
  const missing = titles.filter(t => !(t in cache.pages));
  console.log(`${category}: ${titles.length} 页（缓存已 ${titles.length - missing.length}）`);

  for (let i = 0; i < missing.length; i += BATCH) {
    const batch = missing.slice(i, i + BATCH);
    const { ok, byTitle } = revisionBatch(batch);
    requestCount++;

    if (!ok) {
      failedTitles.push(...batch);
      continue;
    }

    for (const title of batch) {
      if (!byTitle.has(title)) {
        failedTitles.push(title);
        continue;
      }

      cache.pages[title] = byTitle.get(title);
    }

    saveCache();
    console.log(`  ${Math.min(i + BATCH, missing.length)}/${missing.length}`);
    sleepSync(SLEEP_MS);
  }
}

// 失败页单独再补一轮（每页一次请求，慢但不会被长度限制误伤）
if (!SKIP_WIKI && failedTitles.length > 0) {
  console.log(`补抓失败页 ${failedTitles.length} 个`);
  const still = [];

  for (const title of failedTitles) {
    sleepSync(SLEEP_MS * 2);
    const { ok, byTitle } = revisionBatch([title]);
    requestCount++;

    if (ok && byTitle.has(title)) {
      cache.pages[title] = byTitle.get(title);
      saveCache();
    } else {
      still.push(title);
    }
  }

  failedTitles.length = 0;
  failedTitles.push(...still);
}

for (const [title, text] of Object.entries(cache.pages)) {
  processPage(title, text);
}

// ── 游戏数据补全 ────────────────────────────────────────────────────────────
// WIKI 的「来源」字段偶尔漏写（落落莓/琉璃百合/琉璃袋/琉鳞石），新地区的敌人掉落也可能
// 只写「战利品」而不带「掉落」二字。Yatta 的材料表是游戏内数据，名称和分类完整，
// 用它把「区域特产 / 锻造矿石 / 怪物掉落」这三类补齐；商店货、木料不补。
const YATTA_PICKUP_MATERIALS = new Set(['烈焰花花蕊', '奇异的「牙齿」', '汲取了力量的龙牙']);

// 2026-10-20 用户点名：白名单要覆盖「所有角色（等级/技能）和武器升级需要的材料」。
// 这些材料平时不在地上等 F（首领/秘境/宝箱直接入包），但用户要清单完整，就按游戏数据补齐。
// 原胚是武器锻造材料，也归进来；木料/染料/布匹不是升级材料，不补。
const PROGRESSION_TYPES = new Set([
  'characterAscensionMaterial',
  'characterLevelUpMaterial',
  'characterTalentMaterial',
  'weaponAscensionMaterial',
  'weaponEnhancementMaterial',
  'characterEXPMaterial',
]);

let yattaAdded = [];
let yattaError = '';

try {
  const raw = execFileSync('curl.exe', ['-s', '--max-time', '40', '-x', PROXY, '-A', UA, YATTA],
    { encoding: 'utf8', timeout: 60000 });

  if (!raw.trimStart().startsWith('{')) {
    throw new Error('返回了非 JSON（被网关拦截）');
  }

  const json = JSON.parse(raw);
  const typeNames = json.data?.types || {};

  for (const item of Object.values(json.data?.items || {})) {
    const type = item.type || '';
    const name = (item.name || '').trim();
    let tag = '';

    if (type.startsWith('localSpecialty') || type === 'forgingOre' || YATTA_PICKUP_MATERIALS.has(name)) {
      tag = '采集';
    } else if (type === 'characterandWeaponEnhancementMaterial') {
      tag = '怪物掉落';
    } else if (PROGRESSION_TYPES.has(type) || (type === 'material' && name.endsWith('原胚'))) {
      tag = '培养素材';
    }

    if (!tag || name.length === 0) {
      continue;
    }

    const prev = all.get(name);

    if (prev) {
      if (!prev.tags.includes(tag)) {
        prev.tags.push(tag);
      }
      continue;
    }

    const typeName = typeNames[type] || type;
    all.set(name, { name, type: typeName, source: `游戏数据（Yatta）：${typeName}`, tags: [tag] });
    yattaAdded.push(name);
  }

  console.log(`游戏数据补全：新增 ${yattaAdded.length} 条（WIKI 漏写的采集物/新地区掉落 + 角色武器培养素材）`);
} catch (e) {
  yattaError = e.message;
  console.error('游戏数据补全失败（清单仍是 WIKI 那份）：' + e.message);
}

// ── 圣遗物补全 ──────────────────────────────────────────────────────────────
// 2026-10-20 用户截图：精英怪/宝箱旁边会以 F 提示出现「教官的胸花」这类圣遗物单件。
// Yatta 的 reliquary 接口列表只有套装名，单件要逐套装取详情（63 个套装 × 5 件）。
// 详情缓存进 data/reliquary-cache.json，重跑只补缺。
let relicAdded = [];
let relicError = '';

try {
  const relicCache = fs.existsSync(RELIC_CACHE)
    ? JSON.parse(fs.readFileSync(RELIC_CACHE, 'utf8'))
    : {};

  const curlJson = url => {
    const raw = execFileSync('curl.exe', ['-s', '--max-time', '30', '-x', PROXY, '-A', UA, url],
      { encoding: 'utf8', timeout: 45000 });

    if (!raw.trimStart().startsWith('{')) {
      throw new Error('圣遗物接口返回了非 JSON');
    }

    return JSON.parse(raw);
  };

  const list = curlJson(RELIQUARY)?.data?.items || {};

  for (const [id, set] of Object.entries(list)) {
    let detail = relicCache[id];

    if (!detail) {
      sleepSync(300);
      detail = curlJson(`${RELIQUARY}/${id}`);
      relicCache[id] = detail;
      fs.writeFileSync(RELIC_CACHE, JSON.stringify(relicCache));
    }

    for (const piece of Object.values(detail.data?.suit || {})) {
      const name = (piece.name || '').trim();

      if (!name || all.has(name)) {
        continue;
      }

      all.set(name, {
        name,
        type: '圣遗物',
        source: `游戏数据（Yatta）：${set.name}圣遗物`,
        tags: ['圣遗物'],
      });
      relicAdded.push(name);
    }
  }

  console.log(`圣遗物补全：新增 ${relicAdded.length} 件（${Object.keys(list).length} 个套装）`);
} catch (e) {
  relicError = e.message;
  console.error('圣遗物补全失败（清单不含圣遗物）：' + e.message);
}

// ── 武器补全 ──────────────────────────────────────────────────────────────
// 2026-10-20 用户截图：地上掉落列表的顶行是「铁尖枪」（武器），不在白名单时整列都不按。
// 武器名从 Yatta 武器表取，全部加进来（顶行是武器时才可能继续拾取下面的材料/圣遗物）。
let weaponAdded = [];
let weaponError = '';

try {
  const raw = execFileSync('curl.exe', ['-s', '--max-time', '40', '-x', PROXY, '-A', UA, WEAPON],
    { encoding: 'utf8', timeout: 60000 });

  if (!raw.trimStart().startsWith('{')) {
    throw new Error('武器接口返回了非 JSON');
  }

  const json = JSON.parse(raw);

  for (const weapon of Object.values(json.data?.items || {})) {
    const name = (weapon.name || '').trim();

    if (!name || all.has(name)) {
      continue;
    }

    all.set(name, { name, type: '武器', source: '游戏数据（Yatta）：武器', tags: ['武器'] });
    weaponAdded.push(name);
  }

  console.log(`武器补全：新增 ${weaponAdded.length} 把`);
} catch (e) {
  weaponError = e.message;
  console.error('武器补全失败（清单不含武器）：' + e.message);
}

for (const title of failedTitles) {
  skipped.push({ name: title, type: '', source: '', reason: '抓取失败（重跑可续）' });
}

const items = [...all.values()].sort((a, b) => a.name.localeCompare(b.name, 'zh-Hans-CN'));
const byTag = {
  采集: items.filter(i => i.tags.includes('采集')).length,
  怪物掉落: items.filter(i => i.tags.includes('怪物掉落')).length,
  宝箱: items.filter(i => i.tags.includes('宝箱')).length,
  培养素材: items.filter(i => i.tags.includes('培养素材')).length,
  圣遗物: items.filter(i => i.tags.includes('圣遗物')).length,
  武器: items.filter(i => i.tags.includes('武器')).length,
  生物: items.filter(i => i.tags.includes('生物')).length,
};

fs.writeFileSync(path.join(OUT_DIR, 'items-whitelist.json'),
  JSON.stringify({ generated: new Date().toISOString().slice(0, 10), counts: { total: items.length, ...byTag }, items }, null, 1));

const lines = [
  '# 自动拾取白名单审计',
  '',
  `生成日期：${new Date().toISOString().slice(0, 10)}`,
  `总计：${items.length} 条（采集 ${byTag.采集} / 怪物掉落 ${byTag.怪物掉落} / 宝箱 ${byTag.宝箱} / 培养素材 ${byTag.培养素材} / 圣遗物 ${byTag.圣遗物} / 武器 ${byTag.武器} / 生物 ${byTag.生物}）`,
  `缓存页：${Object.keys(cache.pages).length}，本次请求：${requestCount}，失败页：${failedTitles.length}`,
  `游戏数据补全：${yattaAdded.length} 条${yattaError ? '（失败：' + yattaError + '）' : ''}`,
  `圣遗物补全：${relicAdded.length} 件${relicError ? '（失败：' + relicError + '）' : ''}`,
  `武器补全：${weaponAdded.length} 把${weaponError ? '（失败：' + weaponError + '）' : ''}`,
  '',
  '## 收入',
  '',
  '| 名称 | 类型 | 标签 | 来源 |',
  '| --- | --- | --- | --- |',
  ...items.map(i => `| ${i.name} | ${i.type} | ${i.tags.join('、')} | ${i.source.replace(/\|/g, '／')} |`),
  '',
  `## 游戏数据补全（${yattaAdded.length} 条）`,
  '',
  'WIKI 没写「采集/掉落」、或本来就不在 WIKI 拾取清单里的游戏数据条目（含角色/武器培养素材）：',
  '',
  ...(yattaAdded.length > 0 ? yattaAdded.map(n => `- ${n}`) : ['（无）']),
  '',
  `## 圣遗物单件（${relicAdded.length} 件）`,
  '',
  '精英怪/宝箱旁会以 F 提示出现的圣遗物单件（按套装详情逐件取）：',
  '',
  ...(relicAdded.length > 0 ? relicAdded.map(n => `- ${n}`) : ['（无）']),
  '',
  `## 武器（${weaponAdded.length} 把）`,
  '',
  '地上掉落列表的顶行可能是武器；武器不在名单时整列都不会按：',
  '',
  ...(weaponAdded.length > 0 ? weaponAdded.map(n => `- ${n}`) : ['（无）']),
  '',
  `## 跳过（${skipped.length} 条）`,
  '',
  '| 名称 | 类型 | 来源 | 原因 |',
  '| --- | --- | --- | --- |',
  ...skipped.map(i => `| ${i.name} | ${i.type} | ${i.source.replace(/\|/g, '／')} | ${i.reason} |`),
];

fs.writeFileSync(path.join(OUT_DIR, 'items-audit.md'), lines.join('\n'));

// 出厂白名单生成物：清单改了必须同步到这里，主程序编译的就是这份 Names。
const defaultNames = ['拾取', '采集', ...items.map(i => i.name)];
const defaultsCs = `namespace SkillTimer.Core;

/// <summary>
/// 自动拾取的出厂白名单：WIKI 素材图鉴的采集/掉落、明确可捕捉的野生生物，加游戏数据补齐的
/// 区域特产、新地区掉落、角色/武器培养素材、圣遗物单件与武器。
/// 由 tools/fetch-items.mjs 从 data/items-whitelist.json 生成 —— 要改清单请重跑脚本，不要手改这里。
/// </summary>
public static class AutoPickDefaults
{
    public static List<string> Effective(IReadOnlyList<string>? manual)
        => Names.Concat(manual ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public static readonly IReadOnlyList<string> Names =
    [
${defaultNames.map(n => `        "${n.replaceAll('\\', '\\\\').replaceAll('"', '\\"')}",`).join('\n')}
    ];
}
`;
fs.writeFileSync(path.join(ROOT, 'src', 'SkillTimer.Core', 'AutoPickDefaults.cs'), defaultsCs);
console.log(`完成：${items.length} 条，跳过 ${skipped.length} 条，失败 ${failedTitles.length} 页，AutoPickDefaults ${defaultNames.length} 条`);

if (failedTitles.length > 0) {
  process.exitCode = 2;
}
