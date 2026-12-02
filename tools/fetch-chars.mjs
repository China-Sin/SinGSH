// 从 BWIKI 批量抓取全部角色的 E/Q 冷却与持续时间，落成 characters 数据表。
// 只读 wiki，不碰游戏。每抓一个角色就追加写盘，中断可续。
import fs from 'node:fs';
import path from 'node:path';

const ROOT = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..');
const OUT_DIR = path.join(ROOT, 'data');
const LOG = path.join(OUT_DIR, 'fetch.log');
const JSONL = path.join(OUT_DIR, 'chars.jsonl');
const AUDIT = path.join(OUT_DIR, 'audit.md');

const API = 'https://wiki.biligame.com/ys/api.php?';
const HEADERS = { 'User-Agent': 'Mozilla/5.0 (SkillTimer data sync)' };
const GAP_MS = 3600;

fs.mkdirSync(OUT_DIR, { recursive: true });

function log(message) {
  const line = new Date().toISOString().slice(11, 19) + ' ' + message;
  console.log(line);
  fs.appendFileSync(LOG, line + '\n');
}

const sleep = ms => new Promise(r => setTimeout(r, ms));
const enc = encodeURIComponent;

async function api(params) {
  for (let attempt = 1; attempt <= 4; attempt++) {
    try {
      const res = await fetch(API + params, { headers: HEADERS });
      if (res.status === 567 || res.status === 429 || res.status === 503) {
        const wait = 9000 * attempt;
        log(`限流 status=${res.status}，退避 ${wait}ms 后重试`);
        await sleep(wait);
        continue;
      }
      return JSON.parse(await res.text());
    } catch (e) {
      log(`请求失败（第 ${attempt} 次）：${e.message}`);
      await sleep(7000 * attempt);
    }
  }
  return null;
}

async function wikitextBatch(titles) {
  // 一次请求打包多个页面：BWIKI 对单页连击很敏感，133 个页面拆成几批就够
  const json = await api('action=query&prop=revisions&rvprop=content&rvslots=main&formatversion=2&redirects=1&format=json&titles=' + titles.map(enc).join('%7C'));
  const pages = json?.data?.query?.pages || json?.query?.pages || [];
  const list = Array.isArray(pages) ? pages : Object.values(pages);
  const byTitle = new Map();

  for (const page of list) {
    const content = page.revisions?.[0]?.slots?.main?.content ?? page.revisions?.[0]?.slots?.main?.['*'];
    byTitle.set(page.title, content ?? null);
  }

  return byTitle;
}

/** 把 {{天赋技能|N ... }} 拆成块 */
function talentBlocks(text) {
  const lines = text.split('\n');
  const blocks = [];
  let current = null;

  for (const raw of lines) {
    const line = raw.trim();
    if (line.startsWith('{{天赋技能')) {
      current = { 属性: {}, 技能名: '', 描述: '', 类型序号: line.replace(/[^0-9]/g, '') };
      blocks.push(current);
      continue;
    }
    if (line === '}}' || line.startsWith('|}')) {
      current = null;
      continue;
    }
    if (!current) continue;

    const named = line.match(/^\|技能名=(.+)$/);
    if (named) { current.技能名 = named[1].trim(); continue; }

    const desc = line.match(/^\|描述=(.+)$/);
    if (desc) { current.描述 += desc[1]; continue; }

    const label = line.match(/^\|属性(\d+)=([^]*)$/);
    if (label) { current.当前属性 = label[1]; current.属性[label[1]] = { 标签: label[2].trim() }; continue; }

    const value = line.match(/^\|属性(\d+)LV(\d+)=(.*)$/);
    if (value && current.属性[value[1]]) {
      current.属性[value[1]]['LV' + value[2]] = value[3].trim();
    }
  }

  return blocks.filter(b => Object.keys(b.属性).length > 0);
}

const SECONDS = /^([0-9]+(?:\.[0-9]+)?)\s*秒$/;

/**
 * 时长类标签。**不只「持续时间」**：召唤物/实体写的是「奥兹存在时间」「XX停留时间」这类
 * （BWIKI 菲谢尔 E 属性3=奥兹存在时间 10.0秒 就是活例），只认「持续」会把整族召唤物时长漏掉，
 * 表现就是"香菱菲谢尔这类只显示红条不显示蓝条"。
 */
const DUR_LABEL = /持续|存在时间|停留时间|维持时间|生效时间/;

/**
 * 从数值里抽出秒数档位。BWIKI 有两种写法：
 *   "12.0秒"            → [12]
 *   "5.0/7.5/10.0秒"    → [5, 7.5, 10]（班尼特/早柚这类：点按 / 长按一段 / 长按二段）
 * 带百分比或攻击/生命值字样的（如「每秒6.00%生命值上限+577」）不是时长，直接否掉。
 */
function secondsList(raw) {
  const s = String(raw).trim();
  if (!/秒$/.test(s) || /%|生命值|攻击力|防御力|元素精通/.test(s)) return null;
  // 「6.0到36.0秒」这类既可能是**连续区间**（达达利亚 E 冷却随剩余持续时间变化），也可能就是
  // 点按/长按两档（早柚 6.0到11.0秒）。这里一律按档位拆开，**优先取单值属性**的判断放到 pickTapHold 里做，
  // 否则会把只有区间写法的角色直接判成没数据。
  const nums = (s.match(/\d+(?:\.\d+)?/g) || []).map(Number);
  return nums.length ? nums : null;
}

/** 判断一个天赋块属于普攻 / 战技 / 爆发 */
function classify(block) {
  const labels = Object.values(block.属性).map(e => e.标签 || '');
  if (labels.some(l => l.includes('元素能量'))) return 'Q';
  if (labels.some(l => /普攻|重击|下坠|坠地|一段伤害|二段伤害/.test(l)) && !labels.some(l => l.includes('冷却'))) return 'A';
  if (labels.some(l => l.includes('冷却'))) return 'E';
  return '?';
}

/** 一个块里所有「秒数」属性：{ 号, 标签, 秒, 原文 } */
function secondsProps(block, kind) {
  const out = [];
  for (const [key, entry] of Object.entries(block.属性)) {
    const label = (entry.标签 || '').trim();
    if (!label) continue;
    if (!(kind === 'cd' ? /冷却/.test(label) : DUR_LABEL.test(label))) continue;
    const raw = entry.LV10 ?? entry.LV9 ?? entry.LV1 ?? null;
    if (!raw) continue;
    const nums = secondsList(raw);
    if (!nums) continue;
    out.push({ 号: key, 标签: label, 秒: nums[0], 末档: nums[nums.length - 1], 档数: nums.length, 原文: raw });
  }
  return out;
}

// 干扰项：协同攻击/召唤物自己的冷却、命中共振之类，不是战技本体的冷却
const NOISE = /协同|攻击冷却|共鸣|触发|受击|重置/;

/**
 * 按标签优先级挑值，并把「点按 / 长按」分开。
 * 加强前 vs 加强后：现版本取加强后，只有加强前时标记出来供人工确认。
 */
function pickTapHold(props) {
  const useful = props.filter(p => !NOISE.test(p.标签));
  const tap = useful.filter(p => /点按|短按/.test(p.标签));
  const hold = useful.filter(p => /长按/.test(p.标签));
  const plain = useful.filter(p => !/点按|短按|长按|加强前/.test(p.标签));
  const after = plain.filter(p => /加强后/.test(p.标签));
  const before = useful.filter(p => /加强前/.test(p.标签));

  // 同一技能既写着「冷却时间 6.0到36.0秒」（区间，随剩余持续时间变化）又写着
  // 「持续时间耗尽冷却时间 45.0秒」（单值）时，取单值那个 —— 达达利亚真实冷却就是耗尽的 45 秒。
  // 只有区间写法（早柚 6.0到11.0秒 其实就是点按/长按两档）时才退回按档位拆。
  const rank = list => [...list].sort((a, b) => (a.档数 === 1 ? 0 : 1) - (b.档数 === 1 ? 0 : 1));
  const generic = after.length ? rank(after) : plain.length ? rank(plain) : before;
  const flag = after.length ? null : (before.length && plain.length ? '同时有加强前/后，取加强后' : null);

  return {
    tap: tap.length ? tap[0] : (generic[0] ?? null),
    hold: hold.length ? hold[0] : null,
    全部: useful,
    备注: flag || (before.length && !plain.length ? '只有加强前的值，需确认现版本' : null),
  };
}

function parseCharacter(name, text) {
  const blocks = talentBlocks(text);
  const record = { 角色: name, 块数: blocks.length, E: null, Q: null, 原始标签: [], 问题: [] };

  const eBlocks = blocks.filter(b => classify(b) === 'E');
  const qBlocks = blocks.filter(b => classify(b) === 'Q');

  if (eBlocks.length !== 1) record.问题.push(`E 块数=${eBlocks.length}（期望 1），按第 1 块取`);
  if (qBlocks.length !== 1) record.问题.push(`Q 块数=${qBlocks.length}`);

  const eBlock = eBlocks[0] || blocks[1];
  const qBlock = qBlocks[0];

  const build = block => {
    const cd = pickTapHold(secondsProps(block, 'cd'));
    const dur = pickTapHold(secondsProps(block, 'dur'));
    const holdDur = dur.hold || (/长按最大持续时间/.test(Object.values(block.属性).map(a => a.标签).join('|')) ? dur.全部.find(p => /长按/.test(p.标签)) : null);
    const src = block.技能名 + '：' + [cd.tap, cd.hold, dur.tap, holdDur].filter(Boolean).map(x => `属性${x.号}=${x.标签} ${x.原文}`).join('；');
    const notes = [cd.备注, dur.备注].filter(Boolean).join('；');

    // 没有独立「长按」标签时，看同一标签里的多档值（如 5.0/7.5/10.0秒）：首档=点按，末档=长按
    const cdStages = cd.tap && cd.tap.档数 > 1 ? cd.tap : null;
    const durStages = dur.tap && dur.tap.档数 > 1 ? dur.tap : null;

    // 「点按/长按持续时间 10.0秒/15.0秒」这类合并标签：标签里同时有点按和长按，会被同时挑成 tap 和 hold，
    // 这时 hold 必须取**末档**，否则长按读到的是点按的值（申鹤曾经长按 15 秒读成 10 秒）
    const holdOf = x => (x ? (x.档数 > 1 ? x.末档 : x.秒) : null);

    return {
      技能名: block.技能名,
      tap: { cd: cd.tap?.秒 ?? null, dur: dur.tap?.秒 ?? null },
      hold: {
        cd: cd.hold ? holdOf(cd.hold) : (cdStages ? cdStages.末档 : (cd.tap ? cd.tap.秒 : null)),
        dur: holdDur ? holdOf(holdDur) : (durStages ? durStages.末档 : (dur.tap ? dur.tap.秒 : null)),
      },
      有长按独立值: Boolean(cd.hold || holdDur || cdStages || durStages),
      多档原文: [cdStages, durStages].filter(Boolean).map(x => `${x.标签} ${x.原文}`).join('；') || undefined,
      source: 'BWIKI ' + name + ' ' + src,
      备注: notes || undefined,
    };
  };

  if (eBlock) {
    record.E = build(eBlock);
    if (record.E.tap.cd == null) record.问题.push('E 没解析到冷却时间');
    record.原始标签.push(...Object.entries(eBlock.属性).map(([k, v]) => `E 属性${k}=${v.标签} → ${v.LV10 ?? v.LV1 ?? ''}`));
  }

  if (qBlock) {
    record.Q = build(qBlock);
    record.原始标签.push(...Object.entries(qBlock.属性).map(([k, v]) => `Q 属性${k}=${v.标签} → ${v.LV10 ?? v.LV1 ?? ''}`));
  }

  return record;
}

async function loadRoster() {
  const file = path.join(OUT_DIR, 'roster.json');
  if (fs.existsSync(file)) {
    const cached = JSON.parse(fs.readFileSync(file, 'utf8'));
    if (Array.isArray(cached) && cached.length > 50) {
      log(`名单用本地缓存 ${cached.length} 人`);
      return cached;
    }
  }

  const json = await api('action=query&titles=' + enc('角色') + '&prop=links&pllimit=500&plnamespace=0&formatversion=2&format=json');
  const list = json?.data?.query?.pages || [];
  const linked = list.flatMap(p => (p.links || []).map(l => l.title));
  const names = [...new Set(linked)].filter(t => t && !/创建新页面|模板|帮助|分类/.test(t));
  fs.writeFileSync(file, JSON.stringify(names, null, 1), 'utf8');
  log(`名单现抓 ${names.length} 人，已缓存到 data/roster.json`);
  return names;
}

async function main() {
  const done = new Set();
  if (fs.existsSync(JSONL)) {
    for (const line of fs.readFileSync(JSONL, 'utf8').split('\n')) {
      if (!line.trim()) continue;
      try { done.add(JSON.parse(line).角色); } catch { /* 半行忽略 */ }
    }
  }

  const forms = ['风', '岩', '雷', '草', '水', '火', '冰'].map(e => '旅行者/' + e);
  const names = await loadRoster();
  const all = [...new Set([...names, ...forms])].filter(n => !done.has(n)).slice(0, Number(process.env.LIMIT || 9999));
  log(`==== 待抓 ${all.length} 个（已完成 ${done.size} 个）====`);

  const BATCH = Number(process.env.BATCH || 20);
  let index = 0;

  for (let start = 0; start < all.length; start += BATCH) {
    const chunk = all.slice(start, start + BATCH);
    const byTitle = await wikitextBatch(chunk);

    for (const name of chunk) {
      index++;
      const text = byTitle.get(name) ?? [...byTitle.entries()].find(([t]) => t === name || t.startsWith(name))?.[1];

      if (!text) {
        log(`[${index}/${all.length}] ${name} —— 取不到页面正文`);
        fs.appendFileSync(JSONL, JSON.stringify({ 角色: name, 问题: ['页面取不到'], E: null }) + '\n');
        continue;
      }

      const record = parseCharacter(name, text);
      fs.appendFileSync(JSONL, JSON.stringify(record) + '\n');
      log(`[${index}/${all.length}] ${name} E 点按cd=${record.E?.tap?.cd ?? '?'} 点按持续=${record.E?.tap?.dur ?? '-'} 长按cd=${record.E?.hold?.cd ?? '-'} 长按持续=${record.E?.hold?.dur ?? '-'} ${record.问题.length ? '问题:' + record.问题.join(';') : ''}`);
    }

    log(`—— 一批 ${chunk.length} 个完成，歇 5 秒 ——`);
    await sleep(5000);
  }

  const ok = r => r.E && r.E.tap.cd != null;
  const records = fs.readFileSync(JSONL, 'utf8').split('\n').filter(l => l.trim()).map(l => JSON.parse(l));
  const clean = records.filter(ok);
  const flagged = records.filter(r => !ok(r));

  fs.writeFileSync(path.join(OUT_DIR, 'chars.json'), JSON.stringify(records, null, 1), 'utf8');
  fs.writeFileSync(AUDIT,
    `# 抓取审核\n\n共 ${records.length} 条；解析出 E 冷却 ${clean.length} 条；下面 ${flagged.length} 条要人工看一眼。\n\n` +
    flagged.map(r => `## ${r.角色}\n- 问题：${(r.问题 || []).join('；') || '无'}\n- E：${JSON.stringify(r.E)}\n- 全部标签：\n` +
      (r.原始标签 || []).map(t => '  - ' + t).join('\n')).join('\n') + '\n',
    'utf8');

  log(`==== 完成：${records.length} 条，其中 ${clean.length} 条拿到 E 冷却，待复核 ${flagged.length} 条 ====`);
}

main().catch(e => {
  log('致命错误：' + (e?.stack || e));
  process.exit(1);
});
