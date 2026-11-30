import { http, HttpResponse } from 'msw';
import type {
  AdminOrderDetailDto,
  AdminOrderSummaryDto,
  OrderStatus,
  PagedResultOfAdminOrderSummaryDto,
} from '@/shared/api/generated/model';

export const ADMIN_ORDERS_URL = '/api/v1/admin/orders';
export const ADMIN_ORDER_URL = '/api/v1/admin/orders/:id';
export const adminOrderPath = (id: string) => `${ADMIN_ORDERS_URL}/${id}`;

type Action = 'confirm' | 'complete' | 'cancel';

const STATUS_VI: Record<OrderStatus, string> = {
  New: 'Mới',
  Confirmed: 'Đã xác nhận',
  Completed: 'Hoàn thành',
  Cancelled: 'Đã huỷ',
};
const ACTION_VI: Record<Action, string> = {
  confirm: 'xác nhận',
  complete: 'hoàn thành',
  cancel: 'huỷ',
};

/** State machine giống Domain: New → Confirmed | Cancelled; Confirmed → Completed. */
const NEXT: Record<Action, Partial<Record<OrderStatus, OrderStatus>>> = {
  confirm: { New: 'Confirmed' },
  complete: { Confirmed: 'Completed' },
  cancel: { New: 'Cancelled' },
};

/** Id đơn thứ `i` (UUID hợp lệ; 8 hex cuối khác nhau → mã rút gọn khác nhau). */
export function adminOrderId(i: number): string {
  return `0193a1b2-c3d4-7e5f-8a9b-0c1d${String(i).padStart(8, '0')}`;
}

/** Đơn mẫu với cờ `can*` suy từ trạng thái (như server). */
export function adminOrder(
  i: number,
  status: OrderStatus = 'New',
  overrides: Partial<AdminOrderDetailDto> = {},
): AdminOrderDetailDto {
  return withFlags({
    id: adminOrderId(i),
    status,
    total: 1_250_000,
    createdAt: new Date(Date.UTC(2026, 10, 1, 3, 0) + i * 60_000).toISOString(),
    updatedAt: null,
    customer: {
      id: `cust-${String(i)}`,
      fullName: `Khách ${String(i)}`,
      email: `khach${String(i)}@minishop.local`,
    },
    shipping: { recipientName: 'Nguyễn Văn A', phone: '0901234567', address: '12 Lê Lợi, Q1' },
    items: [
      {
        productId: 'p1',
        productName: 'Áo thun',
        unitPrice: 250_000,
        quantity: 3,
        lineTotal: 750_000,
      },
      {
        productId: 'p2',
        productName: 'Quần jean',
        unitPrice: 500_000,
        quantity: 1,
        lineTotal: 500_000,
      },
    ],
    canConfirm: false,
    canComplete: false,
    canCancel: false,
    ...overrides,
  });
}

function withFlags(order: AdminOrderDetailDto): AdminOrderDetailDto {
  return {
    ...order,
    canConfirm: order.status === 'New',
    canComplete: order.status === 'Confirmed',
    canCancel: order.status === 'New',
  };
}

function toSummary(o: AdminOrderDetailDto): AdminOrderSummaryDto {
  return {
    id: o.id,
    status: o.status,
    total: o.total,
    itemCount: o.items.length,
    createdAt: o.createdAt,
    customerName: o.customer.fullName,
    customerEmail: o.customer.email,
    canConfirm: o.canConfirm,
    canComplete: o.canComplete,
    canCancel: o.canCancel,
  };
}

interface RecordedRequest {
  method: string;
  path: string;
  search: string;
}

/**
 * API admin đơn hàng giả lập có trạng thái: list lọc `status` (phân biệt hoa thường, sai → 400), mới nhất
 * trước, phân trang; chuyển trạng thái theo state machine, sai luồng → 409 `order.invalid_transition`
 * (detail tiếng Việt như server). `setStatus` giả lập "admin khác vừa sửa" để kiểm 409.
 */
export function adminOrdersApi(seed: AdminOrderDetailDto[] = [adminOrder(1)]) {
  const orders = seed.map((o) => ({ ...o }));
  const requests: RecordedRequest[] = [];

  const record = (request: Request) => {
    const url = new URL(request.url);
    requests.push({ method: request.method, path: url.pathname, search: url.search });
  };
  const notFound = () =>
    HttpResponse.json(
      { status: 404, title: 'Không tìm thấy', detail: 'Không tìm thấy đơn hàng.' },
      { status: 404 },
    );

  const transition = (action: Action) =>
    http.post<{ id: string }>(`${ADMIN_ORDER_URL}/${action}`, ({ request, params }) => {
      record(request);
      const index = orders.findIndex((o) => o.id === params.id);
      const order = orders[index];
      if (!order) return notFound();
      const next = NEXT[action][order.status];
      if (!next) {
        return HttpResponse.json(
          {
            status: 409,
            title: 'Trạng thái đơn không cho phép thao tác này',
            detail: `Không thể ${ACTION_VI[action]} đơn đang ở trạng thái ${STATUS_VI[order.status]}.`,
            code: 'order.invalid_transition',
          },
          { status: 409 },
        );
      }
      const updated = withFlags({ ...order, status: next, updatedAt: '2026-11-20T08:00:00Z' });
      orders[index] = updated;
      return HttpResponse.json(updated);
    });

  const handlers = [
    http.get(ADMIN_ORDERS_URL, ({ request }) => {
      record(request);
      const url = new URL(request.url);
      const status = url.searchParams.get('status');
      if (status !== null && !(status in STATUS_VI)) {
        return HttpResponse.json(
          { status: 400, title: 'Dữ liệu không hợp lệ', errors: { status: ['Sai trạng thái'] } },
          { status: 400 },
        );
      }
      const page = Number(url.searchParams.get('page') ?? '1');
      const pageSize = Number(url.searchParams.get('pageSize') ?? '20');
      const matched = orders
        .filter((o) => status === null || o.status === status)
        .sort((a, b) => b.createdAt.localeCompare(a.createdAt));
      const body: PagedResultOfAdminOrderSummaryDto = {
        items: matched.slice((page - 1) * pageSize, page * pageSize).map(toSummary),
        page,
        pageSize,
        totalCount: matched.length,
        totalPages: Math.ceil(matched.length / pageSize),
      };
      return HttpResponse.json(body);
    }),
    http.get<{ id: string }>(ADMIN_ORDER_URL, ({ request, params }) => {
      record(request);
      const order = orders.find((o) => o.id === params.id);
      return order ? HttpResponse.json(order) : notFound();
    }),
    transition('confirm'),
    transition('complete'),
    transition('cancel'),
  ];

  return {
    handlers,
    orders,
    requests,
    /** Các request khớp method + đường dẫn. */
    find: (method: string, path: string) =>
      requests.filter((r) => r.method === method && r.path === path),
    /** Giả lập admin khác vừa đổi trạng thái đơn (server đổi, cache FE chưa biết). */
    setStatus: (id: string, status: OrderStatus) => {
      const index = orders.findIndex((o) => o.id === id);
      const order = orders[index];
      if (order) orders[index] = withFlags({ ...order, status });
    },
  };
}
