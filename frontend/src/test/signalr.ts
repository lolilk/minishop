/**
 * `@microsoft/signalr` giả cho Vitest (gắn cho MỌI test trong `src/test/setup.ts` bằng `vi.mock`).
 * jsdom không có server WebSocket và MSW không giả giao thức SignalR, nên thay cả module: test điều khiển
 * kết nối qua `fakeSignalR` (đọc option đã truyền, giả server gửi sự kiện, giả reconnect).
 * Chỉ cài phần API mà `src/features/orders/realtime/order-hub.ts` dùng.
 */

type Listener = (...args: unknown[]) => void;

interface FakeHttpOptions {
  accessTokenFactory?: () => string | Promise<string>;
}

interface FakeRetryPolicy {
  nextRetryDelayInMilliseconds: (context: { previousRetryCount: number }) => number | null;
}

export const HubConnectionState = {
  Disconnected: 'Disconnected',
  Connecting: 'Connecting',
  Connected: 'Connected',
  Disconnecting: 'Disconnecting',
  Reconnecting: 'Reconnecting',
} as const;

export const LogLevel = {
  Trace: 0,
  Debug: 1,
  Information: 2,
  Warning: 3,
  Error: 4,
  Critical: 5,
  None: 6,
} as const;

export class FakeHubConnection {
  readonly url: string;
  readonly options: FakeHttpOptions;
  readonly retryPolicy: FakeRetryPolicy | undefined;
  state: string = HubConnectionState.Disconnected;
  startCalls = 0;
  stopCalls = 0;
  private readonly listeners = new Map<string, Listener[]>();
  private readonly reconnectedListeners: (() => void)[] = [];
  private readonly closeListeners: (() => void)[] = [];

  constructor(url: string, options: FakeHttpOptions, retryPolicy: FakeRetryPolicy | undefined) {
    this.url = url;
    this.options = options;
    this.retryPolicy = retryPolicy;
  }

  on(method: string, listener: Listener): void {
    this.listeners.set(method, [...(this.listeners.get(method) ?? []), listener]);
  }

  onreconnected(listener: () => void): void {
    this.reconnectedListeners.push(listener);
  }

  onclose(listener: () => void): void {
    this.closeListeners.push(listener);
  }

  start(): Promise<void> {
    this.startCalls += 1;
    const error = fakeSignalR.startError;
    if (error !== null) return Promise.reject(error);
    this.state = HubConnectionState.Connected;
    return Promise.resolve();
  }

  stop(): Promise<void> {
    this.stopCalls += 1;
    this.state = HubConnectionState.Disconnected;
    return Promise.resolve();
  }

  /** Giả server gọi method xuống client. */
  emit(method: string, ...args: unknown[]): void {
    for (const listener of this.listeners.get(method) ?? []) listener(...args);
  }

  /** Giả `withAutomaticReconnect` nối lại thành công. */
  simulateReconnected(): void {
    for (const listener of this.reconnectedListeners) listener();
  }
}

export class HubConnectionBuilder {
  private url = '';
  private options: FakeHttpOptions = {};
  private retryPolicy: FakeRetryPolicy | undefined;

  withUrl(url: string, options: FakeHttpOptions = {}): this {
    this.url = url;
    this.options = options;
    return this;
  }

  withAutomaticReconnect(retryPolicy?: FakeRetryPolicy): this {
    this.retryPolicy = retryPolicy;
    return this;
  }

  configureLogging(): this {
    return this;
  }

  build(): FakeHubConnection {
    const connection = new FakeHubConnection(this.url, this.options, this.retryPolicy);
    fakeSignalR.connections.push(connection);
    return connection;
  }
}

export const fakeSignalR = {
  /** Mọi kết nối đã `build()` trong test hiện tại, theo thứ tự. */
  connections: [] as FakeHubConnection[],
  /** Đặt khác `null` để `start()` thất bại. */
  startError: null as Error | null,
  /** Các kết nối đang mở (đã start thành công, chưa stop). */
  active(): FakeHubConnection[] {
    return this.connections.filter((c) => c.state === HubConnectionState.Connected);
  },
  reset(): void {
    this.connections = [];
    this.startError = null;
  },
};
