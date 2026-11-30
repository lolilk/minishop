import { defineConfig } from 'orval';

/**
 * Sinh client + type từ snapshot OpenAPI (`openapi/v1.json`, xuất bằng `npm run openapi:export`).
 * Kết quả trong `src/shared/api/generated/` — KHÔNG sửa tay; đổi contract thì chạy lại `npm run gen:api`.
 */
export default defineConfig({
  minishop: {
    input: { target: './openapi/v1.json' },
    output: {
      mode: 'tags-split',
      target: './src/shared/api/generated/endpoints.ts',
      schemas: './src/shared/api/generated/model',
      client: 'react-query',
      httpClient: 'axios',
      clean: true,
      override: {
        mutator: { path: './src/shared/api/http.ts', name: 'httpClient' },
      },
    },
  },
});
