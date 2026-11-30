import { setupServer } from 'msw/node';

/** MSW server dùng chung cho mọi test. Mỗi test tự thêm handler bằng `server.use(...)`. */
export const server = setupServer();
