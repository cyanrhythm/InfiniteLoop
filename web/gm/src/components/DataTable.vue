<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import type { DataTableColumn } from '../types';

const props = withDefaults(
  defineProps<{
    rows: ReadonlyArray<Record<string, any>>;
    columns: DataTableColumn[];
    pageSize?: number;
    minWidth?: number;
    hideFooter?: boolean;
    loading?: boolean;
    autoRowHeight?: boolean;
    emptyText?: string;
    ariaLabel?: string;
    rowHeight?: number;
  }>(),
  {
    pageSize: 10,
    minWidth: 680,
    hideFooter: undefined,
    loading: false,
    autoRowHeight: false,
    emptyText: '暂无数据',
    ariaLabel: undefined,
    rowHeight: undefined,
  },
);

const currentPage = ref(1);
const currentPageSize = ref(props.pageSize);
const sortProp = ref<string | null>(null);
const sortOrder = ref<'ascending' | 'descending' | null>(null);

const sortedRows = computed(() => {
  const list = props.rows.map((row, index) => ({ row, index }));
  if (!sortProp.value || !sortOrder.value) return list.map((entry) => entry.row);
  const prop = sortProp.value;
  const direction = sortOrder.value === 'ascending' ? 1 : -1;
  list.sort((a, b) => {
    const va = a.row[prop];
    const vb = b.row[prop];
    if (va === null || va === undefined || va === '') {
      if (vb === null || vb === undefined || vb === '') return a.index - b.index;
      return 1;
    }
    if (vb === null || vb === undefined || vb === '') return -1;
    let result: number;
    if (typeof va === 'number' && typeof vb === 'number') {
      result = va - vb;
    } else if (typeof va === 'boolean' && typeof vb === 'boolean') {
      result = Number(va) - Number(vb);
    } else {
      result = String(va).localeCompare(String(vb), 'zh-CN', { numeric: true });
    }
    return result * direction || a.index - b.index;
  });
  return list.map((entry) => entry.row);
});

const total = computed(() => props.rows.length);
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / currentPageSize.value)));
const pagedRows = computed(() => {
  const start = (currentPage.value - 1) * currentPageSize.value;
  return sortedRows.value.slice(start, start + currentPageSize.value);
});
const pageSizeOptions = computed(() => Array.from(new Set([props.pageSize, 10, 25, 50])).sort((a, b) => a - b));
const footerHidden = computed(() => props.hideFooter ?? props.rows.length <= props.pageSize);
const footerVisible = computed(() => !footerHidden.value);

watch(
  () => props.pageSize,
  (value) => {
    currentPageSize.value = value;
    currentPage.value = 1;
  },
);

watch([total, currentPageSize], () => {
  if (currentPage.value > pageCount.value) currentPage.value = pageCount.value;
  if (currentPage.value < 1) currentPage.value = 1;
});

function handleSortChange(payload: { prop: string | null; order: string | null }) {
  sortProp.value = payload.order ? payload.prop : null;
  sortOrder.value = payload.order === 'ascending' || payload.order === 'descending' ? payload.order : null;
  currentPage.value = 1;
}

function formatValue(value: unknown): string {
  return value === null || value === undefined ? '' : String(value);
}

function renderCell(column: DataTableColumn, row: Record<string, any>): string {
  const value = row[column.field];
  return column.formatter ? column.formatter(row, value) : formatValue(value);
}
</script>

<template>
  <div class="gm-table-shell" role="region" :aria-label="ariaLabel">
    <div class="gm-table-scroll">
      <div class="gm-table-inner" :style="{ minWidth: `${minWidth}px` }">
        <el-table
          v-loading="loading"
          :data="pagedRows"
          :empty-text="emptyText"
          :row-height="rowHeight"
          :class="['gm-table', { 'is-auto-height': autoRowHeight }]"
          @sort-change="handleSortChange"
        >
          <el-table-column
            v-for="column in columns"
            :key="column.field"
            :prop="column.field"
            :label="column.label"
            :width="column.width"
            :min-width="column.minWidth ?? 90"
            :align="column.align ?? 'left'"
            :header-align="column.align ?? 'left'"
            :sortable="column.sortable === false ? false : 'custom'"
          >
            <template #default="scope">
              <slot
                v-if="column.slot"
                :name="column.slot"
                :row="scope.row"
                :value="scope.row[column.field]"
                :index="scope.$index"
              />
              <template v-else>{{ renderCell(column, scope.row) }}</template>
            </template>
          </el-table-column>
        </el-table>
      </div>
    </div>
    <div v-if="footerVisible" class="gm-table-footer">
      <el-pagination
        v-model:current-page="currentPage"
        v-model:page-size="currentPageSize"
        :page-sizes="pageSizeOptions"
        :total="total"
        layout="total, sizes, prev, pager, next"
        size="small"
        background
      />
    </div>
  </div>
</template>
