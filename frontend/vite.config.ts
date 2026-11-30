/// <reference types="vitest/config" />
import { fileURLToPath, URL } from 'node:url';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    // Dev: SPA và API cùng origin qua proxy → cookie refresh (SameSite=Strict, Path=/api/v1/auth) gửi được.
    proxy: {
      '/api': {
        target: process.env.MINISHOP_API_URL ?? 'http://localhost:5047',
        changeOrigin: false,
        // Hub SignalR /api/v1/hubs/orders (N8): chuyển tiếp cả kết nối WebSocket (HTTP Upgrade).
        ws: true,
      },
      // Ảnh sản phẩm do API phục vụ tĩnh tại /uploads/… (imageUrl là đường dẫn tương đối cùng origin).
      '/uploads': {
        target: process.env.MINISHOP_API_URL ?? 'http://localhost:5047',
        changeOrigin: false,
      },
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    css: false,
  },
});
