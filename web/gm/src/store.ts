import { computed, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import { apiGet, apiPost, errorMessage, setAdminKey } from './api';
import type {
  ActionResult,
  AuditRow,
  BackupRow,
  CharacterRow,
  CommandInfo,
  EquipRow,
  ItemCatalogItem,
  ItemCatalogResponse,
  ItemRow,
  OverviewResponse,
  PlayerDetailResponse,
  PlayerInfo,
  PlayerSummary,
  SessionRow,
  GameSettings,
  SettingsResponse,
} from './types';

export const overview = ref<OverviewResponse | null>(null);
export const players = ref<PlayerSummary[]>([]);
export const playerQuery = ref('');
export const selectedUid = ref<number | null>(null);
export const detail = ref<PlayerDetailResponse | null>(null);
export const sessions = ref<SessionRow[]>([]);
export const audit = ref<AuditRow[]>([]);
export const backups = ref<BackupRow[]>([]);
export const logs = ref<string[]>([]);
export const logFile = ref('server');
export const logLines = ref(200);
export const commands = ref<CommandInfo[]>([]);
export const gameSettings = ref<GameSettings | null>(null);
let autoSelectFirstPlayer = true;
export const itemGrantPreset = ref<{ id: number; name: string; enName?: string } | null>(null);
export const catalog = ref<ItemCatalogItem[]>([]);
export const catalogQuery = ref('');
export const catalogLoading = ref(false);
export const activeSection = ref('sec-server');
export const mobileOpen = ref(false);
export const initialLoading = ref(true);
export const refreshing = ref(false);
export const busy = ref(false);

export const selectedPlayer = computed(() => players.value.find((p) => p.uid === selectedUid.value) ?? null);
export const playerInfo = computed<PlayerInfo | null>(() => detail.value?.player ?? null);

export function toast(message: string, type: 'success' | 'error' | 'warning' | 'info' = 'success') {
  ElMessage({ message: String(message ?? ''), type, duration: type === 'error' ? 6000 : 4500, showClose: true, grouping: true });
}

export function showError(error: unknown) {
  toast(errorMessage(error), 'error');
}

export function showResult(title: string, message: string) {
  const text = String(message ?? '（无输出）');
  void ElMessageBox.alert(
    `<pre class="gm-result-pre">${escapeHtml(text)}</pre>`,
    title,
    { dangerouslyUseHTMLString: true, confirmButtonText: '知道了', customClass: 'gm-result-dialog' },
  ).catch(() => undefined);
}

function escapeHtml(value: string): string {
  return value.replace(/[&<>"]/g, (ch) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[ch] || ch));
}

export async function confirmDanger(title: string, message: string, confirmLabel = '确认执行'): Promise<boolean> {
  try {
    await ElMessageBox.confirm(message, title, {
      confirmButtonText: confirmLabel,
      cancelButtonText: '取消',
      type: 'warning',
      customClass: 'gm-confirm gm-confirm--danger',
      distinguishCancelAndClose: true,
    });
    return true;
  } catch {
    return false;
  }
}

export async function refreshOverview(silent = false) {
  try {
    const data = await apiGet<OverviewResponse>('/api/gm/overview');
    overview.value = data;
    sessions.value = data.sessions || [];
    if (!silent) toast('总览已刷新');
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function loadPlayers(query = playerQuery.value, silent = false) {
  try {
    const data = await apiGet<{ ok: boolean; players: PlayerSummary[] }>(`/api/gm/players?q=${encodeURIComponent(query)}`);
    players.value = data.players || [];
    if (autoSelectFirstPlayer && selectedUid.value === null && players.value.length > 0) {
      autoSelectFirstPlayer = false;
      selectedUid.value = players.value[0].uid;
      await loadDetail(true);
    }
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function loadDetail(silent = false) {
  if (!selectedUid.value) {
    detail.value = null;
    return;
  }
  try {
    const data = await apiGet<PlayerDetailResponse>(`/api/gm/player/${selectedUid.value}`);
    detail.value = data;
    sessions.value = sessions.value.length ? sessions.value : sessions.value;
  } catch (error) {
    detail.value = null;
    if (!silent) showError(error);
  }
}

export async function selectPlayer(uid: number | null) {
  selectedUid.value = uid;
  if (uid === null) {
    detail.value = null;
    return;
  }
  await loadDetail();
}

export async function handlePlayerSelect(uid: number | string | null | undefined) {
  autoSelectFirstPlayer = false;
  if (uid === null || uid === undefined || uid === '') {
    await selectPlayer(null);
    return;
  }
  await selectPlayer(Number(uid));
}

export async function bootstrap() {
  initialLoading.value = true;
  try {
    await Promise.all([refreshOverview(true), loadPlayers(playerQuery.value, true)]);
  } finally {
    initialLoading.value = false;
  }
}

export async function refreshAll() {
  if (refreshing.value) return;
  refreshing.value = true;
  try {
    await Promise.all([
      refreshOverview(true),
      loadPlayers(playerQuery.value, true),
      selectedUid.value ? loadDetail(true) : Promise.resolve(),
    ]);
    if (activeSection.value === 'sec-ops') void refreshOps(true);
    toast('已刷新全部数据');
  } catch (error) {
    showError(error);
  } finally {
    refreshing.value = false;
  }
}

export function requirePlayer(): number | null {
  if (!selectedUid.value) {
    toast('请先在顶部选择玩家', 'warning');
    return null;
  }
  return selectedUid.value;
}

export async function runAction(action: string, label: string) {
  const uid = requirePlayer();
  if (!uid) return;
  const destructive = ['all-content', 'stages-all', 'items-max', 'weapons-all', 'characters-all', 'characters-max-gear'];
  if (destructive.includes(action)) {
    const ok = await confirmDanger(`执行：${label}`, '该操作会修改玩家存档，确定继续吗？', '执行');
    if (!ok) return;
  }
  try {
    const data = await apiPost<ActionResult>('/api/gm/action', { uid, action });
    showResult(label, data.message || '完成');
    await loadDetail(true);
  } catch (error) {
    showError(error);
  }
}

export function splitCommandLine(line: string): { command: string; args: string[] } | null {
  const trimmed = line.trim();
  const match = trimmed.match(/^\/([^\s]+)(?:\s+(.*))?$/);
  if (!match) return null;
  const args: string[] = [];
  const rest = match[2] || '';
  const pattern = /"([^"]*)"|'([^']*)'|(\S+)/g;
  let part: RegExpExecArray | null;
  while ((part = pattern.exec(rest)) !== null) args.push(part[1] ?? part[2] ?? part[3]);
  return { command: match[1], args };
}

export async function runCommandLine(line: string, label?: string): Promise<string | null> {
  const uid = requirePlayer();
  if (!uid) return null;
  const parsed = splitCommandLine(line);
  if (!parsed) {
    toast('命令需要以 / 开头，例如 /help', 'warning');
    return null;
  }
  try {
    const data = await apiPost<ActionResult>('/api/gm/command', { uid, command: parsed.command, args: parsed.args });
    const title = label || `/${parsed.command}`;
    if ((data.message || '').includes('\n') || data.message.length > 160) showResult(title, data.message);
    else toast(data.message || '完成');
    await loadDetail(true);
    return data.message;
  } catch (error) {
    showError(error);
    return null;
  }
}

export async function executeCommand(command: string, args: string[], title?: string) {
  const uid = requirePlayer();
  if (!uid) return null;
  try {
    const data = await apiPost<ActionResult>('/api/gm/command', { uid, command, args });
    const label = title || `/${command}`;
    if ((data.message || '').includes('\n') || data.message.length > 160) showResult(label, data.message);
    else toast(data.message || '完成');
    await loadDetail(true);
    return data.message;
  } catch (error) {
    showError(error);
    return null;
  }
}

export async function runConsoleCommand(line: string): Promise<string> {
  const uid = selectedUid.value;
  if (!uid) {
    toast('请先在顶部选择玩家', 'warning');
    return '';
  }
  const raw = line.trim();
  const parsed = splitCommandLine(raw);
  if (!parsed) {
    toast('命令需要以 / 开头，例如 /help', 'warning');
    return '';
  }
  try {
    const data = await apiPost<ActionResult>('/api/gm/command', { uid, command: parsed.command, args: parsed.args });
    await loadDetail(true);
    return `${raw}\n\n${data.message || '（无输出）'}`;
  } catch (error) {
    return `${raw}\n\n错误：${errorMessage(error)}`;
  }
}

export async function editItem(itemId: number, count: number, mode: 'add' | 'remove' | 'set') {
  const uid = requirePlayer();
  if (!uid) return false;
  try {
    const data = await apiPost<{ ok: boolean; message: string; count: number }>('/api/gm/item', { uid, itemId, count, mode });
    toast(data.message || '已修改');
    await loadDetail(true);
    return true;
  } catch (error) {
    showError(error);
    return false;
  }
}

export async function quickItem(itemId: number, mode: 'add' | 'remove', count: number) {
  const uid = requirePlayer();
  if (!uid) return;
  try {
    const data = await apiPost<{ ok: boolean; message: string }>('/api/gm/item', { uid, itemId, count, mode });
    toast(data.message || '已修改');
    await loadDetail(true);
  } catch (error) {
    showError(error);
  }
}

export async function updatePlayer(payload: { name?: string; sign?: string; level?: number }) {
  const uid = requirePlayer();
  if (!uid) return false;
  try {
    const data = await apiPost<ActionResult>('/api/gm/player/update', { uid, ...payload });
    toast(data.message || '已保存');
    await loadDetail(true);
    return true;
  } catch (error) {
    showError(error);
    return false;
  }
}

export async function sendMail(payload: { title: string; content: string; sender: string; attachments: Array<{ itemId: number; count: number }> }) {
  const uid = requirePlayer();
  if (!uid) return false;
  try {
    const data = await apiPost<ActionResult>('/api/gm/mail', { uid, ...payload });
    toast(data.message || '已发送');
    await loadDetail(true);
    return true;
  } catch (error) {
    showError(error);
    return false;
  }
}

export async function kickPlayer(uid: number) {
  const ok = await confirmDanger('踢下线', `确定强制断开 UID ${uid} 的当前会话吗？`, '踢下线');
  if (!ok) return;
  try {
    const data = await apiPost<ActionResult>('/api/gm/kick', { uid });
    toast(data.message || '已踢下线');
    await Promise.all([refreshOverview(true), loadPlayers(playerQuery.value, true)]);
  } catch (error) {
    showError(error);
  }
}

export async function refreshSessions() {
  try {
    const data = await apiGet<{ ok: boolean; sessions: SessionRow[] }>('/api/gm/sessions');
    sessions.value = data.sessions || [];
  } catch (error) {
    showError(error);
  }
}

export async function refreshAudit(silent = false) {
  try {
    const data = await apiGet<{ ok: boolean; entries: AuditRow[] }>('/api/gm/audit?limit=150');
    audit.value = data.entries || [];
    if (!silent) toast('审计日志已刷新');
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function refreshBackups(silent = false) {
  try {
    const query = selectedUid.value ? `?uid=${selectedUid.value}` : '';
    const data = await apiGet<{ ok: boolean; backups: BackupRow[] }>(`/api/gm/backups${query}`);
    backups.value = data.backups || [];
    if (!silent) toast('备份列表已刷新');
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function refreshLogs(silent = false) {
  try {
    const data = await apiGet<{ ok: boolean; lines?: string[]; error?: string }>(
      `/api/gm/logs?file=${encodeURIComponent(logFile.value)}&lines=${logLines.value}`,
    );
    logs.value = data.lines || [];
    if (data.error && !silent) toast(data.error, 'warning');
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function refreshOps(silent = false) {
  await Promise.all([refreshSessions(), refreshAudit(true), refreshBackups(true), refreshLogs(true)]);
  if (!silent) toast('运维数据已刷新');
}

export async function createBackup(note: string) {
  const uid = requirePlayer();
  if (!uid) return;
  try {
    const data = await apiPost<ActionResult & { id: string }>('/api/gm/backup', { uid, note });
    toast(data.message || '已创建备份');
    await refreshBackups(true);
  } catch (error) {
    showError(error);
  }
}

export async function restoreBackup(id: string) {
  const ok = await confirmDanger('恢复备份', '恢复会用备份覆盖该玩家的账号/角色/背包/关卡存档，且要求玩家离线。确定继续吗？', '恢复');
  if (!ok) return;
  try {
    const data = await apiPost<ActionResult>('/api/gm/backup/restore', { id });
    toast(data.message || '已恢复');
    await Promise.all([refreshBackups(true), selectedUid.value ? loadDetail(true) : Promise.resolve()]);
  } catch (error) {
    showError(error);
  }
}

export async function loadCommands(silent = false) {
  try {
    const data = await apiGet<{ code: number; data: CommandInfo[] }>('/api/AscNet/commands');
    commands.value = data.data || [];
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function loadGameSettings(silent = false) {
  try {
    const data = await apiGet<SettingsResponse>('/api/gm/settings');
    gameSettings.value = data.settings;
  } catch (error) {
    if (!silent) showError(error);
  }
}

export async function searchCatalog(query: string): Promise<ItemCatalogItem[]> {
  catalogQuery.value = query;
  catalogLoading.value = true;
  try {
    const data = await apiGet<ItemCatalogResponse>(`/api/gm/catalog/items?q=${encodeURIComponent(query)}&limit=80`);
    catalog.value = data.items || [];
    return data.items || [];
  } catch (error) {
    showError(error);
    return [];
  } finally {
    catalogLoading.value = false;
  }
}

export function saveAdminKey(value: string) {
  setAdminKey(value);
  toast(value.trim() ? '管理员密钥已保存' : '已清除管理员密钥');
}

export function jumpToSection(id: string) {
  activeSection.value = id;
  mobileOpen.value = false;
  window.setTimeout(() => {
    const element = document.getElementById(id);
    if (element) element.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, 30);
}

export function openItemGrant(item: { id: number; name: string; enName?: string }) {
  itemGrantPreset.value = item;
  jumpToSection('sec-item-grant');
}

export function syncActiveSectionOnScroll() {
  const ids = ['sec-server', 'sec-players', 'sec-characters', 'sec-equips', 'sec-items', 'sec-item-grant', 'sec-cosmetics', 'sec-mail', 'sec-progress', 'sec-console', 'sec-ops', 'sec-settings'];
  let current = ids[0];
  for (const id of ids) {
    const element = document.getElementById(id);
    if (element && element.getBoundingClientRect().top <= 140) current = id;
  }
  activeSection.value = current;
}

export type { CharacterRow, EquipRow, ItemRow };
