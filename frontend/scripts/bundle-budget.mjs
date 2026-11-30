// Đo ngân sách tải đầu sau `npm run build` (T6.3): JS + CSS mà dist/index.html tải ngay (entry, modulepreload,
// stylesheet) cộng bao đóng `import` tĩnh của chúng; tuỳ chọn cộng thêm chunk của route đầu tiên (mặc định trang chủ
// `ProductListPage`). Không cần package ngoài — chỉ node:zlib.
// Dùng: node scripts/bundle-budget.mjs [TênChunkRoute] [ngânSáchKB]
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';

const [routeChunk = 'ProductListPage', budgetArg = '200'] = process.argv.slice(2);
const budgetKb = Number(budgetArg);
// fileURLToPath thay vì URL.pathname: chạy được cả trên Windows (pathname là /F:/… và có %20).
const dist = fileURLToPath(new URL('../dist/', import.meta.url));
const assets = join(dist, 'assets');
const html = readFileSync(join(dist, 'index.html'), 'utf8');

const gzipKb = (file) => gzipSync(readFileSync(join(assets, file)), { level: 9 }).length / 1024;
const fromHtml = [...html.matchAll(/(?:src|href)="\/assets\/([^"]+\.(?:js|css))"/g)].map(
  (m) => m[1],
);

// `import{a as b}from"./x.js"` / `import"./x.js"` (tĩnh) — bỏ qua `import("./x.js")` (lazy).
const staticImport = /import\s*(?:[\w$,{}*\s]+?from\s*)?["']\.\/([^"']+\.js)["']/g;
function closure(entries) {
  const seen = new Set();
  const stack = [...entries];
  while (stack.length > 0) {
    const file = stack.pop();
    if (seen.has(file)) continue;
    seen.add(file);
    if (!file.endsWith('.js')) continue;
    for (const m of readFileSync(join(assets, file), 'utf8').matchAll(staticImport))
      stack.push(m[1]);
  }
  return seen;
}

const sum = (files) => [...files].reduce((total, f) => total + gzipKb(f), 0);
const initial = closure(fromHtml);
const routeFile = readdirSync(assets).find(
  (f) => f.startsWith(`${routeChunk}-`) && f.endsWith('.js'),
);
const withRoute = routeFile ? closure([...initial, routeFile]) : initial;

for (const f of [...withRoute].sort((a, b) => gzipKb(b) - gzipKb(a))) {
  console.log(`${initial.has(f) ? 'đầu ' : 'route'}  ${gzipKb(f).toFixed(2).padStart(7)} KB  ${f}`);
}
const initialKb = sum(initial);
const routeKb = sum(withRoute);
console.log(`Tải đầu (index.html + import tĩnh): ${initialKb.toFixed(1)} KB gzip`);
console.log(
  `Tải đầu + route ${routeChunk}: ${routeKb.toFixed(1)} KB gzip (ngân sách ${budgetKb} KB)`,
);
if (routeKb > budgetKb) {
  console.error(`Vượt ngân sách ${(routeKb - budgetKb).toFixed(1)} KB`);
  process.exit(1);
}
