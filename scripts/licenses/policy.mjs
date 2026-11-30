// Áp chính sách giấy phép (scripts/licenses/policy.json) lên danh sách package — hàm thuần, không đọc file,
// để license-report.mjs dùng và scripts/tests/license-policy.test.mjs kiểm được các ca âm.
//
// Thứ tự quyết định cho mỗi package (dừng ở bước đầu tiên khớp):
//   1. deniedPackages khớp tên (+ dải version)         → denied (không exception nào vượt được)
//   2. giấy phép có SPDX thuộc `denied`                → denied (không exception nào vượt được)
//   3. giấy phép thuộc `allowed`                       → allowed
//   4. có exception cùng hệ + tên:
//        version không khớp `version` của exception  → unreviewed (đọc lại giấy phép rồi nâng version trong policy)
//        license=FILE mà sha256 file LICENSE khác     → unreviewed (file giấy phép đã đổi)
//        devOnly nhưng package nằm ở production       → denied
//        còn lại                                      → exception
//   5. còn lại                                         → unreviewed

/** "3.0.2-beta.1" → { core: [3, 0, 2], pre: 'beta.1' } */
function parseVersion(v) {
  const [core, ...pre] = String(v).trim().replace(/^v/, '').split('-');
  return { core: core.split('.').map((n) => Number.parseInt(n, 10) || 0), pre: pre.join('-') };
}

/** So sánh semver đơn giản (đủ cho NuGet/npm): phần số trước, bản prerelease nhỏ hơn bản chính thức. */
export function compareVersions(a, b) {
  const va = parseVersion(a);
  const vb = parseVersion(b);
  for (let i = 0; i < Math.max(va.core.length, vb.core.length); i++) {
    const d = (va.core[i] ?? 0) - (vb.core[i] ?? 0);
    if (d !== 0) return Math.sign(d);
  }
  if (va.pre === vb.pre) return 0;
  if (!va.pre) return 1;
  if (!vb.pre) return -1;
  return va.pre < vb.pre ? -1 : 1;
}

/**
 * Dải version: "*" (mọi bản), "3.0.2" (đúng bản đó), hoặc các điều kiện cách nhau bởi dấu cách, đều phải đạt:
 * ">=3.0.0 <4.0.0". Toán tử: >=, >, <=, <, =.
 */
export function versionInRange(version, range) {
  const spec = String(range ?? '').trim();
  if (spec === '') return false; // exception thiếu version → coi như không khớp (bắt buộc ghi version)
  if (spec === '*') return true;
  return spec.split(/\s+/).every((cond) => {
    const m = cond.match(/^(>=|<=|>|<|=)?(.+)$/);
    const cmp = compareVersions(version, m[2]);
    switch (m[1] ?? '=') {
      case '>=':
        return cmp >= 0;
      case '>':
        return cmp > 0;
      case '<=':
        return cmp <= 0;
      case '<':
        return cmp < 0;
      default:
        return cmp === 0;
    }
  });
}

/** Tên có thể kết thúc bằng `*` (tiền tố). NuGet không phân biệt hoa thường; npm thì có. */
function nameMatches(pattern, name, ecosystem) {
  const fold = (s) => (ecosystem === 'nuget' ? s.toLowerCase() : s);
  const p = fold(pattern);
  const n = fold(name);
  return p.endsWith('*') ? n.startsWith(p.slice(0, -1)) : n === p;
}

export function createPolicy(policy) {
  const allowed = new Set(policy.allowed ?? []);
  const denied = new Set(policy.denied ?? []);

  // Biểu thức SPDX đơn giản: "A OR B" đạt nếu một vế đạt; "A AND B" cần mọi vế đạt.
  const spdxAllowed = (expr) => {
    const clean = expr.replace(/[()]/g, ' ').trim();
    if (/\sOR\s/.test(clean)) return clean.split(/\s+OR\s+/).some(spdxAllowed);
    if (/\sAND\s/.test(clean)) return clean.split(/\s+AND\s+/).every(spdxAllowed);
    return allowed.has(clean);
  };
  // Có MỘT id bị cấm ở bất kỳ đâu trong biểu thức là denied (kể cả "MIT OR SSPL-1.0": người duyệt tự quyết bằng tay).
  const spdxDenied = (expr) =>
    expr
      .replace(/[()]/g, ' ')
      .split(/\s+(?:OR|AND|WITH)\s+|\s+/)
      .some((id) => denied.has(id));

  /**
   * @param {{ecosystem:string,name:string,version:string,license:string,scope:'prod'|'dev',licenseFileSha256?:string}} p
   * @returns {{status:'allowed'|'exception'|'denied'|'unreviewed', note?:string}}
   */
  function evaluate(p) {
    const banned = (policy.deniedPackages ?? []).find(
      (d) =>
        d.ecosystem === p.ecosystem &&
        nameMatches(d.name, p.name, p.ecosystem) &&
        versionInRange(p.version, d.version ?? '*'),
    );
    if (banned) return { status: 'denied', note: `package bị cấm (${banned.name} ${banned.version ?? '*'}): ${banned.reason}` };

    if (spdxDenied(p.license)) return { status: 'denied', note: 'giấy phép thuộc danh sách denied (exception không áp dụng)' };
    if (spdxAllowed(p.license)) return { status: 'allowed' };

    const ex = (policy.exceptions ?? []).find((e) => e.ecosystem === p.ecosystem && nameMatches(e.name, p.name, p.ecosystem));
    if (!ex) return { status: 'unreviewed' };

    if (!versionInRange(p.version, ex.version)) {
      return {
        status: 'unreviewed',
        note: `exception chỉ duyệt version "${ex.version ?? '(thiếu)'}", bản đang dùng ${p.version}: đọc lại giấy phép rồi nâng version trong policy`,
      };
    }
    if (p.license === 'FILE' && (!ex.licenseFileSha256 || ex.licenseFileSha256 !== p.licenseFileSha256)) {
      return {
        status: 'unreviewed',
        note: `file LICENSE có sha256 ${p.licenseFileSha256 ?? '(không đọc được)'} khác bản đã duyệt ${ex.licenseFileSha256 ?? '(thiếu)'}: đọc lại giấy phép rồi cập nhật licenseFileSha256 trong policy`,
      };
    }
    if (ex.devOnly && p.scope === 'prod') {
      return { status: 'denied', note: 'exception chỉ cho dev nhưng package nằm trong phụ thuộc production' };
    }
    return { status: 'exception', note: `${ex.license}: ${ex.reason}` };
  }

  return { evaluate };
}
