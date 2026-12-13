import type { AppState } from './types';

export interface HostResponse<T = unknown> {
  type: 'response';
  id: string;
  ok: boolean;
  data?: T;
  error?: string;
}

export interface HostStateMessage {
  type: 'state';
  state: AppState;
}

type StateListener = (state: AppState) => void;

interface WebViewHost {
  postMessage(message: unknown): void;
  addEventListener(type: 'message', listener: (event: MessageEvent) => void): void;
  removeEventListener(type: 'message', listener: (event: MessageEvent) => void): void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebViewHost;
    };
  }
}

const pending = new Map<string, { resolve: (value: unknown) => void; reject: (error: Error) => void; timer: number }>();
const stateListeners = new Set<StateListener>();
let latestState: AppState | null = null;

export function hasHost(): boolean {
  return Boolean(window.chrome?.webview);
}

export function subscribeState(listener: StateListener): () => void {
  stateListeners.add(listener);
  if (latestState) {
    listener(latestState);
  }

  return () => stateListeners.delete(listener);
}

export function getLatestState(): AppState | null {
  return latestState;
}

function handleMessage(event: MessageEvent): void {
  let payload: HostResponse | HostStateMessage;
  try {
    payload = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
  } catch {
    return;
  }

  if (payload?.type === 'state' && payload.state) {
    latestState = payload.state;
    stateListeners.forEach((listener) => listener(payload.state));
    return;
  }

  if (payload?.type === 'response' && payload.id) {
    const item = pending.get(payload.id);
    if (!item) return;
    pending.delete(payload.id);
    window.clearTimeout(item.timer);
    if (payload.ok) {
      item.resolve(payload.data);
    } else {
      item.reject(new Error(payload.error || '宿主命令执行失败'));
    }
  }
}

let attached = false;

export function attachBridge(): () => void {
  const host = window.chrome?.webview;
  if (!host) {
    return () => undefined;
  }

  if (!attached) {
    host.addEventListener('message', handleMessage);
    attached = true;
  }

  return () => {
    if (attached) {
      host.removeEventListener('message', handleMessage);
      attached = false;
    }
  };
}

export function invoke<T = unknown>(
  command: string,
  payload?: unknown,
  timeoutMs = 45_000
): Promise<T> {
  const host = window.chrome?.webview;
  if (!host) {
    return Promise.reject(new Error('未检测到 WebView2 宿主，请从 RanKeyMap.exe 启动界面。'));
  }

  const id = `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 9)}`;
  return new Promise<T>((resolve, reject) => {
    const timer = window.setTimeout(() => {
      pending.delete(id);
      reject(new Error(`命令超时：${command}`));
    }, timeoutMs);

    pending.set(id, {
      resolve: resolve as (value: unknown) => void,
      reject,
      timer
    });
    host.postMessage(JSON.stringify({ type: 'command', id, command, payload: payload ?? null }));
  });
}
