import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from '@/app/App';
import { initI18n } from '@/shared/i18n';
import '@/index.css';

const rootElement = document.getElementById('root');
if (!rootElement) {
  throw new Error('Không tìm thấy phần tử #root');
}

// N10: khôi phục ngôn ngữ đã chọn TRƯỚC lần vẽ đầu. Mặc định `vi` có sẵn trong bundle → xong ngay;
// `en` chờ chunk bản dịch (vài KB) để không nháy tiếng Việt rồi mới đổi. initI18n không bao giờ reject.
void initI18n().then(() => {
  createRoot(rootElement).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
});
