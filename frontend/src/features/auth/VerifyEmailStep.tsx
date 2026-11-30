import { zodResolver } from '@hookform/resolvers/zod';
import { useEffect, useState } from 'react';
import { useForm } from 'react-hook-form';
import {
  OTP_LENGTH,
  verifyRegistrationSchema,
  type VerifyRegistrationFormValues,
} from '@/features/auth/schemas';
import { useResendRegistrationCode, useVerifyRegistration } from '@/shared/api/generated/auth/auth';
import type { AuthUserResponse, RegistrationPendingResponse } from '@/shared/api/generated/model';
import {
  applyProblemToForm,
  problemCode,
  problemStatus,
  retryAfterSeconds,
} from '@/shared/api/problem';
import { TextField } from '@/shared/components/text-field';
import { Button } from '@/shared/components/ui/button';
import { translate, useT } from '@/shared/i18n';
import { toast } from 'sonner';

/** Mã lỗi của backend (`RegistrationErrors`) mà FE phải quay về bước 1. */
const EXPIRED = 'auth.registration_expired';
const ATTEMPTS_EXCEEDED = 'auth.otp_attempts_exceeded';
const EMAIL_UNAVAILABLE = 'email.unavailable';

/** Lỗi làm đăng ký chờ không còn dùng được → thông báo cho bước 1; `undefined` khi vẫn ở bước 2. */
function registrationEndedMessage(error: unknown): string | undefined {
  const code = problemCode(error);
  if (code === EXPIRED) return translate('auth.verify.expired');
  if (code === ATTEMPTS_EXCEEDED) return translate('auth.verify.attemptsExceeded');
  return undefined;
}

function verifyErrorMessage(error: unknown): string {
  if (problemStatus(error) === 429) {
    const seconds = retryAfterSeconds(error);
    return seconds
      ? translate('auth.verify.tooManyWait', { seconds })
      : translate('auth.verify.tooMany');
  }
  if (problemCode(error) === EMAIL_UNAVAILABLE) return translate('auth.register.emailUnavailable');
  return translate('auth.verify.failed');
}

function minutesUntil(iso: string): number {
  return Math.max(1, Math.round((Date.parse(iso) - Date.now()) / 60_000));
}

/** Số giây (làm tròn lên, ≥ 0) còn lại tới `targetMs`; đồng hồ chạy mỗi giây cho tới khi về 0. */
function useSecondsUntil(targetMs: number): number {
  const [now, setNow] = useState(() => Date.now());
  const done = now >= targetMs;

  useEffect(() => {
    if (done) return undefined;
    const timer = window.setInterval(() => {
      setNow(Date.now());
    }, 1000);
    return () => {
      window.clearInterval(timer);
    };
  }, [targetMs, done]);

  return Math.max(0, Math.ceil((targetMs - now) / 1000));
}

interface VerifyEmailStepProps {
  pending: RegistrationPendingResponse;
  /** Gửi lại mã thành công → đăng ký chờ mới (hạn mới, mốc gửi lại mới). Cha đặt `key` theo mốc gửi lại. */
  onPendingChange: (pending: RegistrationPendingResponse) => void;
  /** Đúng mã → tài khoản đã tạo. */
  onVerified: (user: AuthUserResponse) => void;
  /** Quay về bước 1 (người dùng bấm, hoặc đăng ký chờ hết hạn/bị huỷ — kèm thông báo). */
  onBack: (message?: string) => void;
}

/**
 * Bước 2 của Đăng ký (F5): nhập mã OTP 6 số đã gửi tới email. Tài khoản chỉ được tạo khi mã đúng — đăng ký bằng
 * email không có thật không để lại tài khoản rác. Sai mã → lỗi dưới ô (kèm số lần còn lại, từ server); hết hạn hoặc
 * sai quá số lần → về bước 1. Nút "Gửi lại mã" đếm ngược tới `resendAvailableAt`.
 */
export function VerifyEmailStep({
  pending,
  onPendingChange,
  onVerified,
  onBack,
}: VerifyEmailStepProps) {
  const { t } = useT();
  const [resendAt, setResendAt] = useState(() => Date.parse(pending.resendAvailableAt));
  const resendIn = useSecondsUntil(resendAt);
  // Tính một lần lúc mount (không gọi Date.now() trong render). Gửi lại mã → RegisterPage đổi `key` → mount lại.
  const [minutes] = useState(() => minutesUntil(pending.expiresAt));

  const {
    register,
    handleSubmit,
    setError,
    setFocus,
    formState: { errors },
  } = useForm<VerifyRegistrationFormValues>({
    resolver: zodResolver(verifyRegistrationSchema),
    defaultValues: { otp: '' },
  });

  // Vào bước 2: đưa focus vào ô nhập mã (người dùng bàn phím/screen reader biết màn đã đổi qua tiêu đề + nhãn ô).
  useEffect(() => {
    setFocus('otp');
  }, [setFocus]);

  const verify = useVerifyRegistration({
    mutation: {
      onSuccess: (user) => {
        onVerified(user);
      },
      onError: (error) => {
        const ended = registrationEndedMessage(error);
        if (ended) {
          onBack(ended);
          return;
        }
        if (applyProblemToForm(error, setError, ['otp'])) return;
        setError('root.server', { type: 'server', message: verifyErrorMessage(error) });
      },
    },
  });

  const resend = useResendRegistrationCode({
    mutation: {
      onSuccess: (next) => {
        toast.success(translate('auth.verify.resent', { email: next.email }));
        onPendingChange(next); // RegisterPage đổi `key` → bước 2 mount lại với hạn/mốc gửi lại mới, focus ô mã
      },
      onError: (error) => {
        const ended = registrationEndedMessage(error);
        if (ended) {
          onBack(ended);
          return;
        }
        const seconds = problemStatus(error) === 429 ? retryAfterSeconds(error) : undefined;
        if (seconds) setResendAt(Date.now() + seconds * 1000);
        setError('root.server', { type: 'server', message: verifyErrorMessage(error) });
      },
    },
  });

  const onSubmit = handleSubmit(({ otp }) => {
    verify.mutate({ data: { email: pending.email, otp } });
  });

  const formError = errors.root?.server?.message;

  return (
    <section className="mx-auto flex w-full max-w-sm flex-col gap-6 py-8">
      <div className="flex flex-col gap-2">
        <h1 className="text-2xl font-semibold">{t('auth.verify.title')}</h1>
        <p className="text-sm">{t('auth.verify.sentTo', { email: pending.email })}</p>
        <p className="text-sm text-muted-foreground">{t('auth.verify.validity', { minutes })}</p>
      </div>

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
          id="register-otp"
          label={t('auth.verify.code')}
          inputMode="numeric"
          autoComplete="one-time-code"
          maxLength={OTP_LENGTH}
          spellCheck={false}
          className="h-10 text-center font-mono text-lg tracking-[0.5em]"
          error={errors.otp?.message}
          {...register('otp')}
        />
        <Button type="submit" size="lg" className="h-10" disabled={verify.isPending}>
          {verify.isPending ? t('auth.verify.submitting') : t('auth.verify.submit')}
        </Button>
      </form>

      <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
        <Button
          type="button"
          variant="link"
          className="h-auto px-0"
          disabled={resendIn > 0 || resend.isPending}
          onClick={() => {
            resend.mutate({ data: { email: pending.email } });
          }}
        >
          {resend.isPending
            ? t('auth.verify.resending')
            : resendIn > 0
              ? t('auth.verify.resendIn', { seconds: resendIn })
              : t('auth.verify.resend')}
        </Button>
        <Button
          type="button"
          variant="link"
          className="h-auto px-0"
          onClick={() => {
            onBack();
          }}
        >
          {t('auth.verify.changeEmail')}
        </Button>
      </div>
    </section>
  );
}
