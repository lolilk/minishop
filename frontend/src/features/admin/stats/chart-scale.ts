/**
 * Toán vẽ biểu đồ (thuần, test được không cần DOM): thang trục "tròn" và bước nhãn trục ngày.
 */

/** Số khoảng chia trục Y — hai trục (số đơn, doanh thu) cùng số khoảng nên chung được đường lưới. */
export const Y_INTERVALS = 4;

/** Bước "đẹp" 1 / 2 / 2,5 / 5 × 10ⁿ không nhỏ hơn `raw`. */
export function niceStep(raw: number): number {
  if (!(raw > 0)) return 1;
  const exponent = 10 ** Math.floor(Math.log10(raw));
  const fraction = raw / exponent;
  const nice =
    fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 2.5 ? 2.5 : fraction <= 5 ? 5 : 10;
  return nice * exponent;
}

export interface AxisScale {
  /** Giá trị ở đỉnh trục (= step × Y_INTERVALS). */
  max: number;
  /** Giá trị các vạch từ 0 tới max. */
  ticks: number[];
}

/** Thang trục từ 0 đủ chứa `maxValue`; `integer` → bước nguyên ≥ 1 (số đơn không có "nửa đơn"). */
export function axisScale(maxValue: number, integer: boolean): AxisScale {
  let step = niceStep(maxValue / Y_INTERVALS);
  if (integer) step = Math.max(1, Math.ceil(step));
  const ticks = Array.from({ length: Y_INTERVALS + 1 }, (_, i) => i * step);
  return { max: step * Y_INTERVALS, ticks };
}

/** Hiện nhãn ngày cách nhau mỗi `n` cột để nhãn (rộng ~`labelWidth` px) không đè nhau. */
export function labelEvery(dayCount: number, plotWidth: number, labelWidth = 48): number {
  const fit = Math.max(1, Math.floor(plotWidth / labelWidth));
  return Math.max(1, Math.ceil(dayCount / fit));
}
