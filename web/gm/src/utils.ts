export function fmtTime(unix: number | undefined | null): string {
  if (!unix) return '—';
  const date = new Date(Number(unix) * 1000);
  if (Number.isNaN(date.getTime())) return '—';
  return date.toLocaleString('zh-CN', { hour12: false });
}

export function tableRows<T>(rows: T[]): Record<string, any>[] {
  return rows as unknown as Record<string, any>[];
}

export function fmtNumber(value: number | undefined | null): string {
  return Number(value ?? 0).toLocaleString('zh-CN');
}
