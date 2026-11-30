import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { googleErrorMessage, googleLoginHref } from '@/features/auth/google-login';
import { useAuthStore } from '@/shared/auth';
import { resetAuthStore } from '@/test/auth';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const GOOGLE_LINK = { name: 'Tiếp tục với Google' };

describe('googleLoginHref', () => {
  it('encode returnUrl là đường dẫn nội bộ (giữ query)', () => {
    expect(googleLoginHref('/orders?page=2&status=New')).toBe(
      '/api/v1/auth/google?returnUrl=%2Forders%3Fpage%3D2%26status%3DNew',
    );
    expect(googleLoginHref('/')).toBe('/api/v1/auth/google?returnUrl=%2F');
  });

  it.each([
    '//evil.example/phish',
    '/\\evil.example',
    'https://evil.example',
    'javascript:alert(1)',
    'orders',
    '',
    '/\norders',
  ])('returnUrl xấu %j → "/"', (bad) => {
    expect(googleLoginHref(bad)).toBe('/api/v1/auth/google?returnUrl=%2F');
  });
});

describe('googleErrorMessage', () => {
  it('mã lạ / rỗng / trùng tên thuộc tính Object → thông điệp chung', () => {
    const generic = 'Không đăng nhập được bằng Google. Vui lòng thử lại.';
    expect(googleErrorMessage('google_failed')).toBe(generic);
    expect(googleErrorMessage('<script>')).toBe(generic);
    expect(googleErrorMessage('')).toBe(generic);
    expect(googleErrorMessage('constructor')).toBe(generic);
    expect(googleErrorMessage('__proto__')).toBe(generic);
  });
});

describe('Nút Google ở màn Đăng nhập / Đăng ký', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.setState({ status: 'anonymous' });
  });

  afterEach(() => {
    resetAuthStore();
  });

  it('/login: là link <a href> thường tới API, returnUrl = state.from đã encode, có ngăn cách "hoặc"', async () => {
    renderRoutes(routes, { pathname: '/login', state: { from: '/orders?page=2' } });

    const link = await screen.findByRole('link', GOOGLE_LINK);
    expect(link.tagName).toBe('A');
    expect(link).toHaveAttribute('href', '/api/v1/auth/google?returnUrl=%2Forders%3Fpage%3D2');
    expect(screen.getByText('hoặc')).toBeInTheDocument();
  });

  it('/login: state.from trỏ ra ngoài → returnUrl "/"', async () => {
    renderRoutes(routes, { pathname: '/login', state: { from: '//evil.example/phish' } });

    expect(await screen.findByRole('link', GOOGLE_LINK)).toHaveAttribute(
      'href',
      '/api/v1/auth/google?returnUrl=%2F',
    );
  });

  it('/register: cũng có nút Google, mặc định returnUrl "/"', async () => {
    renderRoutes(routes, '/register');

    expect(await screen.findByRole('heading', { name: 'Đăng ký' })).toBeInTheDocument();
    expect(screen.getByRole('link', GOOGLE_LINK)).toHaveAttribute(
      'href',
      '/api/v1/auth/google?returnUrl=%2F',
    );
  });

  it('dùng được bằng bàn phím: Tab tới được link Google sau nút submit', async () => {
    const user = userEvent.setup();
    renderRoutes(routes, '/login');

    const submit = await screen.findByRole('button', { name: 'Đăng nhập' });
    submit.focus();
    await user.tab();
    expect(screen.getByRole('link', GOOGLE_LINK)).toHaveFocus();
  });
});

describe('Lỗi đăng nhập Google từ ?error=', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.setState({ status: 'anonymous' });
  });

  afterEach(() => {
    resetAuthStore();
  });

  it.each([
    [
      'google_not_allowed',
      'Tài khoản quản trị không dùng đăng nhập Google. Hãy đăng nhập bằng email và mật khẩu.',
    ],
    [
      'google_locked_out',
      'Tài khoản đang bị tạm khoá do đăng nhập sai nhiều lần. Vui lòng thử lại sau ít phút.',
    ],
    ['google_failed', 'Không đăng nhập được bằng Google. Vui lòng thử lại.'],
    ['ma_la_bat_ky', 'Không đăng nhập được bằng Google. Vui lòng thử lại.'],
  ])(
    'error=%s → hiện đúng thông điệp trong role="alert" rồi xoá param khỏi URL',
    async (code, msg) => {
      const { router } = renderRoutes(routes, `/login?error=${code}&keep=1`);

      expect(await screen.findByRole('alert')).toHaveTextContent(msg);
      await waitFor(() => {
        expect(router.state.location.search).toBe('?keep=1');
      });
      // Thay thế (replace) chứ không thêm mục lịch sử → Back không quay lại URL có lỗi.
      expect(router.state.historyAction).toBe('REPLACE');
      expect(router.state.location.pathname).toBe('/login');
      // Sau khi xoá param, thông điệp vẫn còn trên màn.
      expect(screen.getByRole('alert')).toHaveTextContent(msg);
      expect(screen.getByLabelText('Email')).not.toHaveAttribute('aria-invalid');
    },
  );

  it('xoá param vẫn giữ state.from (returnUrl của nút Google không đổi)', async () => {
    const { router } = renderRoutes(routes, {
      pathname: '/login',
      search: '?error=google_failed',
      state: { from: '/cart' },
    });

    await screen.findByRole('alert');
    await waitFor(() => {
      expect(router.state.location.search).toBe('');
    });
    expect(router.state.location.state).toEqual({ from: '/cart' });
    expect(screen.getByRole('link', GOOGLE_LINK)).toHaveAttribute(
      'href',
      '/api/v1/auth/google?returnUrl=%2Fcart',
    );
  });

  it('không có ?error → không hiện alert', async () => {
    renderRoutes(routes, '/login');

    expect(await screen.findByRole('heading', { name: 'Đăng nhập' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('đăng nhập lại bằng mật khẩu → lỗi Google được thay bằng kết quả mới', async () => {
    server.use(
      http.post('/api/v1/auth/login', () =>
        HttpResponse.json(
          { status: 401, title: 'Unauthorized', code: 'auth.invalid_credentials' },
          { status: 401 },
        ),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/login?error=google_failed');

    expect(await screen.findByRole('alert')).toHaveTextContent('Google');
    await user.type(screen.getByLabelText('Email'), 'khach@minishop.local');
    await user.type(screen.getByLabelText('Mật khẩu'), 'SaiMatKhau@1');
    await user.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('Email hoặc mật khẩu không đúng.');
    });
  });
});
