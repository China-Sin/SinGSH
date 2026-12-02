// 生成「遮罩样式对比」样张：拿真实原神截图当底，把几种画法叠在同一坐标上。
// 输出到会话可视化目录，供直接预览挑选。
import fs from 'node:fs';
import path from 'node:path';

const ROOT = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..');
const B64 = fs.readFileSync(path.join(ROOT, 'data', 'hud-crop.b64'), 'utf8').trim();

// 底图几何（都是从真实画面量出来的，样张里的位置 = 程序实际会画的位置）
const ROWS = [108, 243, 373, 499];
const NAMES = ['沃雅妮莎', '迪希雅', '琳妮特', '水主'];
const BAR_RIGHT = 594;
const BAR_W = 243;
// 头像在裁图里的实测位置（整屏比例换算会偏 50px，这里按裁图量出来的数）
const AVATAR_X = 913;
const AVATAR_R = 65;
const W = 1080;
const H = 608;

// 每条：剩余秒 / 总秒 / 角色
const STATE = [
  { left: 12.4, total: 16, dur: 12.4, durTotal: 16 },
  { left: 4.5, total: 20, dur: null, durTotal: 12 },
  { left: 10.2, total: 12, dur: 0.7, durTotal: 2.5 },
  { left: null, total: null, dur: null, durTotal: null },
];

const RED = '#e23b3b';
const ORANGE = '#ff9f1c';
const GREEN = '#39d353';
const BLUE = '#338ef3';

function colorOf(row) {
  const ratio = row.left / row.total;
  if (row.left <= 1.2) return GREEN;
  if (ratio <= 0.25) return ORANGE;
  return RED;
}

function panelCurrent() {
  let out = '';
  STATE.forEach((row, i) => {
    const y = ROWS[i] - 22;
    if (row.left == null) return;
    out += barLine(y, '冷却', row.left, row.total, RED);
    if (row.dur != null) out += barLine(y + 22, '持续', row.dur, row.durTotal, BLUE);
    out += `<text x="${BAR_RIGHT - BAR_W}" y="${y - 8}" class="name">${i + 1}号 ${NAMES[i]}</text>`;
  });
  return out;
}

function barLine(y, label, left, total, color) {
  const frac = Math.max(0, Math.min(1, left / total));
  return `<g>
    <rect x="${BAR_RIGHT - BAR_W}" y="${y}" width="${BAR_W}" height="15" rx="3" class="track"/>
    <rect x="${BAR_RIGHT - BAR_W}" y="${y}" width="${BAR_W * frac}" height="15" rx="3" fill="${color}"/>
    <text x="${BAR_RIGHT - BAR_W + 8}" y="${y + 11.5}" class="inbar">${label} ${left.toFixed(1)}s</text>
  </g>`;
}

function panelNumbers() {
  let out = '';
  STATE.forEach((row, i) => {
    if (row.left == null) return;
    const y = ROWS[i];
    const c = colorOf(row);
    out += `<text x="${BAR_RIGHT}" y="${y + 4}" text-anchor="end" class="big" fill="${c}">${row.left.toFixed(1)}</text>`;
    out += `<rect x="${BAR_RIGHT - BAR_W}" y="${y + 10}" width="${BAR_W}" height="3" class="railThin"/>`;
    out += `<rect x="${BAR_RIGHT - BAR_W}" y="${y + 10}" width="${BAR_W * (row.left / row.total)}" height="3" fill="${c}"/>`;
    if (row.dur != null) {
      out += `<rect x="${BAR_RIGHT - BAR_W}" y="${y + 16}" width="${BAR_W}" height="3" class="railThin"/>`;
      out += `<rect x="${BAR_RIGHT - BAR_W}" y="${y + 16}" width="${BAR_W * (row.dur / row.durTotal)}" height="3" fill="${BLUE}"/>`;
    }
  });
  return out;
}

function panelRings() {
  let out = '';
  STATE.forEach((row, i) => {
    const y = ROWS[i];
    const r = AVATAR_R - 6;
    const circ = 2 * Math.PI * r;
    const frac = row.left == null ? 0 : row.left / row.total;
    const c = row.left == null ? 'transparent' : colorOf(row);
    out += `<g>
      <circle cx="${AVATAR_X}" cy="${y}" r="${r}" class="ringRail"/>
      ${row.left == null ? '' : `<circle cx="${AVATAR_X}" cy="${y}" r="${r}" stroke="${c}" stroke-dasharray="${circ * frac} ${circ}" transform="rotate(-90 ${AVATAR_X} ${y})"/>`}
      ${row.dur == null || row.left == null ? '' : `<circle cx="${AVATAR_X}" cy="${y}" r="${r - 9}" stroke="${BLUE}" stroke-dasharray="${2 * Math.PI * (r - 9) * (row.dur / row.durTotal)} ${2 * Math.PI * (r - 9)}" transform="rotate(-90 ${AVATAR_X} ${y})"/>`}
      ${row.left == null ? '' : `<text x="${AVATAR_X}" y="${y + r - 12}" text-anchor="middle" class="mid" fill="${c}">${row.left.toFixed(1)}s</text>`}
    </g>`;
  });
  return out;
}

function panelMinimal() {
  let out = '';
  STATE.forEach((row, i) => {
    if (row.left == null) return;
    out += `<text x="${BAR_RIGHT}" y="${ROWS[i] + 8}" text-anchor="end" class="huge" fill="${colorOf(row)}">${row.left.toFixed(1)}</text>`;
  });
  return out;
}

// D 实现版：和程序里 PartyColumnLayout.NumberBlock 同一套算法（行中心 ±1.08 字号，右边界 0.8 画面宽）
function panelFinal() {
  let out = '';
  const size = 26 * (608 / 1080) * 1.72;   // 裁图是 4K 的 0.703 倍，换算回观感
  const lineH = size * 1.08;
  STATE.forEach((row, i) => {
    if (row.left == null) return;
    const center = ROWS[i];
    out += `<text x="${BAR_RIGHT}" y="${center - lineH + size}" text-anchor="end" class="final" fill="#ff4d4d">${row.left.toFixed(1)}</text>`;
    if (row.dur != null) {
      out += `<text x="${BAR_RIGHT}" y="${center + size}" text-anchor="end" class="final" fill="#5cb5ff">${row.dur.toFixed(1)}</text>`;
    }
    if (i === 2) out += `<text x="${BAR_RIGHT - 118}" y="${center - lineH + size}" class="cur">▶ ${NAMES[i]}</text>`;
  });
  return out;
}

const PANELS = [
  { title: 'D 实现版 · 上红=冷却 下蓝=持续（26px@1080p，随分辨率缩放，八向黑描边）', note: '这就是现在 dist 里的样子：不画条、无底板，两行数字以头像行中心对齐', body: panelFinal() },
  { title: 'A · 之前的样子（深色底板 + 实心条）', note: '留作对照，配置里 overlay.style 改回 "bars" 即可切回来', body: panelCurrent() },
  { title: 'C · 头像外圈冷却环', note: '遮挡为零，但要按分辨率校准圆心，且被游戏切人动效干扰时需防抖', body: panelRings() },
];

const html = `<div class="wrap">
<style>
  .wrap { margin:0; padding:20px; background:#141518; color:#e8e8e8; font-family:"Microsoft YaHei UI",system-ui,sans-serif; }
  .wrap h1 { font-size:18px; margin:0 0 6px; }
  .wrap p.lead { font-size:13px; color:#9aa0a6; margin:0 0 20px; line-height:1.7; }
  .panel { margin-bottom:24px; }
  .panel h2 { font-size:15px; margin:0 0 3px; color:#fff; }
  .panel .sub { font-size:12.5px; color:#8b9199; margin:0 0 9px; }
  .panel svg { display:block; width:100%; max-width:1080px; height:auto; border:1px solid #2b2d33; border-radius:6px; }
  .track { fill:rgba(16,16,20,.69); }
  .railThin { fill:rgba(255,255,255,.20); }
  .ringRail { fill:none; stroke:rgba(255,255,255,.22); stroke-width:5; }
  circle[stroke-dasharray] { fill:none; stroke-width:7; stroke-linecap:round; }
  .wrap text { font-family:"Microsoft YaHei UI",sans-serif; }
  .inbar { font-size:12px; fill:#fff; stroke:rgba(0,0,0,.55); stroke-width:2.6px; paint-order:stroke; }
  .name { font-size:12.5px; fill:#eaeaea; stroke:rgba(0,0,0,.6); stroke-width:3px; paint-order:stroke; }
  .big { font-size:27px; font-weight:700; stroke:rgba(0,0,0,.82); stroke-width:5.5px; paint-order:stroke; }
  .mid { font-size:19px; font-weight:700; stroke:rgba(0,0,0,.82); stroke-width:5px; paint-order:stroke; }
  .huge { font-size:38px; font-weight:800; stroke:rgba(0,0,0,.85); stroke-width:6.5px; paint-order:stroke; }
  .final { font-size:44px; font-weight:800; stroke:rgba(0,0,0,.9); stroke-width:7px; paint-order:stroke; }
  .cur { font-size:19px; fill:#eaeaea; stroke:rgba(0,0,0,.8); stroke-width:4px; paint-order:stroke; }
</style>
<h1>原神战技遮罩 · D 方案实现版 vs 对照</h1>
<p class="lead">底图是你那张真实截图（1080×608 裁自 3840×2160），三种样式都画在<b>程序实际会画的坐标</b>上：右边界=画面宽 80%（元素徽记左边），两行数字以头像行中心对齐。<br>
数值取自真实数据：1号 沃雅妮莎 冷却16/持续16（已走3.6s）、2号 迪希雅 冷却20 只剩4.5s、3号 琳妮特 冷却12/长按持续2.5、4号 水主 这次没放技能（她 E 冷却实为 10s）。<br>
字号在 1080p 下是 26px，4K 自动放大到约 52px；嫌大嫌小都改 <code>overlay.numberSize</code> 一个数，按 F6 立刻生效。</p>
${PANELS.map(p => `<div class="panel"><h2>${p.title}</h2><p class="sub">${p.note}</p>
<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${p.title}">
  <image href="data:image/jpeg;base64,${B64}" x="0" y="0" width="${W}" height="${H}"/>
  ${p.body}
</svg></div>`).join('\n')}
</div>`;

const outDir = process.argv[2];
fs.mkdirSync(outDir, { recursive: true });
const outFile = path.join(outDir, 'skilltimer-styles.html');
fs.writeFileSync(outFile, html, 'utf8');
console.log('写入 ' + outFile + ' 大小 ' + fs.statSync(outFile).size);
