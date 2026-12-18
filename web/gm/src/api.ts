import { ref } from 'vue';

let pendingCount = 0;
const busyListeners = new Set<(busy: boolean) => void>();

export const adminKey = ref(localStorage.getItem('ascnet_gm_key') || '');

export function setAdminKey(value: string) {
  adminKey.value = value.trim();
  if (adminKey.value) localStorage.setItem('ascnet_gm_key', adminKey.value);
  else localStorage.removeItem('ascnet_gm_key');
}

function emitBusy() {
  const busy = pendingCount > 0;
  busyListeners.forEach((fn) => fn(busy));
}

export function subscribeBusy(listener: (busy: boolean) => void) {
  busyListeners.add(listener);
  listener(pendingCount > 0);
  return () => {
    busyListeners.delete(listener);
  };
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  pendingCount += 1;
  emitBusy();
  try {
    const headers = new Headers(init?.headers || {});
    if (adminKey.value) headers.set('X-AscNet-Admin-Key', adminKey.value);
    let response: Response;
    try {
      response = await fetch(path, { ...init, headers });
    } catch {
      throw new Error('无法连接服务端，请确认 AscNet 服务仍在运行');
    }
    let json: unknown;
    try {
      json = await response.json();
    } catch {
      throw new Error(`服务端响应异常（HTTP ${response.status}）`);
    }
    const body = json as { ok?: boolean; error?: string } | null;
    if (!body || body.ok !== true) {
      if (response.status === 403) throw new Error('无权限：请在「设置」中填写管理员密钥');
      throw new Error(body?.error || `请求失败（HTTP ${response.status}）`);
    }
    return body as T;
  } finally {
    pendingCount = Math.max(0, pendingCount - 1);
    emitBusy();
  }
}

export function apiGet<T>(path: string): Promise<T> {
  return request<T>(path);
}

export function apiPost<T = unknown>(path: string, payload: unknown = {}): Promise<T> {
  return request<T>(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
