#!/usr/bin/env node
// Danh sách giấy phép của MỌI phụ thuộc (NuGet + npm, gồm cả bắc cầu) — T6.6, không cần package ngoài.
//
//   node scripts/licenses/license-report.mjs \
//     --dotnet-json artifacts/licenses/dotnet-packages.json \  # output của `dotnet list package --include-transitive --format json`
//     --nuget-dir ~/.nuget/packages \                          # nơi có file .nuspec (mặc định $NUGET_PACKAGES hoặc ~/.nuget/packages)
//     --npm-dir frontend \                                     # thư mục đã `npm ci` (đọc bằng `npm query '*'`)
//     --out artifacts/licenses
//
// Sinh <out>/licenses.json + <out>/licenses.md. Thoát mã 1 nếu có package/giấy phép bị cấm (denied) hoặc chưa được
// duyệt (không thuộc allowed, không có exception khớp version) — chính sách ở scripts/licenses/policy.json,
// luật áp dụng ở scripts/licenses/policy.mjs (test: scripts/tests/license-policy.test.mjs).
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { createPolicy } from './policy.mjs';

const args = Object.fromEntries(
  process.argv
    .slice(2)
    .reduce((pairs, a, i, all) => (a.startsWith('--') ? [...pairs, [a.slice(2), all[i + 1]]] : pairs), []),
);
const outDir = resolve(args.out ?? 'artifacts/licenses');
const nugetDir = resolve(args['nuget-dir'] ?? process.env.NUGET_PACKAGES ?? join(homedir(), '.nuget', 'packages'));
const policy = JSON.parse(readFileSync(new URL('./policy.json', import.meta.url), 'utf8'));
const { evaluate } = createPolicy(policy);

/** @type {{ecosystem:string,name:string,version:string,license:string,scope:'prod'|'dev',licenseFileSha256?:string,status?:string,note?:string}[]} */
const packages = [];

// ── NuGet: danh sách từ `dotnet list package`, giấy phép đọc từ .nuspec trong thư mục package ──
// `license type="file"`: trả thêm sha256 của file giấy phép trong package → exception chỉ còn hiệu lực khi file
// giống hệt bản người duyệt đã đọc.
function nuspecLicense(id, version) {
  const file = join(nugetDir, id.toLowerCase(), version.toLowerCase(), `${id.toLowerCase()}.nuspec`);
  if (!existsSync(file)) return { license: 'UNKNOWN (thiếu .nuspec — đã restore chưa?)' };
  const xml = readFileSync(file, 'utf8');
  const expr = xml.match(/<license\s+type="expression"\s*>([^<]+)<\/license>/);
  if (expr) return { license: expr[1].trim() };
  const licenseFile = xml.match(/<license\s+type="file"\s*>([^<]+)<\/license>/);
  if (licenseFile) {
    const path = join(dirname(file), licenseFile[1].trim().replace(/\\/g, '/'));
    const licenseFileSha256 = existsSync(path)
      ? createHash('sha256').update(readFileSync(path)).digest('hex')
      : undefined;
    return { license: 'FILE', licenseFileSha256 };
  }
  const url = xml.match(/<licenseUrl>([^<]+)<\/licenseUrl>/);
  if (url) {
    // Package cũ chỉ có licenseUrl: nhận diện vài URL phổ biến, còn lại để người duyệt xem.
    const u = url[1].toLowerCase();
    if (u.includes('licenses/mit') || u.includes('mit-license')) return { license: 'MIT' };
    if (u.includes('apache.org/licenses/license-2.0')) return { license: 'Apache-2.0' };
    return { license: `URL ${url[1]}` };
  }
  return { license: 'UNKNOWN' };
}

if (args['dotnet-json']) {
  const report = JSON.parse(readFileSync(args['dotnet-json'], 'utf8'));
  const seen = new Map();
  for (const project of report.projects ?? []) {
    // Project dưới tests/ chỉ dùng lúc dev; package có mặt ở project src/ là phụ thuộc production.
    const scope = /[\\/]tests[\\/]/.test(project.path) ? 'dev' : 'prod';
    for (const fw of project.frameworks ?? []) {
      for (const p of [...(fw.topLevelPackages ?? []), ...(fw.transitivePackages ?? [])]) {
        const key = `${p.id}@${p.resolvedVersion}`;
        const prev = seen.get(key);
        if (prev) {
          if (scope === 'prod') prev.scope = 'prod';
          continue;
        }
        const entry = {
          ecosystem: 'nuget',
          name: p.id,
          version: p.resolvedVersion,
          ...nuspecLicense(p.id, p.resolvedVersion),
          scope,
        };
        seen.set(key, entry);
        packages.push(entry);
      }
    }
  }
}

// ── npm: `npm query '*'` trả package.json của mọi node trong cây node_modules đã cài ──
function npmLicense(pkg) {
  if (typeof pkg.license === 'string') return pkg.license;
  if (pkg.license?.type) return pkg.license.type;
  if (Array.isArray(pkg.licenses)) {
    return pkg.licenses.map((l) => (typeof l === 'string' ? l : l.type)).join(' OR ');
  }
  return 'UNKNOWN';
}

if (args['npm-dir']) {
  const raw = execFileSync('npm', ['query', '*', '--json'], {
    cwd: resolve(args['npm-dir']),
    encoding: 'utf8',
    maxBuffer: 256 * 1024 * 1024,
  });
  const seen = new Set();
  for (const pkg of JSON.parse(raw)) {
    if (!pkg.location) continue; // gốc dự án (minishop-frontend)
    const key = `${pkg.name}@${pkg.version}`;
    if (seen.has(key)) continue;
    seen.add(key);
    packages.push({
      ecosystem: 'npm',
      name: pkg.name,
      version: pkg.version,
      license: npmLicense(pkg),
      scope: pkg.dev ? 'dev' : 'prod',
    });
  }
}

// ── Áp chính sách (scripts/licenses/policy.mjs) ──
for (const p of packages) Object.assign(p, evaluate(p));

packages.sort((a, b) => a.ecosystem.localeCompare(b.ecosystem) || a.name.localeCompare(b.name));
mkdirSync(outDir, { recursive: true });
writeFileSync(join(outDir, 'licenses.json'), `${JSON.stringify(packages, null, 2)}\n`);

const count = (pred) => packages.filter(pred).length;
const byLicense = Object.entries(
  packages.reduce((acc, p) => ({ ...acc, [p.license]: (acc[p.license] ?? 0) + 1 }), {}),
).sort((a, b) => b[1] - a[1]);
const bad = packages.filter((p) => p.status === 'denied' || p.status === 'unreviewed');
const md = [
  '# Danh sách giấy phép phụ thuộc MiniShop',
  '',
  `Tổng ${packages.length} package (nuget ${count((p) => p.ecosystem === 'nuget')}, npm ${count((p) => p.ecosystem === 'npm')}).`,
  '',
  '| Giấy phép | Số package |',
  '|---|---|',
  ...byLicense.map(([l, n]) => `| ${l} | ${n} |`),
  '',
  '## Exception đã duyệt',
  '',
  '| Hệ | Package | Version | Phạm vi | Ghi chú |',
  '|---|---|---|---|---|',
  ...packages
    .filter((p) => p.status === 'exception')
    .map((p) => `| ${p.ecosystem} | ${p.name} | ${p.version} | ${p.scope} | ${p.note} |`),
  '',
  '## Toàn bộ',
  '',
  '| Hệ | Package | Version | Giấy phép | Phạm vi | Trạng thái |',
  '|---|---|---|---|---|---|',
  ...packages.map(
    (p) => `| ${p.ecosystem} | ${p.name} | ${p.version} | ${p.license} | ${p.scope} | ${p.status} |`,
  ),
  '',
];
writeFileSync(join(outDir, 'licenses.md'), md.join('\n'));

console.log(
  `licenses: ${packages.length} package — allowed ${count((p) => p.status === 'allowed')}, ` +
    `exception ${count((p) => p.status === 'exception')}, denied ${count((p) => p.status === 'denied')}, ` +
    `unreviewed ${count((p) => p.status === 'unreviewed')} → ${outDir}`,
);
if (packages.length === 0) {
  console.error('Không đọc được package nào — kiểm tra --dotnet-json / --npm-dir.');
  process.exit(1);
}
if (bad.length > 0) {
  console.error('Giấy phép bị cấm hoặc chưa duyệt (sửa scripts/licenses/policy.json sau khi đã đọc giấy phép):');
  for (const p of bad) console.error(`  ${p.status}: ${p.ecosystem} ${p.name}@${p.version} (${p.license}, ${p.scope}) ${p.note ?? ''}`);
  process.exit(1);
}
