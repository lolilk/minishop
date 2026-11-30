/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

// Đọc file thật (vitest `css: false` làm `?raw` của .css thành chuỗi rỗng); vitest chạy từ thư mục frontend/.
const appCss = readFileSync(join(process.cwd(), 'src/index.css'), 'utf8');
const tailwindTheme = readFileSync(
  join(process.cwd(), 'node_modules/tailwindcss/theme.css'),
  'utf8',
);

/**
 * Contrast tính từ token màu thật (index.css `:root` + bảng màu Tailwind cho badge trạng thái đơn).
 * oklch → sRGB theo công thức OKLab (Björn Ottosson), độ sáng tương đối và tỉ lệ contrast theo WCAG 2.x.
 * Màu có độ trong suốt (`bg-destructive/10`, `ring-ring/50`) được phủ lên nền trắng trong không gian sRGB như trình duyệt.
 */
type Rgb = readonly [number, number, number];

function readOklch(css: string, name: string): Rgb {
  const match = new RegExp(`--${name}:\\s*oklch\\(([^)]+)\\)`).exec(css);
  if (!match?.[1]) throw new Error(`Không thấy token --${name}`);
  const [l = '', c = '', h = '0'] = match[1].trim().split(/\s+/);
  const lightness = l.endsWith('%') ? Number.parseFloat(l) / 100 : Number(l);
  return oklchToSrgb(lightness, Number(c), Number(h));
}

function oklchToSrgb(l: number, c: number, hDeg: number): Rgb {
  const h = (hDeg * Math.PI) / 180;
  const a = c * Math.cos(h);
  const b = c * Math.sin(h);
  const l3 = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3;
  const m3 = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3;
  const s3 = (l - 0.0894841775 * a - 1.291485548 * b) ** 3;
  const linear = [
    4.0767416621 * l3 - 3.3077115913 * m3 + 0.2309699292 * s3,
    -1.2684380046 * l3 + 2.6097574011 * m3 - 0.3413193965 * s3,
    -0.0041960863 * l3 - 0.7034186147 * m3 + 1.707614701 * s3,
  ].map((v) => Math.min(1, Math.max(0, v)));
  const gamma = linear.map((v) => (v <= 0.0031308 ? 12.92 * v : 1.055 * v ** (1 / 2.4) - 0.055));
  return [gamma[0] ?? 0, gamma[1] ?? 0, gamma[2] ?? 0];
}

const over = (fg: Rgb, alpha: number, bg: Rgb): Rgb => [
  fg[0] * alpha + bg[0] * (1 - alpha),
  fg[1] * alpha + bg[1] * (1 - alpha),
  fg[2] * alpha + bg[2] * (1 - alpha),
];

function luminance([r, g, b]: Rgb): number {
  const lin = (v: number) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4);
  return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
}

function contrast(x: Rgb, y: Rgb): number {
  const [hi, lo] = [luminance(x), luminance(y)].sort((p, q) => q - p);
  return ((hi ?? 0) + 0.05) / ((lo ?? 0) + 0.05);
}

const root = appCss.slice(appCss.indexOf(':root {'), appCss.indexOf('.dark {'));
const token = (name: string) => readOklch(root, name);
const tw = (name: string) => readOklch(tailwindTheme, `color-${name}`);
const white = token('background');

describe('Contrast token màu (WCAG AA)', () => {
  const text: [string, Rgb, Rgb][] = [
    ['foreground / background', token('foreground'), white],
    ['muted-foreground / background', token('muted-foreground'), white],
    ['muted-foreground / muted (hover dòng, khung ảnh)', token('muted-foreground'), token('muted')],
    ['primary-foreground / primary (nút chính)', token('primary-foreground'), token('primary')],
    ['secondary-foreground / secondary', token('secondary-foreground'), token('secondary')],
    ['destructive / background (lỗi dưới ô nhập)', token('destructive'), white],
    [
      'destructive / destructive 10% (nút Huỷ/Xoá)',
      token('destructive'),
      over(token('destructive'), 0.1, white),
    ],
    [
      'destructive / destructive 20% (nút Huỷ/Xoá khi hover)',
      token('destructive'),
      over(token('destructive'), 0.2, white),
    ],
    ['primary / background (link)', token('primary'), white],
    ['badge Mới', tw('blue-900'), tw('blue-50')],
    ['badge Đã xác nhận', tw('amber-900'), tw('amber-50')],
    ['badge Hoàn thành', tw('green-900'), tw('green-50')],
    ['badge Đã huỷ', tw('gray-800'), tw('gray-100')],
  ];

  it.each(text)('chữ %s ≥ 4.5:1', (_name, fg, bg) => {
    expect(contrast(fg, bg)).toBeGreaterThanOrEqual(4.5);
  });

  it('vòng focus `ring-ring/50` trên nền trắng ≥ 3:1 (WCAG 1.4.11)', () => {
    expect(contrast(over(token('ring'), 0.5, white), white)).toBeGreaterThanOrEqual(3);
  });

  it('tự kiểm công thức: đen/trắng = 21:1, token cũ muted-foreground 0.556 trên muted < 4.5', () => {
    expect(contrast([0, 0, 0], [1, 1, 1])).toBeCloseTo(21, 5);
    expect(contrast(oklchToSrgb(0.556, 0, 0), token('muted'))).toBeLessThan(4.5);
  });
});

// N10 — chế độ Tối: cùng các cặp màu, lấy token trong khối `.dark { … }` và biến thể `dark:` của badge.
const darkBlock = appCss.slice(appCss.indexOf('.dark {'), appCss.indexOf('@layer base'));
const dark = (name: string) => readOklch(darkBlock, name);
const darkBg = dark('background');

describe('Contrast token màu chế độ Tối (WCAG AA)', () => {
  const text: [string, Rgb, Rgb][] = [
    ['foreground / background', dark('foreground'), darkBg],
    ['card-foreground / card', dark('card-foreground'), dark('card')],
    ['popover-foreground / popover (dialog)', dark('popover-foreground'), dark('popover')],
    ['muted-foreground / background', dark('muted-foreground'), darkBg],
    ['muted-foreground / muted', dark('muted-foreground'), dark('muted')],
    ['muted-foreground / card', dark('muted-foreground'), dark('card')],
    ['primary-foreground / primary (nút chính)', dark('primary-foreground'), dark('primary')],
    ['secondary-foreground / secondary', dark('secondary-foreground'), dark('secondary')],
    ['destructive / background (lỗi dưới ô nhập)', dark('destructive'), darkBg],
    [
      'destructive / destructive 20% (nút Huỷ/Xoá, `dark:bg-destructive/20`)',
      dark('destructive'),
      over(dark('destructive'), 0.2, darkBg),
    ],
    [
      'destructive / destructive 30% (hover, `dark:hover:bg-destructive/30`)',
      dark('destructive'),
      over(dark('destructive'), 0.3, darkBg),
    ],
    ['primary / background (link)', dark('primary'), darkBg],
    ['badge Mới', tw('blue-100'), tw('blue-950')],
    ['badge Đã xác nhận', tw('amber-100'), tw('amber-950')],
    ['badge Hoàn thành', tw('green-100'), tw('green-950')],
    ['badge Đã huỷ', tw('gray-100'), tw('gray-800')],
  ];

  it.each(text)('chữ %s ≥ 4.5:1', (_name, fg, bg) => {
    expect(contrast(fg, bg)).toBeGreaterThanOrEqual(4.5);
  });

  it('vòng focus `ring-ring/50` trên nền tối ≥ 3:1 (WCAG 1.4.11)', () => {
    expect(contrast(over(dark('ring'), 0.5, darkBg), darkBg)).toBeGreaterThanOrEqual(3);
    expect(contrast(over(dark('ring'), 0.5, dark('card')), dark('card'))).toBeGreaterThanOrEqual(3);
  });
});

// N10 — biểu đồ đơn theo ngày: cột `--chart-1`, đường `--chart-2` (+ 3 màu dự phòng cho chuỗi khác).
// Đồ hoạ cần ≥ 3:1 với màu kề bên (WCAG 1.4.11): nền trang, thẻ, và dải `muted` làm nổi ngày đang xem.
// Ngoài ra các màu phải PHÂN BIỆT được với nhau — đo khoảng cách trong OKLab (≈ cảm nhận của mắt).
type Lab = readonly [number, number, number];

function readOklab(css: string, name: string): Lab {
  const match = new RegExp(`--${name}:\\s*oklch\\(([^)]+)\\)`).exec(css);
  if (!match?.[1]) throw new Error(`Không thấy token --${name}`);
  const [l = '', c = '', h = '0'] = match[1].trim().split(/\s+/);
  const hue = (Number(h) * Math.PI) / 180;
  return [Number(l), Number(c) * Math.cos(hue), Number(c) * Math.sin(hue)];
}

const deltaE = (x: Lab, y: Lab) => Math.hypot(x[0] - y[0], x[1] - y[1], x[2] - y[2]);
const CHARTS = ['chart-1', 'chart-2', 'chart-3', 'chart-4', 'chart-5'] as const;
const chartPairs = CHARTS.flatMap((a, i) => CHARTS.slice(i + 1).map((b) => [a, b] as const));

describe.each([
  ['Sáng', root, ['background', 'card', 'muted']],
  ['Tối', darkBlock, ['background', 'card', 'muted']],
] as const)('Token biểu đồ — chế độ %s', (_mode, block, surfaces) => {
  const color = (name: string) => readOklch(block, name);

  it.each(CHARTS.flatMap((chart) => surfaces.map((surface) => [chart, surface] as const)))(
    '%s trên %s ≥ 3:1 (WCAG 1.4.11)',
    (chart, surface) => {
      expect(contrast(color(chart), color(surface))).toBeGreaterThanOrEqual(3);
    },
  );

  it.each(chartPairs)('%s và %s phân biệt được (ΔE OKLab ≥ 0,1)', (a, b) => {
    expect(deltaE(readOklab(block, a), readOklab(block, b))).toBeGreaterThanOrEqual(0.1);
  });

  it.each(CHARTS)(
    '%s nằm trong gamut sRGB (trình duyệt không phải cắt màu → contrast đo đúng)',
    (chart) => {
      const [l, a, b] = readOklab(block, chart);
      const l3 = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3;
      const m3 = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3;
      const s3 = (l - 0.0894841775 * a - 1.291485548 * b) ** 3;
      const linear = [
        4.0767416621 * l3 - 3.3077115913 * m3 + 0.2309699292 * s3,
        -1.2684380046 * l3 + 2.6097574011 * m3 - 0.3413193965 * s3,
        -0.0041960863 * l3 - 0.7034186147 * m3 + 1.707614701 * s3,
      ];
      for (const v of linear) {
        expect(v).toBeGreaterThanOrEqual(0);
        expect(v).toBeLessThanOrEqual(1);
      }
    },
  );

  it('không còn là thang xám (mỗi màu có sắc độ — chroma > 0,05)', () => {
    for (const chart of CHARTS) {
      const [, a, b] = readOklab(block, chart);
      expect(Math.hypot(a, b), chart).toBeGreaterThan(0.05);
    }
  });
});

it('tự kiểm: thang xám cũ của shadcn (chart-1 0.87 trên nền trắng) < 3:1 — lý do phải đổi', () => {
  expect(contrast(oklchToSrgb(0.87, 0, 0), white)).toBeLessThan(3);
  expect(deltaE([0.439, 0, 0], [0.371, 0, 0])).toBeLessThan(0.1); // chart-3 vs chart-4 cũ
});
