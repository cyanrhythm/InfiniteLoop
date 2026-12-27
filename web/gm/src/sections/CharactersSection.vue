<script setup lang="ts">
import { computed, ref } from 'vue';
import { UserFilled } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, runAction } from '../store';
import { tableRows } from '../utils';
import type { DataTableColumn } from '../types';

const filter = ref('');
const rows = computed(() => {
  const q = filter.value.trim().toLowerCase();
  const list = detail.value?.characters ?? [];
  return tableRows(list.filter((row) => !q || String(row.id).includes(q) || row.name.toLowerCase().includes(q)));
});
const columns: DataTableColumn[] = [
  { field: 'id', label: 'ID', width: 110, slot: 'id' },
  { field: 'name', label: '角色', minWidth: 150 },
  { field: 'level', label: '等级', width: 80 },
  { field: 'quality', label: '品质', width: 80 },
  { field: 'star', label: '星级', width: 80 },
  { field: 'grade', label: '品阶', width: 80 },
  { field: 'trust', label: '信任', width: 80 },
  { field: 'liberate', label: '解放', width: 80 },
  { field: 'skills', label: '技能', width: 90, formatter: (row) => `${row.skills}/${row.enhances}` },
  { field: 'equips', label: '装备', width: 80 },
];
</script>

<template>
  <SectionCard id="sec-characters" title="角色" :icon="UserFilled" subtitle="批量发放、拉满角色并查看已拥有角色">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-action-grid">
        <div class="gm-action-card">
          <h4>发放全部角色</h4>
          <p>调用 /character add all 发放全部可拥有角色。</p>
          <el-button type="success" plain @click="runAction('characters-all', '发放全部角色')">发放全部角色</el-button>
        </div>
        <div class="gm-action-card">
          <h4>角色全部拉满</h4>
          <p>等级、品阶、星级、突破、信任、解放、觉醒与技能升至表内上限。</p>
          <el-button type="success" plain @click="runAction('characters-max', '角色全部拉满')">角色全部拉满</el-button>
        </div>
        <div class="gm-action-card">
          <h4>拉满 + 推荐装备</h4>
          <p>在角色拉满的基础上按推荐配置穿戴武器与意识（不会自动升级装备）。</p>
          <el-button @click="runAction('characters-max-gear', '角色拉满并穿戴推荐装备')">拉满并穿推荐装备</el-button>
        </div>
        <div class="gm-action-card">
          <h4>专属辅助机</h4>
          <p>为所有拥有专属辅助机的角色发放对应辅助机，拉满等级、品阶、星级、超频与技能并装备给对应角色。</p>
          <el-button type="success" plain @click="runAction('exclusive-cubs', '专属辅助机全发放拉满')">发放并拉满专属辅助机</el-button>
        </div>
      </div>

      <div class="gm-action-row gm-action-row--between gm-mt-16">
        <div>
          <h3 class="gm-subheading">已拥有角色</h3>
          <span class="gm-caption">共 {{ detail.characters.length }} 个角色</span>
        </div>
        <el-input v-model="filter" class="gm-inline-grow" style="max-width: 260px" placeholder="筛选角色 ID / 名称" clearable />
      </div>
      <DataTable
        :rows="rows"
        :columns="columns"
        :page-size="12"
        :min-width="900"
        empty-text="没有角色"
        aria-label="角色列表"
      >
        <template #id="{ row }">
          <span class="gm-code">{{ row.id }}</span>
        </template>
      </DataTable>
    </template>
  </SectionCard>
</template>
