// 把新构建同步到交付目录。固定出口 dist/SkillTimer 每次都要一起更新（用户 2026-10-17 定的规矩）。
//
// 关键规矩：**目标目录里已有的 characters.json 是用户配置的真身** —— team / settings / overlay / overrides /
// trackSkill 一律以它为准，只换 characters 段，并把他那份里还没有的新键按出厂默认补上。
// 违反这条就会把用户游戏里刚扫出来的队伍盖回旧值（2026-10-17 我犯过一次，被日志抓出来）；
// trackSkill 同理漏一次，用户一个个挑出来的「这个人记 Q」就全没了，而且看起来像程序坏了。
import fs from 'node:fs';
import path from 'node:path';

const ROOT = path.resolve(path.dirname(new URL(import.meta.url).pathname.slice(1)), '..');
const DIST = path.join(ROOT, 'dist');
const SRC = path.join(ROOT, 'src/SkillTimer/characters.json');
const GUARD_DIR = path.join(DIST, '_用户配置备份');

const fresh = JSON.parse(fs.readFileSync(SRC, 'utf8', { flag: 'r' }));

// 参数：目标目录名（可以好几个），外加可选 --bin <版本目录> 把构建产物一起拷过去。
// 不写 --bin 就只同步配置和说明 —— 只拷不删：运行期的 characters.json.bak、logs、覆盖层永远留着。
const args = process.argv.slice(2);
const targets = [];
let binName = null;

for (let i = 0; i < args.length; i++) {
  if (args[i] === '--bin') {
    binName = args[++i];
    continue;
  }

  if (args[i].startsWith('-')) continue;
  targets.push(args[i]);
}

if (targets.length === 0) {
  console.error('用法：node tools/sync-dist.mjs --bin SkillTimer-0.7.19 SkillTimer …（相对 dist 的目录名）');
  process.exit(1);
}

const binDir = binName === null ? null : path.join(DIST, binName);

if (binDir !== null && !fs.existsSync(binDir)) {
  console.error(`--bin ${binName} 不存在（先 dotnet publish src/SkillTimer -c Release -o dist/${binName}）`);
  process.exit(1);
}

// 这些永远不从构建目录覆盖：用户配置是目标目录自己的那份说了算（见文件头）；
// 说明文档单独从仓库根拷 —— 版本目录里那份可能是旧的，先拷二进制再拷文档，顺序反了会被它盖回去。
const NEVER_COPY = new Set(['characters.json', 'logs', '使用说明.md']);

// 这些目录要跟着版本走（0.7.33 起 PP-OCR 的模型就在 models/ 里）。
// 注意下面原来有一句「目录一律跳过」—— 那会把 models/ 整个漏掉，固定出口就没有模型，
// 程序静默退回 Windows OCR，日志里一行 warning，用户看到的还是"丽莎认不出"。
const COPY_DIRS = new Set(['models', 'runtimes']);

/**
 * @param keep 可选：子目录名过滤器，返回 false 的整棵子树都不拷。
 * 用来裁掉 runtimes/ 下给别的平台的原生库 —— OnnxRuntime 的 NuGet 包会把
 * iOS / Android / macOS / Linux 的全平台库都带上（182MB），而这个程序只在 Windows 跑，
 * 只留 win-x64 / win-arm64 就够了（成品 218MB → 68MB）。
 */
function copyTree(src, dst, keep) {
  fs.mkdirSync(dst, { recursive: true });
  let n = 0;
  for (const e of fs.readdirSync(src, { withFileTypes: true })) {
    if (e.isDirectory()) {
      if (keep && !keep(e.name)) continue;
      n += copyTree(path.join(src, e.name), path.join(dst, e.name));
      continue;
    }

    const from = path.join(src, e.name);
    const to = path.join(dst, e.name);

    // 同一套"内容一样就跳过"的规矩（runtimes/ 下的 onnxruntime.dll 也会被占用）
    if (sameContent(from, to)) continue;

    fs.copyFileSync(from, to);
    n++;
  }
  return n;
}

function merge(user, built) {
  const settings = { ...built.settings, ...user.settings };

  // 内置数值表每次从 BWIKI 重新生成，以 built 为准；但用户在数值窗里手动加的占位角色
  // （built 没有、user 里有）不能被整段替换抹掉。原来这里直接 `characters: built.characters`，
  // 每次部署同步都会把自定义角色清掉，只剩 overrides 里的孤儿条目，启动报「表里找不到，这条没生效」。
  const characters = { ...built.characters };
  for (const [name, entry] of Object.entries(user.characters ?? {})) {
    if (!(name in characters)) characters[name] = structuredClone(entry);
  }

  const out = {
    version: 2,
    '//': built['//'],
    team: user.team?.length ? user.team : built.team,
    settings,
    overlay: user.overlay ?? built.overlay,
    characters,
  };

  if (user.overrides && Object.keys(user.overrides).length > 0) {
    out.overrides = user.overrides;
  }

  // 「谁记 Q」也是用户这一层，漏掉这一次同步就全没了 —— 而且和数值覆盖不同，它没法从任何表里重新生成
  if (user.trackSkill && Object.keys(user.trackSkill).length > 0) {
    out.trackSkill = user.trackSkill;
  }

  return out;
}

for (const name of targets) {
  const dir = path.join(DIST, name);
  const cfgPath = path.join(dir, 'characters.json');

  if (!fs.existsSync(dir)) {
    console.log(`跳过 ${name}：目录不存在（先 dotnet publish -o dist/${name}）`);
    continue;
  }

  let out = fresh;
  let note = '放了出厂配置';

  if (fs.existsSync(cfgPath)) {
    const user = JSON.parse(fs.readFileSync(cfgPath, 'utf8'));

    fs.mkdirSync(GUARD_DIR, { recursive: true });
    const stamp = new Date().toISOString().replace(/[-:T]/g, '').slice(0, 14);
    fs.writeFileSync(path.join(GUARD_DIR, `${name}-${stamp}.json`), JSON.stringify(user, null, 1));

    out = merge(user, fresh);
    note = `保留用户配置（team=${out.team.join('/')}，overrides=${Object.keys(out.overrides ?? {}).length} 个，`
      + `trackSkill=${Object.keys(out.trackSkill ?? {}).length} 个记 Q，新键补齐 ${
        Object.keys(fresh.settings).filter(k => !(k in (user.settings ?? {}))).join(',') || '无'
      }）`;
  }

  let copied = 0;

  if (binDir !== null && path.resolve(binDir) !== path.resolve(dir)) {
    for (const f of fs.readdirSync(binDir)) {
      if (NEVER_COPY.has(f)) continue;
      const from = path.join(binDir, f);

      if (fs.statSync(from).isDirectory()) {
        if (COPY_DIRS.has(f)) {
          // runtimes/ 只留 Windows 的，其余平台整棵子树跳过（见 copyTree 的 keep 说明）
          copied += copyTree(from, path.join(dir, f),
            f === 'runtimes' ? (name) => name.startsWith('win-') : null);
        }
        continue;
      }

      const to = path.join(dir, f);

      // **内容一样就不拷**：publish 每次都会重写全部文件，无脑拷会让
      // ① 慢（OnnxRuntime 一个就 1.5MB）② 撞上"文件正被占用"直接 EBUSY 中断整个同步
      //    （2026-10-18 真机踩到：进程都退了，那个 dll 的句柄还没释放）。
      // 内容没变的东西没必要动它，也就不需要碰它的句柄。
      if (sameContent(from, to)) continue;

      fs.copyFileSync(from, to);
      copied++;
    }
  }

  fs.writeFileSync(cfgPath, JSON.stringify(out, null, 1) + '\n', 'utf8');
  if (!fs.existsSync(path.join(dir, 'logs'))) fs.mkdirSync(path.join(dir, 'logs'));
  // 两份文档都带：README 是速览，使用说明.md 是完整版
  for (const doc of ['README.md', '使用说明.md', '更新记录.md']) {
    const src = path.join(ROOT, doc);

    if (fs.existsSync(src)) {
      fs.copyFileSync(src, path.join(dir, doc));
    }
  }

  const back = JSON.parse(fs.readFileSync(cfgPath, 'utf8'));
  const withE = Object.values(back.characters).filter(c => c.E?.tap?.cd != null || c.E?.hold?.cd != null).length;
  console.log(`dist/${name}：${note}；角色 ${Object.keys(back.characters).length} 条（带 E 冷却 ${withE}）`
    + (binName === null ? '；没给 --bin，只同步了配置和说明' : `；从 ${binName} 拷了 ${copied} 个文件`));
}

/** 两份文件内容是否一致（大小或内容任一不同就算不一致）。目标不存在 = 不一致。 */
function sameContent(a, b) {
  try {
    const sa = fs.statSync(a);
    const sb = fs.statSync(b);

    if (!sb.isFile() || sa.size !== sb.size) return false;
    return fs.readFileSync(a).equals(fs.readFileSync(b));
  } catch {
    return false;
  }
}
