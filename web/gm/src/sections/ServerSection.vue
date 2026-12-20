<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import {
  Check,
  Monitor,
  Refresh,
  RefreshLeft,
  SwitchButton,
  VideoPause,
  VideoPlay,
} from '@element-plus/icons-vue';
import { apiPost, errorMessage } from '../api';
import PanelCard from '../components/PanelCard.vue';
import SectionCard from '../components/SectionCard.vue';
import DataTable from '../components/DataTable.vue';
import {
  confirmDanger,
  gameSettings,
  jumpToSection,
  kickPlayer,
  loadGameSettings,
  overview,
  refreshOverview,
  refreshSessions,
  selectPlayer,
  sessions,
  toast,
} from '../store';
import { fmtTime, tableRows } from '../utils';
import type {
  DataTableColumn,
  LaunchGameResponse,
  LaunchOfficialGameResponse,
  SettingsResponse,
  StopGameResponse,
} from '../types';

const server = computed(() => overview.value?.server ?? null);
const stats = computed(() => overview.value?.stats ?? null);
const sessionRows = computed(() => tableRows(sessions.value));
const sessionColumns: DataTableColumn[] = [
  { field: 'uid', label: 'UID', width: 100, slot: 'uid' },
  { field: 'name', label: '玩家', minWidth: 140 },
  { field: 'level', label: '等级', width: 90 },
  { field: 'endpoint', label: '连接地址', minWidth: 180 },
  { field: 'sessionId', label: '会话 ID', minWidth: 180 },
  { field: 'actions', label: '操作', width: 180, sortable: false, slot: 'actions' },
];

const gamePath = ref('');
const patchDir = ref('');
const gamePathFocused = ref(false);
const patchDirFocused = ref(false);
const launchNote = ref('启动游戏时会先停止旧 PGR.exe 进程并自动注入/更新补丁；修改补丁文件前请先停止游戏。');
const launching = ref(false);
const launchingOfficial = ref(false);
const stoppingGame = ref(false);
const stoppingServer = ref(false);
const applyingPatch = ref(false);
const restoringPatch = ref(false);
const serverStopped = ref(false);
let pollTimer: number | null = null;
const timers: number[] = [];

const settings = computed(() => gameSettings.value);
const sdk = computed(() => gameSettings.value?.sdk ?? null);
const running = computed(() => gameSettings.value?.gameProcesses ?? []);
const patchStateInfo = computed(() => {
  switch (gameSettings.value?.state) {
    case 'patched':
      return { label: '补丁已注入', type: 'success' as const };
    case 'clean':
      return { label: '未注入（原版状态）', type: 'info' as const };
    case 'partial':
      return { label: '部分文件存在', type: 'warning' as const };
    case 'modified':
      return { label: '补丁文件被修改', type: 'danger' as const };
    default:
      return { label: gameSettings.value?.state || '未知', type: 'info' as const };
  }
});

watch(
  gameSettings,
  (value) => {
    if (!value) return;
    if (!gamePathFocused.value) gamePath.value = value.gamePath || '';
    if (!patchDirFocused.value) patchDir.value = value.patchDir || '';
  },
  { immediate: true },
);

function fileStatusLabel(status: string): string {
  switch (status) {
    case 'installed':
      return '已注入';
    case 'original':
      return '原版';
    case 'missing':
      return '缺失';
    case 'modified':
      return '已修改';
    case 'unmanaged':
      return '未管理';
    default:
      return status || '未知';
  }
}

function fileStatusType(status: string): 'success' | 'info' | 'warning' | 'danger' {
  if (status === 'installed') return 'success';
  if (status === 'modified') return 'danger';
  if (status === 'unmanaged') return 'warning';
  return 'info';
}

function applySettingsResponse(data: SettingsResponse) {
  gameSettings.value = data.settings;
}

function modeLabel(mode: string): string {
  if (mode === 'official') return '官方';
  if (mode === 'offline') return '离线';
  return '未设置（自动识别）';
}

function accountKindLabel(kind: string): string {
  if (kind === 'official') return '官方账号';
  if (kind === 'offline') return '离线账号';
  return '未知账号';
}

async function refresh() {
  await Promise.all([refreshOverview(), refreshSessions(), loadGameSettings(true)]);
}

async function handleSave() {
  if (!gamePath.value.trim()) {
    toast('请填写游戏安装目录', 'warning');
    return;
  }
  try {
    const data = await apiPost<SettingsResponse>('/api/gm/settings', {
      gamePath: gamePath.value.trim(),
      patchDir: patchDir.value.trim(),
    });
    applySettingsResponse(data);
    launchNote.value = data.message || '路径设置已保存。';
    toast('路径设置已保存');
  } catch (error) {
    toast(errorMessage(error), 'error');
  }
}

function handleReset() {
  gamePath.value = '';
  patchDir.value = '';
  launchNote.value = '已清空输入；点击「保存路径」后生效。补丁目录留空时使用仓库内默认目录。';
}

async function handleLaunch() {
  if (!gamePath.value.trim()) {
    toast('请先填写游戏安装目录', 'warning');
    return;
  }
  launching.value = true;
  launchNote.value = '正在停止旧游戏进程、注入补丁并启动游戏，请稍候…';
  try {
    const data = await apiPost<LaunchGameResponse>('/api/gm/game/launch', {
      gamePath: gamePath.value.trim(),
      patchDir: patchDir.value.trim(),
    });
    applySettingsResponse(data);
    launchNote.value = `${data.message} PID ${data.pid}，补丁文件 ${data.appliedFiles} 个${data.sdkSwitch?.message ? `；${data.sdkSwitch.message}` : ''}`;
    toast('离线游戏启动中，请稍候…');
    timers.push(window.setTimeout(() => void loadGameSettings(true), 1500));
    timers.push(window.setTimeout(() => void loadGameSettings(true), 6000));
    void loadGameSettings(true);
  } catch (error) {
    launchNote.value = `启动失败：${errorMessage(error)}`;
    toast(`启动失败：${errorMessage(error)}`, 'error');
  } finally {
    launching.value = false;
  }
}

async function handleLaunchOfficial() {
  if (!gamePath.value.trim()) {
    toast('请先填写游戏安装目录', 'warning');
    return;
  }
  launchingOfficial.value = true;
  launchNote.value = '正在停止旧游戏进程、还原客户端补丁、切换官方 SDK 缓存并启动官方客户端…';
  try {
    const data = await apiPost<LaunchOfficialGameResponse>('/api/gm/game/launch-official', {
      gamePath: gamePath.value.trim(),
      patchDir: patchDir.value.trim(),
    });
    applySettingsResponse(data);
    launchNote.value = `${data.message} PID ${data.pid}${data.sdkSwitch?.message ? `；${data.sdkSwitch.message}` : ''}`;
    toast('官方客户端启动中，请稍候…');
    timers.push(window.setTimeout(() => void loadGameSettings(true), 1500));
    timers.push(window.setTimeout(() => void loadGameSettings(true), 6000));
    void loadGameSettings(true);
  } catch (error) {
    launchNote.value = `启动官方失败：${errorMessage(error)}`;
    toast(`启动官方失败：${errorMessage(error)}`, 'error');
  } finally {
    launchingOfficial.value = false;
  }
}

async function handleStopGame() {
  stoppingGame.value = true;
  try {
    const data = await apiPost<StopGameResponse>('/api/gm/game/stop', {});
    applySettingsResponse(data);
    launchNote.value = data.message;
    toast(data.message);
  } catch (error) {
    toast(`停止游戏失败：${errorMessage(error)}`, 'error');
  } finally {
    stoppingGame.value = false;
  }
}

async function handleApplyPatch() {
  applyingPatch.value = true;
  try {
    const data = await apiPost<SettingsResponse>('/api/gm/game/patch', {});
    applySettingsResponse(data);
    launchNote.value = data.message || '补丁已注入。';
    toast(data.message || '补丁已注入');
  } catch (error) {
    toast(`注入补丁失败：${errorMessage(error)}`, 'error');
  } finally {
    applyingPatch.value = false;
  }
}

async function handleRestorePatch() {
  const ok = await confirmDanger(
    '还原补丁',
    '会按 .ascnet-launcher/state.json 删除注入的 version.dll、lucia.dll、libraries.txt，并从备份恢复原始 PGRBase.dll；不会删除存档。确认继续吗？',
    '还原补丁',
  );
  if (!ok) return;
  restoringPatch.value = true;
  try {
    const data = await apiPost<SettingsResponse>('/api/gm/game/restore', {});
    applySettingsResponse(data);
    launchNote.value = data.message || '补丁已还原。';
    toast(data.message || '补丁已还原');
  } catch (error) {
    toast(`还原补丁失败：${errorMessage(error)}`, 'error');
  } finally {
    restoringPatch.value = false;
  }
}

async function handleStopServer() {
  const ok = await confirmDanger(
    '停止服务端',
    '停止服务端会结束当前 AscNet 进程并断开所有游戏连接，需要在终端重新运行服务端才能继续使用。确认停止吗？',
    '停止服务端',
  );
  if (!ok) return;
  stoppingServer.value = true;
  try {
    const data = await apiPost<{ ok: boolean; message: string; serverPid: number }>('/api/gm/server/stop', {});
    const message = data.message || '服务端正在停止…';
    launchNote.value = `${message}（PID ${data.serverPid}）`;
    toast(message);
    serverStopped.value = true;
    if (pollTimer !== null) {
      window.clearInterval(pollTimer);
      pollTimer = null;
    }
  } catch (error) {
    toast(`停止服务端失败：${errorMessage(error)}`, 'error');
    stoppingServer.value = false;
  }
}

onMounted(() => {
  void loadGameSettings(true);
  pollTimer = window.setInterval(() => {
    if (!document.hidden && !serverStopped.value && !launching.value) void loadGameSettings(true);
  }, 5000);
});

onBeforeUnmount(() => {
  if (pollTimer !== null) window.clearInterval(pollTimer);
  timers.forEach((id) => window.clearTimeout(id));
});
</script>

<template>
  <SectionCard id="sec-server" title="服务与游戏启动" :icon="Monitor" subtitle="设置游戏安装目录，在网页中启动/停止游戏、注入或还原补丁">
    <template #action>
      <el-button size="small" :icon="Refresh" @click="refresh">刷新</el-button>
    </template>

    <el-form label-position="top" class="gm-form-grid" @submit.prevent>
      <el-form-item label="游戏安装目录" class="gm-col-12 gm-col-sm-6">
        <el-input
          v-model="gamePath"
          placeholder="例如 F:\GameLibrary\Punishing Gray Raven\Punishing Gray Raven"
          @focus="gamePathFocused = true"
          @blur="gamePathFocused = false"
        />
      </el-form-item>
      <el-form-item label="补丁目录（可留空）" class="gm-col-12 gm-col-sm-6">
        <el-input
          v-model="patchDir"
          placeholder="留空使用仓库 .runtime\patch-build\patch"
          @focus="patchDirFocused = true"
          @blur="patchDirFocused = false"
        />
      </el-form-item>
    </el-form>

    <div class="gm-action-row gm-action-row--between">
      <div class="gm-action-group">
        <el-button plain :icon="Check" @click="handleSave">保存路径</el-button>
        <el-button plain :icon="RefreshLeft" @click="handleReset">清空输入</el-button>
      </div>
      <div class="gm-action-group">
        <el-button type="primary" :icon="VideoPlay" :loading="launching" :disabled="serverStopped" @click="handleLaunch">
          启动离线
        </el-button>
        <el-button
          type="warning"
          plain
          :icon="VideoPlay"
          :loading="launchingOfficial"
          :disabled="serverStopped"
          @click="handleLaunchOfficial"
        >
          启动官方
        </el-button>
        <el-button
          type="danger"
          plain
          :icon="VideoPause"
          :loading="stoppingGame"
          :disabled="serverStopped"
          @click="handleStopGame"
        >
          停止游戏
        </el-button>
        <el-button
          type="success"
          plain
          :loading="applyingPatch"
          :disabled="serverStopped"
          @click="handleApplyPatch"
        >
          注入补丁
        </el-button>
        <el-button
          type="warning"
          plain
          :loading="restoringPatch"
          :disabled="serverStopped || settings?.state === 'clean'"
          @click="handleRestorePatch"
        >
          还原补丁
        </el-button>
        <el-button
          type="danger"
          plain
          :icon="SwitchButton"
          :loading="stoppingServer"
          :disabled="serverStopped"
          @click="handleStopServer"
        >
          {{ serverStopped ? '服务端已停止' : '停止服务端' }}
        </el-button>
      </div>
    </div>

    <div class="gm-status-box gm-mt-16">
      <div class="gm-status-box-row">
        <span class="gm-overline-text">服务状态</span>
        <span class="gm-muted">服务端 PID <span class="gm-code">{{ settings?.serverPid ?? '-' }}</span></span>
        <a v-if="settings?.gmUrl" :href="settings.gmUrl" target="_blank" rel="noopener" class="gm-link">{{ settings.gmUrl }}</a>
        <el-tag size="small" :type="settings?.serverListening ? 'success' : 'danger'">
          TCP {{ settings?.serverListening ? '监听中' : '未监听' }}
        </el-tag>
        <el-tag size="small" :type="settings?.gamePathValid ? 'success' : 'danger'">
          游戏路径{{ settings?.gamePathValid ? '有效' : '无效' }}
        </el-tag>
        <el-tag size="small" :type="settings?.patchDirExists ? 'success' : 'danger'">
          补丁目录{{ settings?.patchDirExists ? '存在' : '缺失' }}
        </el-tag>
        <el-tag size="small" :type="settings?.sourceReady ? 'success' : 'danger'">
          补丁文件{{ settings?.sourceReady ? '完整' : '不完整' }}
        </el-tag>
        <el-tag size="small" :type="patchStateInfo.type">{{ patchStateInfo.label }}</el-tag>
        <el-tag v-if="running.length" size="small" type="success">
          游戏运行中：{{ running.map((p) => `${p.name} #${p.pid}`).join(', ') }}
        </el-tag>
        <el-tag v-else size="small" type="info">游戏未运行</el-tag>
      </div>
      <div v-if="settings" class="gm-status-box-row">
        <span class="gm-overline-text">补丁目录</span>
        <span class="gm-code gm-code-sm">{{ settings.resolvedPatchDir }}</span>
        <el-tag v-if="!settings.sourceReady && settings.missingSourceFiles.length" size="small" type="danger">
          缺少：{{ settings.missingSourceFiles.join(', ') }}
        </el-tag>
        <el-tag size="small" effect="plain">{{ settings.cnLayout ? 'CN 布局（保留官方 SDK）' : '全局布局' }}</el-tag>
      </div>
      <div v-if="settings?.files?.length" class="gm-status-box-row">
        <span class="gm-overline-text">客户端文件</span>
        <el-tag
          v-for="file in settings.files"
          :key="file.name"
          size="small"
          :type="fileStatusType(file.status)"
          effect="plain"
        >
          {{ file.name }}：{{ fileStatusLabel(file.status) }}
        </el-tag>
      </div>
      <div v-if="sdk" class="gm-status-box-row">
        <span class="gm-overline-text">SDK 账号缓存</span>
        <el-tag size="small" :type="sdk.available ? 'success' : 'danger'">
          {{ sdk.available ? '已找到' : '未找到' }}
        </el-tag>
        <el-tag size="small" effect="plain">当前模式：{{ modeLabel(sdk.activeProfile) }}</el-tag>
        <el-tag
          v-if="sdk.current.lastLoginCuid"
          size="small"
          :type="sdk.current.lastLoginKind === 'official' ? 'warning' : 'success'"
        >
          当前缓存最后登录：{{ sdk.current.lastLoginName || sdk.current.lastLoginCuid }}（{{ accountKindLabel(sdk.current.lastLoginKind) }}）
        </el-tag>
        <el-tag size="small" :type="sdk.profiles.official.exists ? 'success' : 'info'" effect="plain">
          官方快照：{{ sdk.profiles.official.exists ? `${sdk.profiles.official.lastLoginName || sdk.profiles.official.lastLoginCuid} · ${fmtTime(sdk.profiles.official.savedAt)}` : '未保存' }}
        </el-tag>
        <el-tag size="small" :type="sdk.profiles.offline.exists ? 'success' : 'info'" effect="plain">
          离线快照：{{ sdk.profiles.offline.exists ? `${sdk.profiles.offline.lastLoginName || sdk.profiles.offline.lastLoginCuid} · ${fmtTime(sdk.profiles.offline.savedAt)}` : '未保存' }}
        </el-tag>
      </div>
      <div v-if="sdk?.available" class="gm-status-box-row">
        <span class="gm-overline-text">SDK 目录</span>
        <span class="gm-code gm-code-sm">{{ sdk.dataDir }}</span>
        <span class="gm-caption">快照目录：{{ sdk.profileDir }}</span>
      </div>
      <el-alert
        class="gm-mt-12"
        type="info"
        :closable="false"
        show-icon
        :title="launchNote"
        description="启动离线：停旧游戏 → 注入补丁 → 切换离线 SDK 快照 → 带 ASCNET_PATCH_ORIGIN 启动；启动官方：停旧游戏 → 还原补丁 → 切换官方 SDK 快照 → 启动原版客户端。切换时自动保存当前 SDK 缓存快照，两边登录态相互隔离。"
      />
    </div>

    <div class="gm-subheading-block gm-mt-20">
      <h3 class="gm-subheading">在线会话</h3>
      <p class="gm-caption">点击玩家切换当前操作目标；踢下线会发送强制登出并断开 TCP</p>
    </div>
    <DataTable
      :rows="sessionRows"
      :columns="sessionColumns"
      :page-size="8"
      :min-width="760"
      empty-text="暂无在线会话"
      aria-label="在线会话列表"
    >
      <template #uid="{ row }">
        <el-button link type="primary" @click="selectPlayer(row.uid)">#{{ row.uid }}</el-button>
      </template>
      <template #actions="{ row }">
        <div class="gm-row-actions">
          <el-button size="small" @click="selectPlayer(row.uid)">选择</el-button>
          <el-button size="small" type="danger" plain @click="kickPlayer(row.uid)">踢下线</el-button>
        </div>
      </template>
    </DataTable>

    <div class="gm-stat-grid gm-mt-20" v-if="stats && server">
      <div class="gm-stat-card">
        <div class="gm-stat-label">在线玩家</div>
        <div class="gm-stat-value">{{ stats.online }}</div>
        <div class="gm-stat-label">当前已认证会话</div>
      </div>
      <div class="gm-stat-card">
        <div class="gm-stat-label">注册账号</div>
        <div class="gm-stat-value">{{ stats.accounts }}</div>
        <div class="gm-stat-label">玩家存档 {{ stats.players }}</div>
      </div>
      <div class="gm-stat-card">
        <div class="gm-stat-label">角色存档</div>
        <div class="gm-stat-value">{{ stats.characters }}</div>
        <div class="gm-stat-label">角色模板 {{ stats.characterTemplates }} · 装备模板 {{ stats.equipTemplates }}</div>
      </div>
      <div class="gm-stat-card">
        <div class="gm-stat-label">服务状态</div>
        <div class="gm-stat-value">{{ server.gameListening ? '运行中' : '未监听' }}</div>
        <div class="gm-stat-label">游戏端口 {{ server.gamePort }} · SDK 8080</div>
      </div>
    </div>

    <div class="gm-two-col gm-mt-16">
      <PanelCard title="服务信息" subtitle="来自服务端配置与程序集">
        <dl class="gm-kv-grid" v-if="server">
          <dt>服务版本</dt><dd class="gm-code">{{ server.version }}</dd>
          <dt>游戏 TCP</dt><dd class="gm-code">{{ server.gameHost }}:{{ server.gamePort }}</dd>
          <dt>MongoDB</dt><dd class="gm-code">{{ server.databaseHost }}:{{ server.databasePort }} / {{ server.databaseName }}</dd>
          <dt>维护模式</dt>
          <dd>
            <el-tag :type="server.maintenance ? 'warning' : 'success'" size="small">
              {{ server.maintenance ? (server.maintenanceMessage || '维护中') : '关闭' }}
            </el-tag>
          </dd>
          <dt>道具表</dt><dd>{{ stats?.items }} 条（含中文名映射）</dd>
        </dl>
      </PanelCard>
      <PanelCard title="快捷入口" subtitle="常用管理页面">
        <div class="gm-quick-grid">
          <el-button class="gm-quick-action" @click="jumpToSection('sec-players')">玩家列表</el-button>
          <el-button class="gm-quick-action" @click="jumpToSection('sec-progress')">进度与功能解锁</el-button>
          <el-button class="gm-quick-action" @click="jumpToSection('sec-cosmetics')">涂装 / 场景 / 外观</el-button>
          <el-button class="gm-quick-action" @click="jumpToSection('sec-mail')">发送 GM 邮件</el-button>
          <el-button class="gm-quick-action" @click="jumpToSection('sec-console')">GM 命令终端</el-button>
          <el-button class="gm-quick-action" @click="jumpToSection('sec-ops')">运维与备份</el-button>
        </div>
        <el-alert
          class="gm-mt-16"
          type="info"
          :closable="false"
          show-icon
          title="页面地址：http://127.0.0.1:8080/gm"
          description="默认仅允许本机访问；配置 ASCNET_ADMIN_API_KEY 或公开托管后需要在「设置」中填写管理员密钥。"
        />
      </PanelCard>
    </div>
  </SectionCard>
</template>
