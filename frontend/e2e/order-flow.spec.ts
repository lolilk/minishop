import { randomUUID } from 'node:crypto';
import { expect, test, type Page, type WebSocket } from '@playwright/test';

/**
 * Luồng chính của đề (T6.7 / N4), chạy trên stack compose thật qua nginx (cùng origin):
 * đăng ký → đăng nhập → thêm giỏ → đặt hàng → admin xác nhận → khách thấy trạng thái mới
 * (toast realtime SignalR N8 ngay trên trang đang mở, rồi tải lại trang để chắc trạng thái đã lưu ở server).
 *
 * Dữ liệu: mỗi lần chạy đăng ký một khách mới (email ngẫu nhiên) → chạy lại nhiều lần trên cùng DB vẫn độc lập.
 * Sản phẩm lấy từ dữ liệu seed (thẻ đầu tiên ở trang chủ); admin là tài khoản seed (.env.example).
 */

const ADMIN_EMAIL = process.env.E2E_ADMIN_EMAIL ?? 'admin@minishop.local';
const ADMIN_PASSWORD =
  process.env.E2E_ADMIN_PASSWORD ?? process.env.SEED_ADMIN_PASSWORD ?? 'Admin@123456';

/** Mật khẩu thoả quy tắc đăng ký (≥ 8 ký tự, hoa, thường, số, ký tự đặc biệt). Chỉ dùng cho tài khoản test. */
const CUSTOMER_PASSWORD = 'E2e@Passw0rd!';

const HUB_PATH = '/api/v1/hubs/orders';

/** Mã đơn rút gọn như UI hiển thị: 8 hex cuối của id, viết hoa (order-format.ts → shortOrderId). */
function shortOrderId(id: string): string {
  return id.replace(/-/g, '').slice(-8).toUpperCase();
}

/**
 * Chờ kết nối hub SignalR của khách bắt tay xong (frame đầu tiên server gửi = handshake response `{}`).
 * Phải gọi TRƯỚC khi đăng nhập: kết nối mở ngay khi phiên khách bắt đầu. Sau đó chỉ điều hướng phía client
 * (bấm link), không `page.goto`, để kết nối này còn sống tới lúc admin xác nhận đơn.
 */
async function waitForOrderHubHandshake(page: Page): Promise<WebSocket> {
  const ws = await page.waitForEvent('websocket', {
    predicate: (socket) => new URL(socket.url()).pathname === HUB_PATH,
  });
  await ws.waitForEvent('framereceived');
  return ws;
}

async function login(page: Page, email: string, password: string): Promise<void> {
  const emailInput = page.getByLabel('Email');
  // Sau đăng ký, form đăng nhập đã điền sẵn email; ghi đè vẫn an toàn.
  await emailInput.fill(email);
  await page.getByLabel('Mật khẩu').fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Đăng xuất' })).toBeVisible();
}

test('khách đăng ký, đặt hàng; admin xác nhận; khách thấy trạng thái mới (realtime + sau khi tải lại)', async ({
  page,
  browser,
}) => {
  const email = `e2e-${randomUUID()}@minishop.local`;
  const fullName = 'Khách E2E';

  // ── 1. Đăng ký → chuyển sang Đăng nhập, email điền sẵn ────────────────────────────────────
  await page.goto('/register');
  await page.getByLabel('Họ tên').fill(fullName);
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(CUSTOMER_PASSWORD);
  await page.getByLabel('Nhập lại mật khẩu').fill(CUSTOMER_PASSWORD);
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();

  await expect(page).toHaveURL(/\/login$/);
  await expect(page.getByRole('heading', { name: 'Đăng nhập', level: 1 })).toBeVisible();
  await expect(page.getByLabel('Email')).toHaveValue(email);

  // ── 2. Đăng nhập (khách) — đồng thời chờ kết nối realtime N8 ─────────────────────────────
  const hubReady = waitForOrderHubHandshake(page);
  await login(page, email, CUSTOMER_PASSWORD);
  await expect(page).toHaveURL(/\/$/);
  await hubReady;

  // ── 3. Thêm sản phẩm đầu tiên ở trang chủ vào giỏ ────────────────────────────────────────
  // Nút ở lưới có nhãn "Thêm vào giỏ — <tên sản phẩm>" (nameInLabel).
  const addButton = page.getByRole('button', { name: /^Thêm vào giỏ — / }).first();
  await expect(addButton).toBeEnabled();
  const addLabel = (await addButton.getAttribute('aria-label')) ?? '';
  const productName = addLabel.replace(/^Thêm vào giỏ — /, '');
  expect(productName).not.toBe('');
  await addButton.click();

  const cartLink = page.getByRole('link', { name: 'Giỏ hàng, 1 sản phẩm' });
  await expect(cartLink).toBeVisible();
  await cartLink.click();

  await expect(page.getByRole('heading', { name: 'Giỏ hàng', level: 1 })).toBeVisible();
  await expect(page.getByRole('list', { name: 'Sản phẩm trong giỏ' })).toContainText(productName);

  // ── 4. Đặt hàng ──────────────────────────────────────────────────────────────────────────
  await page.getByRole('link', { name: 'Đặt hàng' }).click();
  await expect(page.getByRole('heading', { name: 'Đặt hàng', level: 1 })).toBeVisible();
  await expect(page.getByRole('list', { name: 'Sản phẩm sẽ đặt' })).toContainText(productName);

  const shipping = page.getByRole('form', { name: 'Thông tin giao hàng' });
  await shipping.getByLabel('Họ tên người nhận').fill(fullName);
  await shipping.getByLabel('Số điện thoại').fill('0901234567');
  await shipping.getByLabel('Địa chỉ giao hàng').fill('1 Lê Lợi, Phường Bến Nghé, Quận 1, TP.HCM');
  await shipping.getByRole('button', { name: 'Xác nhận đặt hàng' }).click();

  await expect(page).toHaveURL(/\/orders\/[0-9a-f-]{36}$/);
  const orderId = new URL(page.url()).pathname.split('/').pop() ?? '';
  const code = shortOrderId(orderId);
  await expect(page.getByRole('heading', { name: `Đơn hàng #${code}`, level: 1 })).toBeVisible();
  await expect(page.getByText(/^Trạng thái:\s*Mới$/)).toBeVisible();
  // Đặt xong thì giỏ trống (badge header không còn số lượng).
  await expect(page.getByRole('link', { name: 'Giỏ hàng, 0 sản phẩm' })).toBeVisible();

  // ── 5. Admin (context riêng → cookie riêng) xác nhận đơn ─────────────────────────────────
  const adminContext = await browser.newContext();
  try {
    const admin = await adminContext.newPage();
    await admin.goto('/login');
    await login(admin, ADMIN_EMAIL, ADMIN_PASSWORD);

    await admin.goto('/admin/orders?status=New');
    const table = admin.getByRole('table', { name: 'Danh sách đơn hàng quản trị' });
    const row = table.getByRole('row').filter({ hasText: `#${code}` });
    await expect(row).toContainText(email);
    await row.getByRole('link', { name: `Xử lý đơn #${code}` }).click();

    const processing = admin.getByRole('region', { name: 'Xử lý đơn' });
    await expect(processing.getByText(/^Trạng thái:\s*Mới$/)).toBeVisible();
    await processing.getByRole('button', { name: 'Xác nhận đơn' }).click();
    await expect(processing.getByText(/^Trạng thái:\s*Đã xác nhận$/)).toBeVisible();
  } finally {
    await adminContext.close();
  }

  // ── 6. Khách thấy trạng thái mới: toast realtime + badge tự làm mới, không cần tải lại ──
  await expect(page.getByText(`Đơn hàng #${code}: Đã xác nhận`)).toBeVisible();
  await expect(page.getByText(/^Trạng thái:\s*Đã xác nhận$/)).toBeVisible();

  // Tải lại: trạng thái đọc lại từ server (không chỉ là cache phía client).
  await page.reload();
  await expect(page.getByRole('heading', { name: `Đơn hàng #${code}`, level: 1 })).toBeVisible();
  await expect(page.getByText(/^Trạng thái:\s*Đã xác nhận$/)).toBeVisible();
});
