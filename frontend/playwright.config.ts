import { defineConfig, devices } from '@playwright/test';

/**
 * E2E Playwright (T6.7 / N4) — chạy trên stack compose THẬT (nginx + api + postgres + redis), không tự dựng server.
 * Dựng stack trước, rồi chạy test (từ thư mục frontend/):
 *
 *   SMOKE_PROJECT=minishop-e2e WEB_PORT=18081 COMPOSE_SUBNET=172.30.0.0/16 ../scripts/compose-smoke.sh --build
 *   npx playwright install chromium          # lần đầu: tải Chromium đúng bản của @playwright/test đã ghim
 *   E2E_BASE_URL=http://localhost:18081 npx playwright test
 *   docker compose -p minishop-e2e down      # dọn stack (giữ volume)
 *
 * Biến môi trường:
 *   E2E_BASE_URL         origin của web (nginx). Mặc định http://localhost:8080 (compose.yaml).
 *   E2E_ADMIN_EMAIL      tài khoản admin seed. Mặc định admin@minishop.local.
 *   E2E_ADMIN_PASSWORD   mật khẩu admin seed. Mặc định = SEED_ADMIN_PASSWORD hoặc Admin@123456 (.env.example).
 *
 * Vitest KHÔNG quét thư mục này (vite.config.ts chỉ include src/**). Chỉ dùng chromium.
 */
const isCI = !!process.env.CI;

export default defineConfig({
  testDir: './e2e',
  // Kịch bản đi qua nhiều trang + 2 phiên trình duyệt (khách, admin) → cho rộng hơn mặc định 30s.
  timeout: 90_000,
  expect: { timeout: 10_000 },
  // Một luồng dài dùng chung DB thật; chạy tuần tự cho log dễ đọc và không đụng rate limit đăng nhập (5/phút/IP).
  fullyParallel: false,
  workers: 1,
  forbidOnly: isCI,
  // CI: thử lại 1 lần để có trace/video của lần thử lại (on-first-retry). Local: fail ngay để thấy lỗi thật.
  retries: isCI ? 1 : 0,
  reporter: isCI ? [['list'], ['html', { open: 'never' }]] : [['list']],
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:8080',
    locale: 'vi-VN',
    timezoneId: 'Asia/Ho_Chi_Minh',
    trace: 'on-first-retry',
    video: 'on-first-retry',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});
