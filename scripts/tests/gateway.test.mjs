// Test cổng nginx (Cổng G6 — T6.1, T6.2, T6.4, T6.5): kiểm hành vi mà chỉ stack compose THẬT mới có
// (nginx → api → postgres/redis), những thứ integration test .NET không chạm tới được.
//
// Chạy trên một stack compose đang lên (vd. sau scripts/compose-smoke.sh), chỉ cần Node ≥ 22 và Docker:
//
//   SMOKE_PROJECT=minishop-g6 WEB_PORT=18080 COMPOSE_SUBNET=172.29.0.0/16 \
//     ./scripts/compose-smoke.sh --build
//   GATEWAY_BASE_URL=http://localhost:18080 GATEWAY_DOCKER_NETWORK=minishop-g6_default \
//     GATEWAY_CLIENT_SUBNET=172.29.0.0/16 node --test scripts/tests/gateway.test.mjs
//
// Biến môi trường:
//   GATEWAY_BASE_URL        URL cổng web (mặc định http://localhost:8080)
//   GATEWAY_DOCKER_NETWORK  mạng compose (<project>_default). Không đặt → bỏ qua test rate limit 2 IP và test
//                           access log của web (project compose suy từ tên mạng).
//   GATEWAY_CLIENT_SUBNET   subnet /16 của mạng đó (= COMPOSE_SUBNET), để đặt IP tĩnh cho 2 client giả.
//   GATEWAY_INTERNAL_URL    URL của web nhìn từ trong mạng compose (mặc định http://web:8080)
//   GATEWAY_NODE_IMAGE      image chạy client trong mạng compose (mặc định node:22.23.5-alpine, ghim version)
//   GATEWAY_COMPOSE_PROJECT tên project compose để đọc log container web (mặc định suy từ
//                           GATEWAY_DOCKER_NETWORK bỏ đuôi `_default`). Không có → bỏ qua test access log.
//   SEED_ADMIN_PASSWORD     mật khẩu admin demo (mặc định Admin@123456)
//
// Test tự tạo dữ liệu của mình (sản phẩm riêng, email ngẫu nhiên), chỉ đăng nhập admin 1 lần từ máy host để
// không ăn vào bucket rate limit login (5 lần/phút/IP) của các bước smoke khác.
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { randomBytes, randomInt, randomUUID } from 'node:crypto';
import { request as httpRequest } from 'node:http';
import { before, describe, test } from 'node:test';
import { promisify } from 'node:util';

const BASE = (process.env.GATEWAY_BASE_URL ?? 'http://localhost:8080').replace(/\/$/, '');
const NETWORK = process.env.GATEWAY_DOCKER_NETWORK;
const CLIENT_SUBNET = process.env.GATEWAY_CLIENT_SUBNET;
const NODE_IMAGE = process.env.GATEWAY_NODE_IMAGE ?? 'node:22.23.5-alpine';
const INTERNAL_URL = process.env.GATEWAY_INTERNAL_URL ?? 'http://web:8080';
const COMPOSE_PROJECT =
  process.env.GATEWAY_COMPOSE_PROJECT ?? NETWORK?.replace(/_default$/, '') ?? undefined;
const ADMIN = {
  email: process.env.SMOKE_ADMIN_EMAIL ?? 'admin@minishop.local',
  password: process.env.SEED_ADMIN_PASSWORD ?? 'Admin@123456',
};
const ORIGIN = new URL(BASE).origin;

const SECURITY_HEADERS = {
  'content-security-policy': /^default-src 'self';.*frame-ancestors 'none'$/,
  'x-frame-options': /^DENY$/,
  'x-content-type-options': /^nosniff$/,
  'referrer-policy': /^strict-origin-when-cross-origin$/,
  'permissions-policy': /^camera=\(\), microphone=\(\), geolocation=\(\)$/,
};

// PNG 1×1 hợp lệ (magic bytes 89 50 4E 47) — API nhận diện định dạng theo nội dung file.
const PNG_1X1 = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==',
  'base64',
);

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** fetch không theo redirect, để thấy đúng response của nginx. */
const get = (path, init = {}) => fetch(`${BASE}${path}`, { redirect: 'manual', ...init });

/**
 * Header xuất hiện đúng 1 lần. fetch gộp header trùng tên bằng ", " → bản trùng (nginx + API cùng thêm)
 * sẽ lộ ra thành "nosniff, nosniff".
 */
function assertSecurityHeaders(response, label) {
  for (const [name, pattern] of Object.entries(SECURITY_HEADERS)) {
    const value = response.headers.get(name);
    assert.ok(value, `${label}: thiếu header ${name}`);
    assert.match(value, pattern, `${label}: ${name} sai hoặc bị lặp: "${value}"`);
  }
}

let adminTokenPromise;

/** Đăng nhập admin demo đúng 1 lần cho cả file (memo), dùng chung cho các test cần quyền Admin. */
function adminToken() {
  adminTokenPromise ??= (async () => {
    const response = await get('/api/v1/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(ADMIN),
    });
    const body = await response.text();
    assert.equal(response.status, 200, `đăng nhập admin demo qua nginx: ${body}`);
    const token = JSON.parse(body).accessToken;
    assert.ok(token, 'login không trả accessToken');
    return token;
  })();
  return adminTokenPromise;
}

describe('health qua nginx (T6.1)', () => {
  test('/health/ready trả Healthy với cả postgres và redis', async () => {
    const response = await get('/health/ready');

    assert.equal(response.status, 200);
    assert.deepEqual(await response.json(), {
      status: 'Healthy',
      checks: { postgres: 'Healthy', redis: 'Healthy' },
    });
  });

  test('/health/live trả 200 và có X-Correlation-Id', async () => {
    const response = await get('/health/live');

    assert.equal(response.status, 200);
    assert.match(response.headers.get('x-correlation-id') ?? '', GUID);
  });
});

describe('correlation id đi xuyên nginx (T6.1)', () => {
  test('id hợp lệ client gửi được API trả lại nguyên văn', async () => {
    const id = `g6-${randomBytes(6).toString('hex')}`;

    const response = await get('/api/v1/products?pageSize=1', {
      headers: { 'X-Correlation-Id': id },
    });

    assert.equal(response.status, 200);
    assert.equal(response.headers.get('x-correlation-id'), id);
  });

  test('không gửi id → API sinh GUID mới, mỗi request một id', async () => {
    const [a, b] = await Promise.all([get('/api/v1/products?pageSize=1'), get('/health/live')]);

    const idA = a.headers.get('x-correlation-id');
    const idB = b.headers.get('x-correlation-id');
    assert.match(idA ?? '', GUID);
    assert.match(idB ?? '', GUID);
    assert.notEqual(idA, idB);
  });

  test('id không an toàn bị thay bằng GUID; ProblemDetails.traceId trùng header', async () => {
    const response = await get(`/api/v1/products/${randomUUID()}`, {
      headers: { 'X-Correlation-Id': 'evil{inject}' },
    });

    assert.equal(response.status, 404);
    const id = response.headers.get('x-correlation-id');
    assert.match(id ?? '', GUID);
    const problem = await response.json();
    assert.equal(problem.status, 404);
    assert.equal(problem.traceId, id);
  });
});

describe('SPA và tài nguyên tĩnh (T6.4)', () => {
  for (const path of ['/', '/products/khong-ton-tai', '/admin/orders?status=New', '/orders/123']) {
    test(`deep link ${path} trả index.html (no-cache) chứ không 404`, async () => {
      const response = await get(path);

      assert.equal(response.status, 200);
      assert.match(response.headers.get('content-type') ?? '', /^text\/html/);
      assert.equal(response.headers.get('cache-control'), 'no-cache');
      assert.match(await response.text(), /<div id="root"><\/div>/);
    });
  }

  test('asset có hash được cache immutable 1 năm; asset không tồn tại → 404 không cache, không phải index.html', async () => {
    const html = await (await get('/')).text();
    const script = html.match(/src="(\/assets\/[^"]+\.js)"/)?.[1];
    assert.ok(script, 'index.html không có <script src="/assets/…js">');

    const asset = await get(script);
    assert.equal(asset.status, 200);
    assert.match(asset.headers.get('content-type') ?? '', /javascript/);
    assert.equal(asset.headers.get('cache-control'), 'public, max-age=31536000, immutable');

    const missing = await get('/assets/khong-ton-tai-123.js');
    assert.equal(missing.status, 404);
    // 404 không được cache immutable 1 năm (nếu không, bản deploy sau có file này cũng không tới được client).
    assert.doesNotMatch(missing.headers.get('cache-control') ?? '', /immutable|max-age=31536000/);
    assert.doesNotMatch(await missing.text(), /<div id="root">/);
  });

  test('nginx không lộ version (server_tokens off)', async () => {
    const response = await get('/');

    assert.equal(response.headers.get('server'), 'nginx');
  });
});

describe('SEO cơ bản (robots.txt, meta description, X-Robots-Tag)', () => {
  for (const path of ['/cart', '/checkout', '/orders/123', '/admin/orders?status=New', '/login', '/register']) {
    test(`trang riêng tư ${path} có X-Robots-Tag noindex (đúng 1 lần) và vẫn đủ header bảo mật`, async () => {
      const response = await get(path);

      assert.equal(response.status, 200);
      assert.equal(response.headers.get('x-robots-tag'), 'noindex, nofollow');
      assertSecurityHeaders(response, path);
    });
  }

  for (const path of ['/', '/products/1', '/?categoryId=1', '/cartoon', '/administrator', '/robots.txt']) {
    test(`trang công khai ${path} KHÔNG có X-Robots-Tag`, async () => {
      const response = await get(path);

      assert.equal(response.status, 200);
      assert.equal(response.headers.get('x-robots-tag'), null);
    });
  }

  test('robots.txt cho crawl trang công khai, chặn /api/, không Disallow trang riêng tư', async () => {
    const response = await get('/robots.txt');
    const body = await response.text();

    assert.equal(response.status, 200);
    assert.match(response.headers.get('content-type') ?? '', /^text\/plain/);
    assert.match(body, /^User-agent: \*$/m);
    assert.match(body, /^Disallow: \/api\/$/m);
    assert.doesNotMatch(body, /^Disallow: \/(cart|checkout|orders|admin|login|register)/m);
  });

  test('index.html có meta description', async () => {
    const html = await (await get('/')).text();

    assert.match(html, /<meta\s+name="description"\s+content="[^"]{20,}"/);
  });
});

describe('header bảo mật của nginx (T6.2)', () => {
  const cases = [
    ['trang SPA /', '/'],
    ['/index.html', '/index.html'],
    ['deep link', '/admin/products'],
    ['JSON của API', '/api/v1/categories'],
    ['ProblemDetails 404 của API', '/api/v1/khong-ton-tai'],
    ['health', '/health/ready'],
    ['404 của nginx', '/assets/khong-ton-tai.css'],
  ];
  for (const [label, path] of cases) {
    test(`${label} có đủ header, mỗi header đúng 1 lần`, async () => {
      assertSecurityHeaders(await get(path), label);
    });
  }

  test('401 của API cũng có header bảo mật (add_header … always)', async () => {
    const response = await get('/api/v1/admin/orders');

    assert.equal(response.status, 401);
    assertSecurityHeaders(response, '401');
  });
});

describe('upload ảnh qua nginx (T6.2, T6.4)', () => {
  let productId;

  before(async () => {
    const auth = { Authorization: `Bearer ${await adminToken()}` };
    const categories = await (await get('/api/v1/categories')).json();
    const categoryId = (Array.isArray(categories) ? categories : categories.items)[0].id;
    const created = await get('/api/v1/admin/products', {
      method: 'POST',
      headers: { ...auth, 'Content-Type': 'application/json' },
      body: JSON.stringify({
        name: `G6 gateway ${randomBytes(4).toString('hex')}`,
        description: 'Sản phẩm tạm của test cổng nginx',
        price: 10000,
        categoryId,
        isVisible: false,
      }),
    });
    assert.equal(created.status, 201, await created.clone().text());
    productId = (await created.json()).id;
  });

  const upload = async (bytes, name = 'a.png') => {
    const form = new FormData();
    form.append('file', new Blob([bytes], { type: 'image/png' }), name);
    return get(`/api/v1/admin/products/${productId}/image`, {
      method: 'POST',
      headers: { Authorization: `Bearer ${await adminToken()}` },
      body: form,
    });
  };

  test('ảnh hợp lệ được lưu và phục vụ qua /uploads với nosniff đúng 1 lần', async () => {
    const response = await upload(PNG_1X1);
    assert.equal(response.status, 200, await response.clone().text());
    const { imageUrl } = await response.json();
    assert.match(imageUrl, /^\/uploads\//);

    const image = await get(imageUrl);
    assert.equal(image.status, 200);
    assert.equal(image.headers.get('content-type'), 'image/png');
    assert.equal(image.headers.get('x-content-type-options'), 'nosniff');
    assert.deepEqual(Buffer.from(await image.arrayBuffer()), PNG_1X1);
    assertSecurityHeaders(image, '/uploads');
  });

  test('body > 3 MB bị nginx chặn 413 (client_max_body_size)', async () => {
    const response = await upload(Buffer.alloc(3 * 1024 * 1024 + 1024, 0x41));

    assert.equal(response.status, 413);
    // Do nginx trả (HTML), không đi tới API → không có X-Correlation-Id.
    assert.equal(response.headers.get('x-correlation-id'), null);
    assertSecurityHeaders(response, '413 nginx');
  });

  test('2 MB < body < 3 MB qua được nginx nhưng API từ chối, ảnh cũ không đổi', async () => {
    const before = await (
      await get(`/api/v1/admin/products/${productId}`, {
        headers: { Authorization: `Bearer ${await adminToken()}` },
      })
    ).json();

    const response = await upload(Buffer.concat([PNG_1X1, Buffer.alloc(2.5 * 1024 * 1024)]));

    assert.equal(response.status, 413);
    // Do API trả (ProblemDetails + correlation id), không phải trang lỗi của nginx.
    assert.match(response.headers.get('x-correlation-id') ?? '', GUID, 'response phải đến từ API');
    assert.equal((await response.json()).status, 413);
    const after = await (
      await get(`/api/v1/admin/products/${productId}`, {
        headers: { Authorization: `Bearer ${await adminToken()}` },
      })
    ).json();
    assert.equal(after.imageUrl, before.imageUrl);
  });
});

describe('cookie refresh cùng origin qua nginx (T6.4, T6.5)', () => {
  test('đăng ký → đăng nhập → refresh bằng cookie SameSite=Strict trả access token mới', async () => {
    const email = `g6-gw-${randomBytes(5).toString('hex')}@minishop.local`;
    const password = 'G6-Passw0rd!';
    const register = await get('/api/v1/auth/register', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Origin: ORIGIN },
      body: JSON.stringify({ email, password, fullName: 'G6 Gateway' }),
    });
    assert.ok([200, 201].includes(register.status), await register.clone().text());

    const login = await get('/api/v1/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Origin: ORIGIN },
      body: JSON.stringify({ email, password }),
    });
    assert.equal(login.status, 200);
    const setCookie = login.headers.getSetCookie().find((c) => c.startsWith('ms_refresh='));
    assert.ok(setCookie, 'login không đặt cookie ms_refresh');
    assert.match(setCookie, /HttpOnly/i);
    assert.match(setCookie, /SameSite=Strict/i);
    assert.match(setCookie, /Path=\/api\/v1\/auth/i);

    const refresh = await get('/api/v1/auth/refresh', {
      method: 'POST',
      headers: { Origin: ORIGIN, Cookie: setCookie.split(';')[0] },
    });
    assert.equal(refresh.status, 200, await refresh.clone().text());
    assert.ok((await refresh.json()).accessToken);
  });
});

describe('rate limit login theo IP client thật sau nginx (T6.2)', () => {
  const run = promisify(execFile);
  const skip =
    !NETWORK || !CLIENT_SUBNET ? 'cần GATEWAY_DOCKER_NETWORK và GATEWAY_CLIENT_SUBNET' : false;

  /**
   * Chạy `count` lần POST /login từ một container có IP tĩnh trong mạng compose, đi qua web:8080 như client
   * thật. Mỗi request tự gửi X-Forwarded-For giả khác nhau: nginx phải GHI ĐÈ bằng $remote_addr.
   */
  async function loginBurst(ip, count) {
    const script = `
      const out = [];
      for (let i = 0; i < ${count}; i++) {
        const r = await fetch('${INTERNAL_URL}/api/v1/auth/login', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', 'X-Forwarded-For': '198.51.100.' + (i + 1) },
          body: JSON.stringify({ email: 'g6-rl-${randomBytes(4).toString('hex')}@minishop.local', password: 'Sai-mat-khau-1' }),
        });
        out.push(r.status);
      }
      console.log(JSON.stringify(out));`;
    const { stdout } = await run(
      'docker',
      [
        'run',
        '--rm',
        '--network',
        NETWORK,
        '--ip',
        ip,
        NODE_IMAGE,
        'node',
        '--input-type=module',
        '-e',
        script,
      ],
      { timeout: 60_000 },
    );
    return JSON.parse(stdout.trim());
  }

  test(
    'client A bị 429 ở lần thứ 6 dù đổi X-Forwarded-For; client B cùng lúc vẫn không bị chặn',
    { skip },
    async () => {
      // Hai IP ngẫu nhiên ở cuối subnet (xa dải cấp động của Docker) → mỗi lần chạy một bucket mới.
      const [a, b] = CLIENT_SUBNET.split('.');
      const third = randomInt(200, 250);
      const ipA = `${a}.${b}.${third}.${randomInt(10, 120)}`;
      const ipB = `${a}.${b}.${third}.${randomInt(130, 250)}`;

      const statusesA = await loginBurst(ipA, 6);
      const statusesB = await loginBurst(ipB, 1);

      assert.ok(
        statusesA.slice(0, 5).every((s) => s !== 429),
        `5 lần đầu của A không được 429: ${statusesA}`,
      );
      assert.equal(
        statusesA[5],
        429,
        `lần thứ 6 của A phải 429 (X-Forwarded-For giả không được tin): ${statusesA}`,
      );
      assert.notEqual(statusesB[0], 429, `B là IP khác, phải có bucket riêng: ${statusesB}`);
    },
  );
});

/**
 * Mở WebSocket handshake thô (node:http) — fetch cấm header Upgrade/Connection. Trả status: 101 nếu nginx
 * chuyển tiếp Upgrade tới API và API chấp nhận, hoặc status HTTP thường nếu bị từ chối. Đóng socket ngay.
 */
function websocketHandshake(path) {
  const url = new URL(path, BASE);
  return new Promise((resolve, reject) => {
    const req = httpRequest(url, {
      headers: {
        Connection: 'Upgrade',
        Upgrade: 'websocket',
        'Sec-WebSocket-Version': '13',
        'Sec-WebSocket-Key': randomBytes(16).toString('base64'),
        Origin: ORIGIN,
      },
      timeout: 10_000,
    });
    req.on('upgrade', (res, socket) => {
      socket.destroy();
      resolve(res.statusCode);
    });
    req.on('response', (res) => {
      res.resume();
      resolve(res.statusCode);
    });
    req.on('timeout', () => req.destroy(new Error(`handshake ${path} quá 10 s`)));
    req.on('error', reject);
    req.end();
  });
}

describe('hub SignalR qua nginx (N8, T7.2)', () => {
  const run = promisify(execFile);
  const project = NETWORK?.replace(/_default$/, '');

  /** Negotiate bằng header rồi handshake WebSocket với JWT trong query, đúng như client SignalR trình duyệt. */
  async function connectWithQueryToken(token) {
    const negotiate = await get('/api/v1/hubs/orders/negotiate?negotiateVersion=1', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
    });
    const body = await negotiate.text();
    assert.equal(negotiate.status, 200, `negotiate qua nginx: ${body}`);
    const { connectionToken } = JSON.parse(body);
    assert.ok(connectionToken, 'negotiate không trả connectionToken');
    return websocketHandshake(
      `/api/v1/hubs/orders?id=${encodeURIComponent(connectionToken)}&access_token=${encodeURIComponent(token)}`,
    );
  }

  test('WebSocket không có token → 401 từ API (nginx không chặn bằng 400/426)', async () => {
    assert.equal(await websocketHandshake('/api/v1/hubs/orders?id=khong-co'), 401);
  });

  test('WebSocket có JWT qua ?access_token= → 101 Switching Protocols qua nginx', async () => {
    assert.equal(await connectWithQueryToken(await adminToken()), 101);
  });

  test(
    'access log của nginx không ghi query string → JWT trong ?access_token= không lọt ra docker logs',
    { skip: project ? false : 'cần GATEWAY_DOCKER_NETWORK (<project>_default) để tìm container web' },
    async () => {
      const token = await adminToken();
      // Đánh dấu request bằng path riêng để chắc chắn log của CHÍNH request này đã được ghi.
      const marker = `/api/v1/hubs/orders-log-${randomBytes(4).toString('hex')}`;
      await websocketHandshake(`${marker}?access_token=${encodeURIComponent(token)}`);
      await connectWithQueryToken(token);

      const { stdout: id } = await run('docker', [
        'ps', '-q',
        '--filter', `label=com.docker.compose.project=${project}`,
        '--filter', 'label=com.docker.compose.service=web',
      ]);
      const container = id.trim().split('\n')[0];
      assert.ok(container, `không tìm thấy container web của project ${project}`);

      // nginx ghi log WebSocket khi kết nối đóng → chờ tối đa 5 s cho tới khi thấy marker.
      let logs = '';
      for (let i = 0; i < 25 && !logs.includes(marker); i++) {
        const { stdout, stderr } = await run('docker', ['logs', container], { maxBuffer: 64 * 1024 * 1024 });
        logs = stdout + stderr;
        if (!logs.includes(marker)) await new Promise((r) => setTimeout(r, 200));
      }
      assert.ok(logs.includes(marker), 'access log của web không có request vừa gửi (access_log bị tắt?)');
      assert.ok(!logs.includes(token), 'access log của web chứa JWT (query string bị ghi)');
      assert.ok(!logs.includes('access_token='), 'access log của web còn ghi query access_token=');
    },
  );
});

describe('access log của nginx không ghi query string (T7.2 review, N8)', () => {
  const run = promisify(execFile);
  const skip = !COMPOSE_PROJECT ? 'cần GATEWAY_COMPOSE_PROJECT hoặc GATEWAY_DOCKER_NETWORK' : false;

  /** Log (stdout + stderr) của container web thuộc project compose, từ thời điểm `since`. */
  async function webLogs(since) {
    const { stdout: ids } = await run('docker', [
      'ps',
      '-q',
      '--filter',
      `label=com.docker.compose.project=${COMPOSE_PROJECT}`,
      '--filter',
      'label=com.docker.compose.service=web',
    ]);
    const id = ids.trim().split('\n')[0];
    assert.ok(id, `không thấy container web của project ${COMPOSE_PROJECT}`);
    const { stdout, stderr } = await run('docker', ['logs', '--since', since, id], {
      maxBuffer: 64 * 1024 * 1024,
    });
    return stdout + stderr;
  }

  test(
    'JWT trong ?access_token của hub SignalR và query của route khác không xuất hiện trong log web',
    { skip },
    async () => {
      // Lùi 2s: đồng hồ Docker (VM Colima/Desktop) có thể lệch nhẹ so với host.
      const since = new Date(Date.now() - 2000).toISOString();
      const probe = `probe-${randomBytes(6).toString('hex')}`;
      const marker = `g6log${randomBytes(4).toString('hex')}`;
      const paths = [
        // Đúng dạng client SignalR gửi khi bắt tay WebSocket / negotiate.
        `/api/v1/hubs/orders?id=${marker}&access_token=${probe}`,
        `/api/v1/hubs/orders/negotiate?negotiateVersion=1&access_token=${probe}`,
        `/api/v1/products?pageSize=1&search=${probe}&m=${marker}`,
        `/admin/orders?status=${probe}`,
      ];
      for (const path of paths) {
        // Referer cũng mang probe trong query → định dạng log phải cắt cả query của Referer.
        await (await get(path, { headers: { Referer: `${ORIGIN}/orders?token=${probe}` } })).text();
      }

      // Đối chứng: log THỰC SỰ có dòng của các request trên (path vẫn được ghi), nếu không test sẽ đạt giả.
      let logs = '';
      for (let i = 0; i < 10; i++) {
        logs = await webLogs(since);
        if (logs.includes('/api/v1/hubs/orders/negotiate') && logs.includes('/api/v1/products')) break;
        await new Promise((resolve) => setTimeout(resolve, 300));
      }
      assert.match(logs, /"GET \/api\/v1\/hubs\/orders HTTP\/1\.1"/, 'access log thiếu dòng của hub');
      assert.match(logs, /"GET \/api\/v1\/products HTTP\/1\.1"/, 'access log thiếu dòng của /products');

      assert.ok(!logs.includes(probe), `log web chứa giá trị query (${probe}):\n${logs}`);
      assert.ok(!logs.includes(marker), `log web chứa query string (${marker})`);
      assert.doesNotMatch(logs, /access_token=/);
    },
  );
});
