<script setup lang="ts">
import { computed, ref } from 'vue';
import { Box, Plus, Search } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import ItemPickerDialog from '../components/ItemPickerDialog.vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, editItem, quickItem, runAction, searchCatalog, toast } from '../store';
import { tableRows } from '../utils';
import type { DataTableColumn, ItemCatalogItem } from '../types';

const itemId = ref<number | null>(null);
const itemName = ref('');
const itemEnName = ref('');
const itemSearchText = ref('');
const count = ref(100);
const mode = ref<'add' | 'remove' | 'set'>('add');
const pickerOpen = ref(false);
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

function pickFromCatalog(item: ItemCatalogItem, selected: boolean) {
  itemId.value = item.id;
  itemName.value = item.name;
  itemEnName.value = item.enName;
  itemSearchText.value = item.name;
}

function onPickerSelect(item: ItemCatalogItem) {
  pickFromCatalog(item, false);
}

function syncItemSearchText(name: string) {
  itemSearchText.value = name;
}

async function fetchItemSuggestions(queryString: string, cb: (items: Array<{ value: string; item: ItemCatalogItem }>) => void) {
  const items = await searchCatalog(queryString.trim());
  cb(items.slice(0, 30).map((item) => ({ value: item.name, item })));
}

function onSuggestionSelect(suggestion: Record<string, any>) {
  const item = suggestion.item as ItemCatalogItem | undefined;
  if (!item) return;
  itemId.value = item.id;
  itemName.value = item.name;
  itemEnName.value = item.enName;
  itemSearchText.value = item.name;
}

function selectRow(row: Record<string, any>) {
  itemId.value = Number(row.id);
  itemName.value = String(row.name);
  itemEnName.value = String(row.enName || '');
  itemSearchText.value = itemName.value;
  count.value = 100;
}

async function apply() {
  if (!itemId.value || !Number.isFinite(count.value) || count.value < 0) {
    toast('请输入有效的道具 ID 和数量', 'warning');
    return;
  }
  await editItem(itemId.value, count.value, mode.value);
}

async function addQuick(item: Record<string, any>, value: number, action: 'add' | 'remove') {
  await quickItem(Number(item.id), action, value);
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
          <h4>搜索与编辑</h4>
          <p>输入道具 ID 或点击搜索，从 3000+ 道具表（中文名）中选择后，按增加 / 减少 / 设为修改。</p>
          <el-button :icon="Search" @click="pickerOpen = true">打开道具搜索</el-button>
        </div>
        <div class="gm-action-card">
          <h4>当前背包</h4>
          <p>当前显示 {{ rows.length }} / {{ detail.inventory.length }} 个道具；数量会按道具表上限自动裁剪。</p>
          <el-input v-model="filter" placeholder="筛选道具 ID / 中文名 / 英文名" clearable />
        </div>
      </div>

      <div class="gm-form-grid gm-mt-20">
        <el-form-item label="道具 ID" class="gm-col-12 gm-col-sm-3">
          <el-input :model-value="itemId ?? ''" placeholder="例如 2" @update:model-value="itemId = Number($event) || null">
            <template #append>
              <el-button :icon="Search" @click="pickerOpen = true">搜索</el-button>
            </template>
          </el-input>
        </el-form-item>
        <el-form-item label="道具名称（可中文搜索）" class="gm-col-12 gm-col-sm-3">
          <el-autocomplete
            v-model="itemSearchText"
            class="gm-full-width"
            :fetch-suggestions="fetchItemSuggestions"
            :trigger-on-focus="true"
            clearable
            placeholder="输入中文名 / 英文名 / ID 搜索，例如：黑卡"
            @select="onSuggestionSelect"
          >
            <template #default="{ item }">
              <div class="gm-suggestion">
                <span class="gm-suggestion-name">{{ item.item.name }}</span>
                <span class="gm-suggestion-meta">ID {{ item.item.id }} · {{ item.item.enName }}</span>
              </div>
            </template>
          </el-autocomplete>
        </el-form-item>
        <el-form-item label="数量" class="gm-col-12 gm-col-sm-2">
          <el-input-number v-model="count" :min="0" :step="10" controls-position="right" class="gm-full-width" />
        </el-form-item>
        <el-form-item label="操作" class="gm-col-12 gm-col-sm-2">
          <el-select v-model="mode" class="gm-full-width">
            <el-option label="增加" value="add" />
            <el-option label="减少" value="remove" />
            <el-option label="设为" value="set" />
          </el-select>
        </el-form-item>
        <el-form-item label=" " class="gm-col-12 gm-col-sm-2">
          <el-button type="primary" @click="apply">应用修改</el-button>
        </el-form-item>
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
            <el-button size="small" @click="selectRow(row)">选中</el-button>
            <el-button size="small" type="success" plain @click="addQuick(row, 100, 'add')">+100</el-button>
            <el-button size="small" type="danger" plain @click="addQuick(row, 100, 'remove')">-100</el-button>
          </div>
        </template>
      </DataTable>
    </template>

    <ItemPickerDialog v-model="pickerOpen" title="选择道具（中文名）" @select="onPickerSelect" />
  </SectionCard>
</template>
