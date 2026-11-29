import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Proxy /api sang API: trình duyệt gọi cùng origin, không cần CORS.
export default defineConfig({
  plugins: [react()],
  server: { proxy: { '/api': 'http://localhost:5047' } },
});
