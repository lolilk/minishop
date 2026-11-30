import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { Link, Navigate, useLocation, useNavigate } from 'react-router';
import { toast } from 'sonner';
import { GoogleLoginButton } from '@/features/auth/GoogleLoginButton';
import { returnToFromState, type AuthRedirectState } from '@/features/auth/return-to';
import { VerifyEmailStep } from '@/features/auth/VerifyEmailStep';
import {
  PASSWORD_MIN_LENGTH,
  registerSchema,
  type RegisterFormValues,
} from '@/features/auth/schemas';
import { useRegister } from '@/shared/api/generated/auth/auth';
import type { AuthUserResponse, RegistrationPendingResponse } from '@/shared/api/generated/model';
import {
  applyProblemToForm,
  problemCode,
  problemStatus,
  retryAfterSeconds,
} from '@/shared/api/problem';
import { useAuthStore } from '@/shared/auth';
import { TextField } from '@/shared/components/text-field';
import { Button } from '@/shared/components/ui/button';
import { translate, useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

const REGISTER_FIELDS = ['fullName', 'email', 'password', 'confirmPassword'] as const;

/** Thông báo chung cho lỗi đăng ký không gắn với ô nào (429, gửi email lỗi, lỗi mạng…). */
function registerErrorMessage(error: unknown): string {
  if (problemStatus(error) === 429) {
    const seconds = retryAfterSeconds(error);
    // 429 theo email (vừa gửi mã cho email này) khác 429 theo IP (rate limiter).
    if (problemCode(error) === 'auth.otp_resend_too_soon' && seconds) {
      return translate('auth.register.otpTooSoonWait', { seconds });
    }
    return seconds
      ? translate('auth.register.tooManyWait', { seconds })
      : translate('auth.register.tooMany');
  }
  if (problemCode(error) === 'email.unavailable')
    return translate('auth.register.emailUnavailable');
  return translate('auth.register.failed');
}

/** 202 của `/auth/register` (đăng ký chờ mã OTP) khác 201 (đã tạo tài khoản) ở trường `expiresAt`. */
function isPending(
  response: AuthUserResponse | RegistrationPendingResponse,
): response is RegistrationPendingResponse {
  return 'expiresAt' in response;
}

/**
 * Màn 3 — Đăng ký (F5): nhập họ tên/email/mật khẩu → `/auth/register`.
 * - 201 (mặc định): tài khoản đã tạo → sang màn Đăng nhập, điền sẵn email.
 * - 202 (chỉ khi server bật xác thực email): sang `VerifyEmailStep` nhập mã OTP → `/auth/register/verify` → Đăng nhập.
 * API không phát token khi đăng ký (chỉ /auth/login phát token + cookie), nên không tự đăng nhập.
 * Form giữ nguyên dữ liệu đã nhập khi quay lại từ bước nhập mã. 429 → báo thử lại sau `Retry-After` giây.
 */
export function Component() {
  const { t } = useT();
  useDocumentTitle(t('auth.register'));
  const location = useLocation();
  const navigate = useNavigate();
  const status = useAuthStore((s) => s.status);
  const returnTo = returnToFromState(location.state);
  const [pending, setPending] = useState<RegistrationPendingResponse | null>(null);

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<RegisterFormValues>({
    resolver: zodResolver(registerSchema),
    defaultValues: { fullName: '', email: '', password: '', confirmPassword: '' },
  });

  const goToLogin = (email: string, verified: boolean) => {
    toast.success(translate(verified ? 'auth.register.verified' : 'auth.register.success'));
    const state: AuthRedirectState = { from: returnTo, email };
    void navigate('/login', { replace: true, state });
  };

  const registerUser = useRegister({
    mutation: {
      onSuccess: (next) => {
        if (isPending(next)) setPending(next);
        else goToLogin(next.email, false);
      },
      onError: (error) => {
        if (applyProblemToForm(error, setError, REGISTER_FIELDS)) return;
        setError('root.server', { type: 'server', message: registerErrorMessage(error) });
      },
    },
  });

  if (status === 'authenticated') return <Navigate to={returnTo} replace />;

  if (pending) {
    return (
      <VerifyEmailStep
        key={pending.resendAvailableAt}
        pending={pending}
        onPendingChange={setPending}
        onVerified={(user) => {
          goToLogin(user.email, true);
        }}
        onBack={(message) => {
          setPending(null);
          if (message) setError('root.server', { type: 'server', message });
        }}
      />
    );
  }

  const onSubmit = handleSubmit(({ fullName, email, password }) => {
    registerUser.mutate({ data: { fullName, email, password } });
  });

  const loginState: AuthRedirectState = { from: returnTo };
  const formError = errors.root?.server?.message;

  return (
    <section className="mx-auto flex w-full max-w-sm flex-col gap-6 py-8">
      <h1 className="text-2xl font-semibold">{t('auth.register')}</h1>

      <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4">
        {formError && (
          <p
            role="alert"
            className="rounded-md border border-destructive/40 px-3 py-2 text-sm text-destructive"
          >
            {formError}
          </p>
        )}
        <TextField
          id="register-full-name"
          label={t('auth.fullName')}
          autoComplete="name"
          error={errors.fullName?.message}
          {...register('fullName')}
        />
        <TextField
          id="register-email"
          label={t('auth.email')}
          type="email"
          autoComplete="email"
          inputMode="email"
          spellCheck={false}
          error={errors.email?.message}
          {...register('email')}
        />
        <TextField
          id="register-password"
          label={t('auth.password')}
          type="password"
          autoComplete="new-password"
          hint={t('auth.password.hint', { min: PASSWORD_MIN_LENGTH })}
          error={errors.password?.message}
          {...register('password')}
        />
        <TextField
          id="register-confirm-password"
          label={t('auth.confirmPassword')}
          type="password"
          autoComplete="new-password"
          error={errors.confirmPassword?.message}
          {...register('confirmPassword')}
        />
        <Button type="submit" size="lg" className="h-10" disabled={registerUser.isPending}>
          {registerUser.isPending ? t('auth.registering') : t('auth.register')}
        </Button>
      </form>

      <GoogleLoginButton returnTo={returnTo} />

      <p className="text-sm text-muted-foreground">
        {t('auth.haveAccount')}{' '}
        <Link to="/login" state={loginState} className="text-primary underline underline-offset-4">
          {t('auth.login')}
        </Link>
      </p>
    </section>
  );
}
