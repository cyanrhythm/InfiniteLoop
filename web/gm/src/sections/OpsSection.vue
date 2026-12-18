<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { Refresh, Tools } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import SectionCard from '../components/SectionCard.vue';
import {
  audit,
  backups,
  createBackup,
  detail,
  kickPlayer,
  logFile,
  logLines,
  logs,
  refreshBackups,
  refreshLogs,
  refreshOps,
  restoreBackup,
  selectedUid,
  sessions,
} from '../store';
import { fmtTime, tableRows } from '../utils';
import type { DataTableColumn } from '../types';

const note = ref('');

const sessionRows = computed(() => tableRows(sessions.value));
const sessionColumns: DataTableColumn[] = [
  { field: 'uid', label: 'UID', width: 90 },
  { field: 'name', label: '玩家', minWidth: 130 },
  { field: 'level', label: '等级', width: 80 },
  { field: 'endpoint', label: '连接地址', minWidth: 170 },
  { field: 'actions', label: '操作', width: 180, sortable: false, slot: 'actions' },
];
const backupRows = computed(() => tableRows(backups.value));
const backupColumns: DataTableColumn[] = [
  { field: 'time', label: '时间', minWidth: 170, slot: 'time' },
  { field: 'note', label: '备注', minWidth: 160, slot: 'note' },
  { field: 'id', label: '备份 ID', minWidth: 220, slot: 'id' },
  { field: 'actions', label: '操作', width: 100, sortable: false, slot: 'actions' },
];
const auditRows = computed(() => tableRows(audit.value));
const auditColumns: DataTableColumn[] = [
  { field: 'time', label: '时间', minWidth: 170, slot: 'time' },
  { field: 'action', label: '操作', width: 150, slot: 'action' },
  { field: 'uid', label: 'UID', width: 90 },
  { field: 'detail', label: '详情', minWidth: 360, slot: 'detail' },
];

async function loadAll(silent = false) {
  await refreshOps(silent);
}

async function create() {
  await createBackup(note.value.trim());
  note.value = '';
}

onMounted(() => {
  void refreshOps(true);
});
</script>

<template>
  <SectionCard id="sec-ops" title="运维与备份" :icon="Tools" subtitle="在线会话、日志查看、玩家存档备份恢复与审计日志">
    <template #action>
      <el-button size="small" :icon="Refresh" @click="loadAll()">全部刷新</el-button>
    </template>

    <div class="gm-action-row gm-action-row--between">
      <div>
        <h3 class="gm-subheading">在线会话</h3>
        <p class="gm-caption">当前服务器所有在线 TCP 会话。</p>
      </div>
      <el-button size="small" @click="loadAll(true)">刷新会话</el-button>
    </div>
    <DataTable
      :rows="sessionRows"
      :columns="sessionColumns"
      :page-size="8"
      :min-width="760"
      empty-text="暂无在线会话"
      aria-label="在线会话"
    >
      <template #actions="{ row }">
        <div class="gm-row-actions">
          <el-button size="small" type="danger" plain @click="kickPlayer(row.uid)">踢下线</el-button>
        </div>
      </template>
    </DataTable>

    <div class="gm-mt-20">
      <div class="gm-action-row gm-action-row--between">
        <div>
          <h3 class="gm-subheading">服务器日志</h3>
          <p class="gm-caption">读取 server 输出 / 错误 / mongod 日志尾部（最多 1000 行）。</p>
        </div>
        <div class="gm-inline-row">
          <el-select v-model="logFile" style="width: 140px">
            <el-option label="server 输出" value="server" />
            <el-option label="server 错误" value="server-err" />
            <el-option label="mongod" value="mongod" />
          </el-select>
          <el-input-number v-model="logLines" :min="10" :max="1000" :step="50" controls-position="right" style="width: 130px" />
          <el-button size="small" @click="refreshLogs()">读取</el-button>
        </div>
      </div>
      <pre class="gm-log-pre">{{ logs.join('\n') || '（无日志内容）' }}</pre>
    </div>

    <div class="gm-mt-20">
      <div class="gm-action-row gm-action-row--between">
        <div>
          <h3 class="gm-subheading">玩家存档备份{{ selectedUid ? ` · UID ${selectedUid}` : '' }}</h3>
          <p class="gm-caption">备份该玩家的账号 / 玩家 / 角色 / 背包 / 关卡文档到 gm_backups；恢复要求玩家离线。</p>
        </div>
        <el-button size="small" @click="refreshBackups()">刷新</el-button>
      </div>
      <div class="gm-inline-row gm-mt-8">
        <el-input v-model="note" class="gm-inline-grow" maxlength="120" placeholder="备份备注（可选）" />
        <el-button type="primary" :disabled="!detail?.player" @click="create">创建备份</el-button>
      </div>
      <DataTable
        :rows="backupRows"
        :columns="backupColumns"
        :page-size="6"
        :min-width="760"
        empty-text="暂无备份"
        aria-label="备份列表"
      >
        <template #time="{ row }">{{ fmtTime(row.time) }}</template>
        <template #note="{ row }">{{ row.note || '—' }}</template>
        <template #id="{ row }"><span class="gm-code">{{ row.id }}</span></template>
        <template #actions="{ row }">
          <el-button size="small" type="danger" plain @click="restoreBackup(row.id)">恢复</el-button>
        </template>
      </DataTable>
    </div>

    <div class="gm-mt-20">
      <div class="gm-action-row gm-action-row--between">
        <div>
          <h3 class="gm-subheading">审计日志</h3>
          <p class="gm-caption">最近 150 条 GM 写操作记录（MongoDB gm_audit）。</p>
        </div>
        <el-button size="small" @click="refreshOps(true)">刷新</el-button>
      </div>
      <DataTable
        :rows="auditRows"
        :columns="auditColumns"
        :page-size="10"
        :min-width="760"
        empty-text="暂无审计记录"
        aria-label="审计日志"
      >
        <template #time="{ row }">{{ fmtTime(row.time) }}</template>
        <template #action="{ row }"><el-tag size="small" effect="plain">{{ row.action }}</el-tag></template>
        <template #detail="{ row }">
          <span class="gm-code gm-code-sm">{{ String(row.detail || '').slice(0, 600) }}</span>
        </template>
      </DataTable>
    </div>
  </SectionCard>
</template>
