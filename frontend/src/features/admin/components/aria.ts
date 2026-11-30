/** Ghép id cho `aria-describedby` (bỏ phần rỗng); không có gì → undefined. */
export function describedBy(...ids: (string | false | undefined)[]): string | undefined {
  const joined = ids.filter(Boolean).join(' ');
  return joined === '' ? undefined : joined;
}
