import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { useAuthStore } from '@/shared/auth';
import { resetAuthStore } from '@/test/auth';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const REGISTER = '/api/v1/auth/register';
const VERIFY = '/api/v1/auth/register/verify';
const RESEND = '/api/v1/auth/register/resend';
const STRONG_PASSWORD = 'P@ssw0rd!23';

/** Body 202 của /auth/register: mã đã gửi, chưa có tài khoản. */
function pendingBody(email = 'an@minishop.local', resendInSeconds = 60) {
  const now = Date.now();
  return {
    email,
    expiresAt: new Date(now + 10 * 60_000).toISOString(),
    resendAvailableAt: new Date(now + resendInSeconds * 1000).toISOString(),
  };
}

async function submitRegisterForm(user: ReturnType<typeof userEvent.setup>) {
  await fillForm(user);
  await user.click(screen.getByRole('button', { name: 'Đăng ký' }));
  return screen.findByRole('heading', { level: 1, name: 'Xác thực email' });
}

async function fillForm(user: ReturnType<typeof userEvent.setup>, email = 'an@minishop.local') {
  await user.type(await screen.findByLabelText('Họ tên'), 'Nguyễn Văn An');
  await user.type(screen.getByLabelText('Email'), email);
  await user.type(screen.getByLabelText('Mật khẩu'), STRONG_PASSWORD);
  await user.type(screen.getByLabelText('Nhập lại mật khẩu'), STRONG_PASSWORD);
}

describe('Màn Đăng ký', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.setState({ status: 'anonymous' });
  });

  afterEach(() => {
    resetAuthStore();
  });

  it('email trùng → lỗi server hiện dưới đúng ô Email và focus vào ô đó', async () => {
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json(
          {
            type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
            title: 'Dữ liệu không hợp lệ',
            status: 400,
            errors: { email: ['Email đã được sử dụng.'] },
          },
          { status: 400 },
        ),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');

    await fillForm(user, 'trung@minishop.local');
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    const emailInput = screen.getByLabelText('Email');
    expect(await screen.findByText('Email đã được sử dụng.')).toBeInTheDocument();
    expect(emailInput).toHaveAttribute('aria-invalid', 'true');
    expect(emailInput).toHaveAccessibleDescription('Email đã được sử dụng.');
    expect(emailInput).toHaveFocus();
    // Lỗi chỉ ở ô Email, các ô khác không bị đánh dấu.
    expect(screen.getByLabelText('Họ tên')).not.toHaveAttribute('aria-invalid');
    expect(screen.getByLabelText('Mật khẩu')).not.toHaveAttribute('aria-invalid');
  });

  it('mật khẩu yếu → Zod chặn trước khi gửi, thông báo dưới ô Mật khẩu', async () => {
    // Không khai báo handler: nếu form vẫn gửi request, MSW (onUnhandledFrame: 'error') làm test đỏ.
    const user = userEvent.setup();
    renderRoutes(routes, '/register');

    await user.type(await screen.findByLabelText('Họ tên'), 'An');
    await user.type(screen.getByLabelText('Email'), 'an@minishop.local');
    await user.type(screen.getByLabelText('Mật khẩu'), 'password1');
    await user.type(screen.getByLabelText('Nhập lại mật khẩu'), 'password1');
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByText('Mật khẩu cần ít nhất một chữ hoa.')).toBeInTheDocument();
    expect(screen.getByLabelText('Mật khẩu')).toHaveFocus();
  });

  it('bỏ trống → báo lỗi từng ô, focus ô đầu tiên', async () => {
    const user = userEvent.setup();
    renderRoutes(routes, '/register');

    await user.click(await screen.findByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByText('Vui lòng nhập họ tên.')).toBeInTheDocument();
    expect(screen.getByText('Vui lòng nhập email.')).toBeInTheDocument();
    expect(screen.getByText('Vui lòng nhập mật khẩu.')).toBeInTheDocument();
    expect(screen.getByLabelText('Họ tên')).toHaveFocus();
  });

  it('đăng ký (201, mặc định không xác thực email) → sang Đăng nhập ngay, điền sẵn email', async () => {
    let registerBody: unknown;
    server.use(
      http.post(REGISTER, async ({ request }) => {
        registerBody = await request.json();
        return HttpResponse.json(
          { id: 'u1', email: 'an@minishop.local', fullName: 'Nguyễn Văn An', roles: ['Customer'] },
          { status: 201 },
        );
      }),
    );
    const user = userEvent.setup();
    const { router } = renderRoutes(routes, '/register', { toaster: true });

    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(screen.getByLabelText('Email')).toHaveValue('an@minishop.local');
    expect(await screen.findByText('Đăng ký thành công. Mời bạn đăng nhập.')).toBeInTheDocument();
    expect(screen.queryByText('Xác thực email')).not.toBeInTheDocument();
    expect(registerBody).toEqual({
      fullName: 'Nguyễn Văn An',
      email: 'an@minishop.local',
      password: STRONG_PASSWORD,
    });
  });

  it('khi server bật xác thực email (202) → bước nhập mã (focus ô mã) → đúng mã → sang Đăng nhập, điền sẵn email', async () => {
    let registerBody: unknown;
    let verifyBody: unknown;
    server.use(
      http.post(REGISTER, async ({ request }) => {
        registerBody = await request.json();
        return HttpResponse.json(pendingBody(), { status: 202 });
      }),
      http.post(VERIFY, async ({ request }) => {
        verifyBody = await request.json();
        return HttpResponse.json(
          { id: 'u1', email: 'an@minishop.local', fullName: 'Nguyễn Văn An', roles: ['Customer'] },
          { status: 201 },
        );
      }),
    );
    const user = userEvent.setup();
    const { router } = renderRoutes(routes, '/register');

    await submitRegisterForm(user);

    expect(
      screen.getByText('Chúng tôi đã gửi mã gồm 6 chữ số tới an@minishop.local.'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Mã có hiệu lực trong 10 phút/)).toBeInTheDocument();
    const otp = screen.getByLabelText('Mã xác thực');
    expect(otp).toHaveFocus();
    expect(otp).toHaveAttribute('autocomplete', 'one-time-code');
    expect(otp).toHaveAttribute('inputmode', 'numeric');
    expect(router.state.location.pathname).toBe('/register');

    await user.type(otp, '123456');
    await user.click(screen.getByRole('button', { name: 'Xác thực' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(screen.getByLabelText('Email')).toHaveValue('an@minishop.local');
    expect(registerBody).toEqual({
      fullName: 'Nguyễn Văn An',
      email: 'an@minishop.local',
      password: STRONG_PASSWORD,
    });
    expect(verifyBody).toEqual({ email: 'an@minishop.local', otp: '123456' });
  });

  it('mã sai định dạng → Zod chặn, không gửi request', async () => {
    server.use(http.post(REGISTER, () => HttpResponse.json(pendingBody(), { status: 202 })));
    const user = userEvent.setup();
    renderRoutes(routes, '/register');
    await submitRegisterForm(user);

    await user.type(screen.getByLabelText('Mã xác thực'), '12a4');
    await user.click(screen.getByRole('button', { name: 'Xác thực' }));

    expect(await screen.findByText('Mã xác thực gồm 6 chữ số.')).toBeInTheDocument();
    expect(screen.getByLabelText('Mã xác thực')).toHaveAttribute('aria-invalid', 'true');
  });

  it('mã sai (400 errors.otp) → lỗi của server dưới ô mã, vẫn ở bước 2', async () => {
    server.use(
      http.post(REGISTER, () => HttpResponse.json(pendingBody(), { status: 202 })),
      http.post(VERIFY, () =>
        HttpResponse.json(
          {
            title: 'Dữ liệu không hợp lệ',
            status: 400,
            errors: { otp: ['Mã xác thực không đúng. Bạn còn 4 lần thử.'] },
          },
          { status: 400 },
        ),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');
    await submitRegisterForm(user);

    await user.type(screen.getByLabelText('Mã xác thực'), '000000');
    await user.click(screen.getByRole('button', { name: 'Xác thực' }));

    const otp = screen.getByLabelText('Mã xác thực');
    expect(
      await screen.findByText('Mã xác thực không đúng. Bạn còn 4 lần thử.'),
    ).toBeInTheDocument();
    expect(otp).toHaveAccessibleDescription('Mã xác thực không đúng. Bạn còn 4 lần thử.');
    expect(otp).toHaveFocus();
  });

  it.each([
    [
      'auth.registration_expired',
      'Mã xác thực đã hết hạn hoặc không còn hiệu lực. Vui lòng đăng ký lại.',
    ],
    ['auth.otp_attempts_exceeded', 'Bạn đã nhập sai mã quá nhiều lần. Vui lòng đăng ký lại.'],
  ])('verify trả %s → về bước 1, báo lỗi, giữ dữ liệu đã nhập', async (code, message) => {
    server.use(
      http.post(REGISTER, () => HttpResponse.json(pendingBody(), { status: 202 })),
      http.post(VERIFY, () =>
        HttpResponse.json({ title: 'x', status: 400, code }, { status: 400 }),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');
    await submitRegisterForm(user);

    await user.type(screen.getByLabelText('Mã xác thực'), '000000');
    await user.click(screen.getByRole('button', { name: 'Xác thực' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(message);
    expect(screen.getByRole('heading', { level: 1, name: 'Đăng ký' })).toBeInTheDocument();
    expect(screen.getByLabelText('Họ tên')).toHaveValue('Nguyễn Văn An');
    expect(screen.getByLabelText('Email')).toHaveValue('an@minishop.local');
  });

  it('nút Gửi lại mã khoá và đếm ngược khi chưa tới mốc gửi lại', async () => {
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json(pendingBody('an@minishop.local', 30), { status: 202 }),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');
    await submitRegisterForm(user);

    expect(screen.getByRole('button', { name: /Gửi lại mã sau (29|30) giây/ })).toBeDisabled();
  });

  it('tới mốc gửi lại → Gửi lại mã gọi /resend với email, báo đã gửi, đếm ngược lại', async () => {
    let resendBody: unknown;
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json(pendingBody('an@minishop.local', 0), { status: 202 }),
      ),
      http.post(RESEND, async ({ request }) => {
        resendBody = await request.json();
        return HttpResponse.json(pendingBody(), { status: 202 });
      }),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register', { toaster: true });
    await submitRegisterForm(user);

    await user.click(screen.getByRole('button', { name: 'Gửi lại mã' }));

    expect(await screen.findByText('Đã gửi mã mới tới an@minishop.local.')).toBeInTheDocument();
    expect(resendBody).toEqual({ email: 'an@minishop.local' });
    expect(await screen.findByRole('button', { name: /Gửi lại mã sau \d+ giây/ })).toBeDisabled();
    expect(screen.getByLabelText('Mã xác thực')).toHaveFocus();
  });

  it('Đổi thông tin đăng ký → về bước 1, giữ dữ liệu', async () => {
    server.use(http.post(REGISTER, () => HttpResponse.json(pendingBody(), { status: 202 })));
    const user = userEvent.setup();
    renderRoutes(routes, '/register');
    await submitRegisterForm(user);

    await user.click(screen.getByRole('button', { name: 'Đổi thông tin đăng ký' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Đăng ký' })).toBeInTheDocument();
    expect(screen.getByLabelText('Email')).toHaveValue('an@minishop.local');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('đăng ký lại quá sớm (429 auth.otp_resend_too_soon) → báo mã vừa được gửi, chờ bao nhiêu giây', async () => {
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json(
          { status: 429, title: 'x', code: 'auth.otp_resend_too_soon' },
          { status: 429, headers: { 'Retry-After': '37' } },
        ),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');

    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Mã xác thực vừa được gửi tới email này. Vui lòng chờ 37 giây rồi thử lại.',
    );
  });

  it('không gửi được email (503 email.unavailable) → báo lỗi, ở lại bước 1', async () => {
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json({ status: 503, title: 'x', code: 'email.unavailable' }, { status: 503 }),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');

    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Không gửi được email xác thực lúc này, vui lòng thử lại sau.',
    );
    expect(screen.getByRole('heading', { level: 1, name: 'Đăng ký' })).toBeInTheDocument();
  });

  it('bị giới hạn tần suất (429 + Retry-After) → báo thử lại sau bao nhiêu giây', async () => {
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json(
          { status: 429, title: 'Too Many Requests' },
          { status: 429, headers: { 'Retry-After': '42' } },
        ),
      ),
    );
    const user = userEvent.setup();
    const { router } = renderRoutes(routes, '/register');

    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Bạn đã thử đăng ký quá nhiều lần. Vui lòng thử lại sau 42 giây.',
    );
    expect(router.state.location.pathname).toBe('/register');
    expect(screen.getByRole('button', { name: 'Đăng ký' })).toBeEnabled();
  });

  it('429 không có Retry-After → vẫn báo thử lại sau, không có số giây', async () => {
    server.use(
      http.post(REGISTER, () =>
        HttpResponse.json({ status: 429, title: 'Too Many Requests' }, { status: 429 }),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/register');

    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Bạn đã thử đăng ký quá nhiều lần. Vui lòng thử lại sau.',
    );
  });
});
