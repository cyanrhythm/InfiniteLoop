<script setup lang="ts">
import { computed, ref } from 'vue';
import { Suitcase } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, executeCommand, runAction } from '../store';
import { tableRows } from '../utils';
import type { DataTableColumn } from '../types';

const filter = ref('');
const type = ref<'all' | 'weapon' | 'memory'>('all');
const rows = computed(() => {
  const q = filter.value.trim().toLowerCase();
  let list = detail.value?.equips ?? [];
  if (type.value === 'weapon') list = list.filter((row) => row.site === 0);
  if (type.value === 'memory') list = list.filter((row) => row.site > 0);
  if (q) {
    list = list.filter((row) =>
      String(row.templateId).includes(q)
      || row.name.toLowerCase().includes(q)
      || String(row.characterId).includes(q)
      || String(row.id).includes(q),
    );
  }
  return tableRows(list);
});
const columns: DataTableColumn[] = [
  { field: 'id', label: '记录ID', width: 100, slot: 'id' },
  { field: 'templateId', label: '模板ID', width: 110, slot: 'templateId' },
  { field: 'name', label: '名称', minWidth: 170 },
  { field: 'site', label: '部位', width: 100, slot: 'site' },
  { field: 'star', label: '星级', width: 80 },
  { field: 'level', label: '等级', width: 80 },
  { field: 'breakthrough', label: '突破', width: 80 },
  { field: 'characterId', label: '穿戴角色', width: 110, formatter: (_row, value) => (value ? String(value) : '—') },
  { field: 'overrun', label: '超频', width: 80 },
  { field: 'resonance', label: '共鸣', width: 80 },
];
</script>

<template>
  <SectionCard id="sec-equips" title="武器与装备" :icon="Suitcase" subtitle="发放全部武器、按表上限升满并查看角色装备">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-action-grid">
        <div class="gm-action-card">
          <h4>发放全部武器</h4>
          <p>发放全部可拥有武器模板（Site = 0），不包含意识。</p>
          <el-button type="success" plain @click="runAction('weapons-all', '发放全部武器')">发放全部武器</el-button>
        </div>
        <div class="gm-action-card">
          <h4>武器全部升满</h4>
          <p>所有武器记录按表上限提升突破、等级与超频。</p>
          <el-button type="success" plain @click="runAction('weapons-max', '武器全部升满')">武器全部升满</el-button>
        </div>
        <div class="gm-action-card">
          <h4>升满已穿戴装备</h4>
          <p>调用 /equip max all，升满角色当前穿戴的武器与意识。</p>
          <el-button @click="executeCommand('equip', ['max', 'all'], '升满已穿戴装备')">升满已穿戴</el-button>
        </div>
        <div class="gm-action-card">
          <h4>武器共鸣</h4>
          <p>给全部可共鸣武器（6★）添加三个武器共鸣：死线计时、零落耀光、超算闪电。</p>
          <el-button type="success" plain @click="runAction('weapon-resonances', '全部武器添加三个共鸣')">
            全部武器添加三共鸣
          </el-button>
        </div>
      </div>

      <div class="gm-action-row gm-action-row--between gm-mt-16">
        <div>
          <h3 class="gm-subheading">武器与装备</h3>
          <span class="gm-caption">共 {{ detail.equips.length }} 件，当前筛选 {{ rows.length }} 件</span>
        </div>
        <div class="gm-inline-fields">
          <el-form-item>
            <el-select v-model="type" style="width: 130px">
              <el-option label="全部" value="all" />
              <el-option label="武器" value="weapon" />
              <el-option label="意识" value="memory" />
            </el-select>
          </el-form-item>
          <el-form-item>
            <el-input v-model="filter" placeholder="筛选模板 / 名称 / 角色 / 记录 ID" clearable style="width: 240px" />
          </el-form-item>
        </div>
      </div>
      <DataTable
        :rows="rows"
        :columns="columns"
        :page-size="15"
        :min-width="1060"
        empty-text="没有装备"
        aria-label="装备列表"
      >
        <template #id="{ row }"><span class="gm-code">{{ row.id }}</span></template>
        <template #templateId="{ row }"><span class="gm-code">{{ row.templateId }}</span></template>
        <template #site="{ row }">{{ row.site === 0 ? '武器' : `意识 ${row.site}` }}</template>
      </DataTable>
    </template>
  </SectionCard>
</template>
