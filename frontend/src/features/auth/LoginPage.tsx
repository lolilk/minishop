import { zodResolver } from '@hookform/resolvers/zod';
import { useEffect } from 'react';
import { useForm } from 'react-hook-form';
import { Link, Navigate, useLocation, useSearchParams } from 'react-router';
import { GOOGLE_ERROR_PARAM, googleErrorMessage } from '@/features/auth/google-login';
import { GoogleLoginButton } from '@/features/auth/GoogleLoginButton';
import {
  emailFromState,
  returnToFromState,
  type AuthRedirectState,
} from '@/features/auth/return-to';
import { loginSchema, type LoginFormValues } from '@/features/auth/schemas';
import { useLogin } from '@/shared/api/generated/auth/auth';
import {
  applyProblemToForm,
  problemCode,
  problemStatus,
  retryAfterSeconds,
} from '@/shared/api/problem';
import { startSession, useAuthStore } from '@/shared/auth';
import { TextField } from '@/shared/components/text-field';
import { Button } from '@/shared/components/ui/button';
import { translate, useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

const LOGIN_FIELDS = ['email', 'password'] as const;

/** Thông báo chung cho lỗi đăng nhập không gắn với ô nào (401, 429, lỗi mạng…). */
function loginErrorMessage(error: unknown): string {
  const status = problemStatus(error);
  if (status === 401 || problemCode(error) === 'auth.invalid_credentials') {
    // Không nói rõ sai email hay mật khẩu (tránh dò tài khoản).
    return translate('auth.login.invalidCredentials');
  }
  if (status === 429) {
    const seconds = retryAfterSeconds(error);
    return seconds
      ? translate('auth.login.tooManyWait', { seconds })
      : translate('auth.login.tooMany');
  }
  return translate('auth.login.failed');
}

/** Màn 4 — Đăng nhập (F6). Thành công thì quay lại trang trước đó (`state.from`, chỉ đường dẫn nội bộ). */
export function Component() {
  const { t } = useT();
  useDocumentTitle(t('auth.login'));
  const location = useLocation();
  const [searchParams, setSearchParams] = useSearchParams();
  const status = useAuthStore((s) => s.status);
  const returnTo = returnToFromState(location.state);

  const form = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: { email: emailFromState(location.state), password: '' },
  });
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = form;

  const login = useLogin({
    mutation: {
      onSuccess: (session) => {
        // Đổi status → authenticated → <Navigate> bên dưới đưa về trang trước.
        startSession(session);
      },
      onError: (error) => {
        if (applyProblemToForm(error, setError, LOGIN_FIELDS)) return;
        setError('root.server', { type: 'server', message: loginErrorMessage(error) });
      },
    },
  });

  // Đăng nhập Google thất bại → API chuyển về /login?error=<mã>. Hiện vào ô lỗi chung của form rồi bỏ
  // `error` khỏi URL (replace, giữ state) để F5 / Back không hiện lại. Lỗi root tự xoá khi submit lần sau.
  const googleError = searchParams.get(GOOGLE_ERROR_PARAM);
  useEffect(() => {
    if (googleError === null) return;
    setError('root.server', { type: 'google', message: googleErrorMessage(googleError) });
    const next = new URLSearchParams(searchParams);
    next.delete(GOOGLE_ERROR_PARAM);
    setSearchParams(next, { replace: true, state: location.state as unknown });
  }, [googleError, searchParams, setSearchParams, setError, location.state]);

  if (status === 'authenticated') return <Navigate to={returnTo} replace />;

  const onSubmit = handleSubmit((values) => {
    login.mutate({ data: values });
  });

  const registerState: AuthRedirectState = { from: returnTo };
  const formError = errors.root?.server?.message;

  return (
    <section className="mx-auto flex w-full max-w-sm flex-col gap-6 py-8">
      <h1 className="text-2xl font-semibold">{t('auth.login')}</h1>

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
          id="login-email"
          label={t('auth.email')}
          type="email"
          autoComplete="email"
          inputMode="email"
          spellCheck={false}
          error={errors.email?.message}
          {...register('email')}
        />
        <TextField
          id="login-password"
          label={t('auth.password')}
          type="password"
          autoComplete="current-password"
          error={errors.password?.message}
          {...register('password')}
        />
        <Button type="submit" size="lg" className="h-10" disabled={login.isPending}>
          {login.isPending ? t('auth.loggingIn') : t('auth.login')}
        </Button>
      </form>

      <GoogleLoginButton returnTo={returnTo} />

      <p className="text-sm text-muted-foreground">
        {t('auth.noAccount')}{' '}
        <Link
          to="/register"
          state={registerState}
          className="text-primary underline underline-offset-4"
        >
          {t('auth.register')}
        </Link>
      </p>
    </section>
  );
}
