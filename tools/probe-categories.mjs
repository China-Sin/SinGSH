// 探一下 BWIKI 上"按元素分类"的类别名到底叫什么（下一步要靠它一次拿全 127 人的元素）
const API = 'https://wiki.biligame.com/ys/api.php?';
const HEADERS = { 'User-Agent': 'Mozilla/5.0 (SkillTimer data sync)' };

const q = async s => {
  const r = await fetch(API + s, { headers: HEADERS });
  if (!r.ok) throw new Error('HTTP ' + r.status + ' for ' + s.slice(0, 60));
  return r.json();
};

for (const prefix of ['风', '元素', '角色', '属性']) {
  const j = await q(`action=query&list=allcategories&acprefix=${encodeURIComponent(prefix)}&aclimit=200&format=json`);
  const list = (j.query?.allcategories ?? []).map(x => x['*']);
  console.log(`以「${prefix}」开头的分类（${list.length}）：${list.join(' | ')}`.slice(0, 1200));
}
