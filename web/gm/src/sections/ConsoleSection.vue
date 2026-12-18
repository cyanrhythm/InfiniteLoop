<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { Operation } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, commands, loadCommands, runConsoleCommand, selectedUid, toast } from '../store';
import { tableRows } from '../utils';
import type { DataTableColumn } from '../types';

const line = ref('/help');
const filter = ref('');
const output = ref('');
const running = ref(false);

const rows = computed(() => {
  const q = filter.value.trim().toLowerCase();
  return tableRows(commands.value.filter((cmd) => !q || cmd.name.toLowerCase().includes(q) || (cmd.help || '').toLowerCase().includes(q)));
});
const columns: DataTableColumn[] = [
  { field: 'name', label: '命令', width: 150, slot: 'name' },
  { field: 'help', label: '说明', minWidth: 420 },
  { field: 'actions', label: '操作', width: 100, sortable: false, slot: 'actions' },
];

async function execute(value?: string) {
  const input = (value ?? line.value).trim();
  if (!input) {
    toast('请输入命令', 'warning');
    return;
  }
  if (!selectedUid.value) {
    toast('请先在顶部选择玩家', 'warning');
    return;
  }
  line.value = input;
  running.value = true;
  try {
    output.value = await runConsoleCommand(input);
  } finally {
    running.value = false;
  }
}

function fill(name: string) {
  line.value = `/${name}`;
}

onMounted(() => {
  if (!commands.value.length) void loadCommands(true);
});
</script>

<template>
  <SectionCard id="sec-console" title="GM 命令终端" :icon="Operation" subtitle="对当前选中玩家执行任意已注册 GM 命令；离线玩家会自动加载存档执行并保存">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-inline-row">
        <el-input
          v-model="line"
          class="gm-inline-grow gm-code"
          placeholder="/help 或 /item add 2 100"
          @keyup.enter="execute()"
        />
        <el-button type="primary" :loading="running" @click="execute()">执行</el-button>
        <el-button @click="execute('/help')">/help</el-button>
      </div>
      <div class="gm-caption gm-mt-8">
        当前目标：{{ detail.player.name }}（UID {{ detail.player.uid }}）
      </div>
      <pre v-if="output" class="gm-log-pre gm-mt-12">{{ output }}</pre>
    </template>

    <div class="gm-mt-20">
      <div class="gm-action-row gm-action-row--between">
        <div>
          <h3 class="gm-subheading">可用命令（{{ commands.length }}）</h3>
          <p class="gm-caption">点击「输入」把命令填入终端；命令列表来自 /api/AscNet/commands。</p>
        </div>
        <el-input v-model="filter" placeholder="筛选命令 / 说明" clearable style="max-width: 240px" />
      </div>
      <DataTable
        :rows="rows"
        :columns="columns"
        :page-size="10"
        :min-width="680"
        empty-text="没有匹配的命令"
        aria-label="GM 命令列表"
      >
        <template #name="{ row }"><span class="gm-code">/{{ row.name }}</span></template>
        <template #actions="{ row }">
          <el-button size="small" @click="fill(row.name)">输入</el-button>
        </template>
      </DataTable>
    </div>
  </SectionCard>
</template>
