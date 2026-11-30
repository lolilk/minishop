interface FieldErrorProps {
  id: string;
  message: string | undefined;
}

/** Dòng lỗi dưới một ô (gắn với ô qua `aria-describedby`). */
export function FieldError({ id, message }: FieldErrorProps) {
  if (!message) return null;
  return (
    <p id={id} className="text-sm text-destructive">
      {message}
    </p>
  );
}
