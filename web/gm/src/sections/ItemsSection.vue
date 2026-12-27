<script setup lang="ts">
import { computed, ref } from 'vue';
import { Box } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, jumpToSection, openItemGrant, quickItem, runAction } from '../store';
import { tableRows } from '../utils';
import type { DataTableColumn } from '../types';

const filter = ref('');

const rows = computed(() => {
  const q = filter.value.trim().toLowerCase();
  const list = detail.value?.inventory ?? [];
  return tableRows(
    list.filter((row) =>
      !q
      || String(row.id).includes(q)
      || row.name.toLowerCase().includes(q)
      || (row.enName || '').toLowerCase().includes(q),
    ),
  );
});

const columns: DataTableColumn[] = [
  { field: 'id', label: 'ID', width: 100, slot: 'id' },
  { field: 'name', label: '道具名称（中文）', minWidth: 170 },
  { field: 'enName', label: '英文名', minWidth: 140, slot: 'enName' },
  { field: 'count', label: '数量', width: 110, slot: 'count' },
  { field: 'maxCount', label: '上限', width: 110 },
  { field: 'quality', label: '品质', width: 80 },
  { field: 'actions', label: '操作', width: 220, sortable: false, slot: 'actions' },
];

async function addQuick(item: Record<string, any>, value: number, action: 'add' | 'remove') {
  await quickItem(Number(item.id), action, value);
}

function grantFromRow(row: Record<string, any>) {
  openItemGrant({ id: Number(row.id), name: String(row.name), enName: String(row.enName || '') });
}
</script>

<template>
  <SectionCard id="sec-items" title="货币与道具" :icon="Box" subtitle="道具名来自国服中文表，直接读写背包并推送客户端">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-action-grid">
        <div class="gm-action-card">
          <h4>全部道具拉满</h4>
          <p>调用 /item add all max，把全部道具与货币补到表内上限（含武器涂装解锁），可能耗时较久。</p>
          <el-button type="success" plain @click="runAction('items-max', '全部道具拉满')">全部道具拉满</el-button>
        </div>
        <div class="gm-action-card">
          <h4>道具检索发放</h4>
          <p>在专门的「道具检索发放」页面搜索 ID / 中文名 / 英文名，并直接增加、减少或设置数量。</p>
          <el-button @click="jumpToSection('sec-item-grant')">打开检索发放</el-button>
        </div>
        <div class="gm-action-card">
          <h4>当前背包</h4>
          <p>当前显示 {{ rows.length }} / {{ detail.inventory.length }} 个道具；数量会按道具表上限自动裁剪。</p>
          <el-input v-model="filter" placeholder="筛选道具 ID / 中文名 / 英文名" clearable />
        </div>
      </div>

      <DataTable
        :rows="rows"
        :columns="columns"
        :page-size="12"
        :min-width="900"
        empty-text="没有匹配的道具"
        aria-label="背包道具列表"
      >
        <template #id="{ row }"><span class="gm-code">{{ row.id }}</span></template>
        <template #enName="{ row }"><span class="gm-caption">{{ row.enName }}</span></template>
        <template #count="{ row }"><strong class="gm-tabular">{{ row.count }}</strong></template>
        <template #actions="{ row }">
          <div class="gm-row-actions">
            <el-button size="small" @click="grantFromRow(row)">发放</el-button>
            <el-button size="small" type="success" plain @click="addQuick(row, 100, 'add')">+100</el-button>
            <el-button size="small" type="danger" plain @click="addQuick(row, 100, 'remove')">-100</el-button>
          </div>
        </template>
      </DataTable>
    </template>

  </SectionCard>
</template>
