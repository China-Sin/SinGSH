// 把 data/chars.jsonl（fetch-chars.mjs 的产物）转成程序直接用的 characters.json
// 用法：node tools/build-characters.mjs [输出路径]
import fs from 'node:fs';
import path from 'node:path';

const ROOT = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..');
const JSONL = path.join(ROOT, 'data', 'chars.jsonl');
const OUT = process.argv[2] || path.join(ROOT, 'src', 'SkillTimer', 'characters.json');
const TEMPLATE = path.join(ROOT, 'data', 'config-template.json');

const records = fs.readFileSync(JSONL, 'utf8').split('\n').filter(l => l.trim()).map(l => JSON.parse(l));

// 两个值都空的条目直接丢，别在程序启动时刷一堆「无数据」警告；它们会留在 data/audit.md 里
const variant = v => (v == null || (v.cd == null && v.dur == null) ? null : { cd: v.cd ?? null, dur: v.dur ?? null });

// 天赋正文里的**无条件**修正项。元素战技的属性表只有基础值，「持续时间延长10秒」这类写在
// 固有天赋 / 命座的描述正文里，抓取阶段拿不到（全表清单见 data/audit-passives.md，
// 共 35 条，绝大多数是条件触发所以不能记在这里）。覆盖放在生成阶段，重新抓取不会把它冲掉。
const TALENT_OVERRIDES = [
  {
    角色: '八重神子',
    技能: 'E',
    档: 'tap',
    dur: 24,
    出处: '固有天赋「祓所之讬宣」：杀生樱的持续时间延长10秒（属性表基础值 14.0秒 → 24秒）',
    前提: '需已解锁该天赋；没解锁时是 14 秒',
  },
  {
    角色: '香菱',
    技能: 'E',
    档: 'tap',
    dur: 7.2,
    出处: 'BWIKI 锅巴出击属性表**没有时长字段**（只有喷火伤害 200% + 冷却时间 12.0秒），数值取自用户提供的 TapTap 实测贴 moment/187968188246396742：'
      + '「锅巴存在大约7秒，每1.5秒喷1次火，一共可喷4次」「在元素战技E冷却时间倒计时4.8秒时锅巴消失」⇒ 12.0 − 4.8 = 7.2 秒',
    前提: '社区实测贴，不是官方/BWIKI 数值；7.2 是按「冷却还剩 4.8 秒」反推的，贴子正文写的是"大约7秒"',
  },
  {
    角色: '迪奥娜',
    技能: 'E',
    档: 'tap',
    dur: 4.8,
    出处: 'BWIKI 迪奥娜 猫爪冻冻：属性3=持续时间「每个猫爪2.4秒」是**单价**，描述正文写「点按：快速发射二枚冻冻猫猫爪」⇒ 2 × 2.4 = 4.8 秒',
    前提: '按满级 LV10 单价算；天赋低一档要重算（LV1 是每个 1.8 秒 ⇒ 点按 3.6 秒）。描述还写明护盾持续时间基于**命中**的猫爪数目，全命中才吃满',
  },
  {
    角色: '迪奥娜',
    技能: 'E',
    档: 'hold',
    dur: 12,
    出处: 'BWIKI 迪奥娜 猫爪冻冻：属性3=持续时间「每个猫爪2.4秒」是单价，描述正文写「长按：迅速后撤，并发射五枚冻冻猫猫爪」⇒ 5 × 2.4 = 12 秒',
    前提: '同上：满级 LV10 单价、五枚全命中才吃满 12 秒',
  },
];

const characters = {};
const skipped = [];
const appliedOverrides = [];
const missedOverrides = [];

/**
 * 长按期间就是持续输出、松手才释放并进 CD 的角色 ⇒ 蓝条从按下起算、红条等松手。
 * 只列用户真机试过确认的角色（2026-10-16：水主长按持续输出；琳妮特长按持续奔跑、松手释放进 CD）。
 * 不按 BWIKI 标签「长按…持续时间」自动推广，没验证过的宁可保持松手起算。
 */
const HOLD_OUTPUT_CHARACTERS = ['旅行者/水', '琳妮特'];
const holdOutputApplied = [];
const unitDurDropped = [];

for (const record of records) {
  const entry = {};

  for (const key of ['E', 'Q']) {
    const skill = record[key];
    if (!skill) continue;

    const tap = variant(skill.tap);
    const hold = skill.有长按独立值 ? variant(skill.hold) : null;
    if (!tap && !hold) continue;

    // 「这角色到底有没有长按档」只能看原始标签：BWIKI 页内没出现过「长按」字样 = 根本没有长按；
    // 出现过但没给独立数值 = 有长按、沿用点按。两种在表里都是 hold:null，
    // 编辑窗必须分开说，否则用户看到一片空白会以为数据丢了（2026-10-17 用户就是被这个问住的）。
    const ownLabels = (record.原始标签 || []).filter(t => t.startsWith(`${key} `));
    const noHold = !hold && ownLabels.length > 0 && !ownLabels.some(t => t.includes('长按'));

    entry[key] = {
      tap: tap ? { ...tap, source: skill.source } : null,
      hold,
      ...(noHold ? { noHold: true } : {}),
    };

    // 「长按期间就是持续输出、点按直接进 CD」⇒ 蓝条从按下起算、红条等松手。
    // **只列用户实测确认过的角色**：不按 BWIKI 标签里出现「长按持续时间」就自动推广
    // （琳妮特那条「长按最大持续时间 2.5 秒」是不是同一回事没验证过，猜错就给别的角色挂假蓝条）。
    // 「持续时间 每个猫爪2.4秒」这类是**单价**（每个/每次/每秒），不是一次施放的持续状态时长。
    // 直接拿它画蓝条，迪奥娜就会凭空出现一条两三秒的假持续时间（用户报的就是这个）⇒ 判成没有持续时间，宁可不画。
    // 放在生成阶段而不是抓取阶段：抓取脚本要重跑整站（BWIKI 会限流），而标签原文已经留在 source 里了。
    const unitPriceDur = (skill.source || '').split('；')
      .filter(seg => /持续|存在时间|停留|维持|生效/.test(seg) && /每个|每次|每秒/.test(seg));

    if (unitPriceDur.length > 0) {
      for (const v of [entry[key].tap, entry[key].hold]) {
        if (v && v.dur != null) {
          unitDurDropped.push(`${record.角色} ${key} dur=${v.dur}s ← ${unitPriceDur[0]}`);
          v.dur = null;
          v.note = `属性表那条是单价时长（${unitPriceDur[0].replace(/^属性\d+=/, '')}），不是一次施放的持续状态，故不显示蓝条`;
        }
      }
    }

    if (key === 'E' && HOLD_OUTPUT_CHARACTERS.includes(record.角色)) {
      for (const v of [entry[key].tap, entry[key].hold]) {
        if (v && v.dur != null) {
          v.durFrom = 'press';
          holdOutputApplied.push(`${record.角色} ${key} dur=${v.dur}s 从按下起算`);
        }
      }
    }

    for (const o of TALENT_OVERRIDES.filter(x => x.角色 === record.角色 && x.技能 === key)) {
      const target = entry[key][o.档];

      if (!target) {
        missedOverrides.push(`${record.角色} ${key}/${o.档}：没有这一档数据，覆盖落空`);
        continue;
      }

      const before = `cd=${target.cd} dur=${target.dur}`;
      if (o.dur != null) target.dur = o.dur;
      if (o.cd != null) target.cd = o.cd;
      target.source = `${skill.source}；${o.出处}`;
      target.note = o.前提;
      appliedOverrides.push(`${record.角色} ${key}/${o.档} ${before} → cd=${target.cd} dur=${target.dur}`);
    }
  }

  if (Object.keys(entry).length === 0) {
    skipped.push(record.角色);
    continue;
  }

  characters[record.角色] = entry;
}

const base = fs.existsSync(TEMPLATE)
  ? JSON.parse(fs.readFileSync(TEMPLATE, 'utf8'))
  : { version: 2, settings: {}, overlay: {}, team: [] };

base.version = 2;
base.team = base.team?.length ? base.team : ['沃雅妮莎', '迪希雅', '琳妮特', '水主'];
base.characters = characters;

const json = JSON.stringify(base, null, 1)
  .replace(/\{ "version": 2,/, '{\n  "version": 2,');

fs.writeFileSync(OUT, json + '\n', 'utf8');

const withE = Object.values(characters).filter(c => c.E?.tap?.cd != null || c.E?.hold?.cd != null).length;
console.log(`写入 ${OUT}`);
console.log(`角色条目 ${Object.keys(characters).length}（其中带 E 冷却 ${withE}），跳过无数据 ${skipped.length}：${skipped.slice(0, 20).join(' ')}`);
console.log(`队伍默认 ${base.team.join(' / ')}`);
console.log(`天赋覆盖生效 ${appliedOverrides.length} 条：${appliedOverrides.join(' ; ') || '无'}`);

// 白名单落空必须响亮报出来：名单里写了个表里没有的角色，就等于这条规则根本没生效
const holdMissed = HOLD_OUTPUT_CHARACTERS.filter(n => !holdOutputApplied.some(x => x.startsWith(n + ' ')));
console.log(`长按持续输出（蓝条从按下起算）生效 ${holdOutputApplied.length} 条：${holdOutputApplied.join(' ; ') || '无'}`
  + (holdMissed.length ? `；落空 ${holdMissed.length} 个：${holdMissed.join(' ')}` : ''));
console.log(`单价型时长已判为不显示蓝条 ${unitDurDropped.length} 条：${unitDurDropped.join(' ; ') || '无'}`);

const noHoldSkills = Object.entries(characters).flatMap(([n, c]) => ['E', 'Q'].filter(k => c[k]?.noHold).map(k => `${n} ${k}`));
const sameHoldSkills = Object.entries(characters).flatMap(([n, c]) => ['E', 'Q'].filter(k => c[k] && !c[k].hold && !c[k].noHold).map(k => `${n} ${k}`));
console.log(`标成「无长按档」${noHoldSkills.length} 个技能；「有长按但沿用点按值」${sameHoldSkills.length} 个：${sameHoldSkills.slice(0, 12).join(' ')}`);

if (missedOverrides.length) {
  console.log(`天赋覆盖落空 ${missedOverrides.length} 条：${missedOverrides.join(' ; ')}`);
}

if (TALENT_OVERRIDES.length && appliedOverrides.length + missedOverrides.length !== TALENT_OVERRIDES.length) {
  console.log('[警告] 有覆盖条目连"落空"都没报，说明那个角色根本不在抓取结果里，覆盖被静默忽略');
}
