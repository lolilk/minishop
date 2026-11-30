// Test chính sách giấy phép (sửa sau Cổng G6): các ca âm chứng minh exception KHÔNG làm thủng chính sách.
//
//   node --test scripts/tests/license-policy.test.mjs
//
// Dùng đúng scripts/licenses/policy.json của repo (không phải policy giả) → đổi policy làm hỏng luật thì test đỏ.
// Ca cuối chạy license-report.mjs thật trên một thư mục NuGet giả trong thư mục tạm của hệ điều hành.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, describe, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { compareVersions, createPolicy, versionInRange } from '../licenses/policy.mjs';

const policyUrl = new URL('../licenses/policy.json', import.meta.url);
const reportPath = fileURLToPath(new URL('../licenses/license-report.mjs', import.meta.url));
const policy = JSON.parse(readFileSync(policyUrl, 'utf8'));
const { evaluate } = createPolicy(policy);
const mediatorEx = policy.exceptions.find((e) => e.name === 'Mediator.Abstractions');

const pkg = (over) => ({ ecosystem: 'nuget', name: 'X', version: '1.0.0', license: 'MIT', scope: 'prod', ...over });

describe('so sánh version / dải version', () => {
  test('so sánh số từng phần, prerelease nhỏ hơn bản chính thức', () => {
    assert.equal(compareVersions('3.0.10', '3.0.2'), 1);
    assert.equal(compareVersions('3.0', '3.0.0'), 0);
    assert.equal(compareVersions('8.0.0-beta.1', '8.0.0'), -1);
  });
  test('dải: bản cụ thể, * và điều kiện ghép', () => {
    assert.ok(versionInRange('3.0.2', '3.0.2'));
    assert.ok(!versionInRange('3.0.3', '3.0.2'));
    assert.ok(versionInRange('7.9.9', '*'));
    assert.ok(versionInRange('3.5.0', '>=3.0.0 <4.0.0'));
    assert.ok(!versionInRange('4.0.0', '>=3.0.0 <4.0.0'));
    assert.ok(!versionInRange('1.0.0', undefined), 'exception thiếu version không được khớp');
  });
});

describe('ca dương (hiện trạng repo)', () => {
  test('MIT → allowed', () => assert.equal(evaluate(pkg()).status, 'allowed'));
  test('Mediator 3.0.2 type=file, sha256 đúng → exception', () => {
    const r = evaluate(pkg({ name: 'Mediator.Abstractions', version: '3.0.2', license: 'FILE', licenseFileSha256: mediatorEx.licenseFileSha256 }));
    assert.equal(r.status, 'exception');
  });
  test('FluentAssertions 7.x (còn Apache-2.0) không bị cấm', () => {
    assert.equal(evaluate(pkg({ name: 'FluentAssertions', version: '7.2.0', license: 'Apache-2.0' })).status, 'allowed');
  });
  test('Mediator (MIT) không bị nhầm với MediatR*', () => {
    assert.equal(evaluate(pkg({ name: 'Mediator.SourceGenerator', version: '3.0.2', license: 'MIT' })).status, 'allowed');
  });
});

describe('ca âm', () => {
  test('exception lệch version → unreviewed, kèm hướng dẫn nâng version', () => {
    const r = evaluate(pkg({ name: 'Mediator.Abstractions', version: '4.0.0', license: 'FILE', licenseFileSha256: mediatorEx.licenseFileSha256 }));
    assert.equal(r.status, 'unreviewed');
    assert.match(r.note, /đọc lại giấy phép rồi nâng version/);
  });
  test('cùng version nhưng file LICENSE đổi (sha256 khác) → unreviewed', () => {
    const r = evaluate(pkg({ name: 'Mediator.Abstractions', version: '3.0.2', license: 'FILE', licenseFileSha256: 'deadbeef' }));
    assert.equal(r.status, 'unreviewed');
    assert.match(r.note, /sha256/);
  });
  test('package có exception đổi sang giấy phép SPDX bị cấm → denied (exception không vượt được)', () => {
    const r = evaluate(pkg({ name: 'Mediator.Abstractions', version: '3.0.2', license: 'BUSL-1.1' }));
    assert.equal(r.status, 'denied');
  });
  test('exception devOnly xuất hiện ở production → denied', () => {
    const r = evaluate(pkg({ ecosystem: 'npm', name: 'sentry', version: '0.50.0', license: 'FSL-1.1-Apache-2.0', scope: 'prod' }));
    assert.equal(r.status, 'denied');
  });
  for (const [name, version] of [
    ['Swashbuckle.AspNetCore', '10.0.0'],
    ['Duende.IdentityServer', '7.0.0'],
    ['MediatR', '12.4.1'],
    ['MediatR', '13.0.0'],
    ['AutoMapper', '15.0.1'],
    ['FluentAssertions', '8.0.0'],
    ['SixLabors.ImageSharp', '3.1.5'],
  ]) {
    test(`deniedPackages: ${name}@${version} (khai báo MIT/Apache) → denied`, () => {
      const r = evaluate(pkg({ name, version, license: 'Apache-2.0' }));
      assert.equal(r.status, 'denied');
      assert.match(r.note, /package bị cấm/);
    });
  }
  test('tên NuGet không phân biệt hoa thường (swashbuckle.aspnetcore)', () => {
    assert.equal(evaluate(pkg({ name: 'swashbuckle.aspnetcore', license: 'MIT' })).status, 'denied');
  });
});

describe('license-report.mjs end-to-end (thư mục NuGet giả)', () => {
  const dir = mkdtempSync(join(tmpdir(), 'minishop-license-test-'));
  after(() => rmSync(dir, { recursive: true, force: true }));

  function fakeNuget(licenseText) {
    const pkgDir = join(dir, 'nuget', 'mediator.abstractions', '3.0.2');
    mkdirSync(pkgDir, { recursive: true });
    writeFileSync(
      join(pkgDir, 'mediator.abstractions.nuspec'),
      '<package><metadata><id>Mediator.Abstractions</id><license type="file">LICENSE</license></metadata></package>',
    );
    writeFileSync(join(pkgDir, 'LICENSE'), licenseText);
    const json = join(dir, 'dotnet.json');
    writeFileSync(
      json,
      JSON.stringify({
        projects: [
          {
            path: '/repo/backend/src/MiniShop.Application/MiniShop.Application.csproj',
            frameworks: [{ topLevelPackages: [{ id: 'Mediator.Abstractions', resolvedVersion: '3.0.2' }] }],
          },
        ],
      }),
    );
    return json;
  }
  const run = (json) =>
    execFileSync(process.execPath, [reportPath, '--dotnet-json', json, '--nuget-dir', join(dir, 'nuget'), '--out', join(dir, 'out')], {
      encoding: 'utf8',
      stdio: 'pipe',
    });

  test('file LICENSE bị sửa → thoát mã 1, in unreviewed + sha256', () => {
    const json = fakeNuget('Business Source License 1.1\n');
    assert.throws(
      () => run(json),
      (err) => err.status === 1 && /unreviewed: nuget Mediator\.Abstractions@3\.0\.2/.test(err.stderr) && /sha256/.test(err.stderr),
    );
    const out = JSON.parse(readFileSync(join(dir, 'out', 'licenses.json'), 'utf8'));
    assert.equal(out[0].status, 'unreviewed');
  });
});
