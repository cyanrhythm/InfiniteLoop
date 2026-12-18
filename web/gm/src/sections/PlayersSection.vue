<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue';
import { Refresh, Search, User } from '@element-plus/icons-vue';
import DataTable from '../components/DataTable.vue';
import PanelCard from '../components/PanelCard.vue';
import SectionCard from '../components/SectionCard.vue';
import {
  detail,
  loadPlayers,
  playerQuery,
  players,
  selectPlayer,
  selectedUid,
  jumpToSection,
} from '../store';
import { fmtTime, tableRows } from '../utils';
import type { DataTableColumn } from '../types';

const query = ref(playerQuery.value);
let timer: number | null = null;
const rows = computed(() => tableRows(players.value));
const columns: DataTableColumn[] = [
  { field: 'uid', label: 'UID', width: 90, slot: 'uid' },
  { field: 'username', label: '账号', minWidth: 140 },
  { field: 'name', label: '玩家名', minWidth: 140 },
  { field: 'level', label: '等级', width: 90 },
  { field: 'online', label: '状态', width: 100, slot: 'online' },
  { field: 'lastLogin', label: '最近登录', minWidth: 170, slot: 'lastLogin' },
  { field: 'actions', label: '操作', width: 120, sortable: false, slot: 'actions' },
];

function scheduleSearch() {
  if (timer !== null) window.clearTimeout(timer);
  timer = window.setTimeout(() => {
    playerQuery.value = query.value;
    void loadPlayers(playerQuery.value);
  }, 280);
}

async function searchNow() {
  if (timer !== null) window.clearTimeout(timer);
  playerQuery.value = query.value;
  await loadPlayers(playerQuery.value);
}

async function refresh() {
  query.value = playerQuery.value;
  await loadPlayers(playerQuery.value);
}

function choose(uid: number) {
  void selectPlayer(uid);
}

onBeforeUnmount(() => {
  if (timer !== null) window.clearTimeout(timer);
});
</script>

<template>
  <SectionCard id="sec-players" title="玩家列表" :icon="User" subtitle="账号与角色存档列表，支持按 UID / 用户名搜索">
    <template #action>
      <el-button size="small" :icon="Refresh" @click="refresh">刷新</el-button>
    </template>

    <div class="gm-action-row gm-action-row--between gm-mb-12">
      <el-input
        v-model="query"
        class="gm-inline-grow"
        placeholder="搜索 UID / 用户名"
        clearable
        :prefix-icon="Search"
        @input="scheduleSearch"
        @keyup.enter="searchNow"
        @clear="searchNow"
      />
      <el-button type="primary" @click="searchNow">搜索</el-button>
    </div>

    <DataTable
      :rows="rows"
      :columns="columns"
      :page-size="12"
      :min-width="840"
      empty-text="没有匹配的账号"
      aria-label="玩家列表"
    >
      <template #uid="{ row }">
        <span class="gm-code">{{ row.uid }}</span>
      </template>
      <template #online="{ row }">
        <el-tag :type="row.online ? 'success' : 'info'" size="small">{{ row.online ? '在线' : '离线' }}</el-tag>
      </template>
      <template #lastLogin="{ row }">
        <span class="gm-caption">{{ fmtTime(row.lastLogin) }}</span>
      </template>
      <template #actions="{ row }">
        <el-button
          size="small"
          :type="row.uid === selectedUid ? 'primary' : 'default'"
          :plain="row.uid !== selectedUid"
          @click="choose(row.uid)"
        >
          {{ row.uid === selectedUid ? '当前玩家' : '选择' }}
        </el-button>
      </template>
    </DataTable>

    <div v-if="detail?.player" class="gm-mt-20">
      <PanelCard title="当前玩家概览" :subtitle="`UID ${detail.player.uid} · 账号 ${detail.account.username}`">
        <template #action>
          <el-button size="small" @click="jumpToSection('sec-characters')">查看角色</el-button>
        </template>
        <div class="gm-role-head">
          <div class="gm-role-main">
            <div class="gm-role-name">{{ detail.player.name }}</div>
            <div class="gm-role-second">
              <el-tag size="small" :type="detail.online ? 'success' : 'info'">{{ detail.online ? '在线' : '离线' }}</el-tag>
              <el-tag size="small" effect="plain">等级 {{ detail.player.level }}</el-tag>
              <el-tag size="small" effect="plain">荣誉 {{ detail.player.honorLevel }}</el-tag>
              <el-tag size="small" effect="plain">引导 {{ detail.player.guides }}</el-tag>
              <el-tag size="small" effect="plain">主线 {{ detail.player.stagesPassed }}/{{ detail.player.stagesKnown }}</el-tag>
            </div>
          </div>
          <div class="gm-role-side">
            <dl class="gm-kv-grid">
              <dt>角色</dt><dd>{{ detail.characters.length }} / {{ detail.player.ownableCharacters }}</dd>
              <dt>装备</dt><dd>{{ detail.equips.length }}</dd>
              <dt>道具</dt><dd>{{ detail.inventory.length }}</dd>
              <dt>场景 / 界面涂装</dt><dd>{{ detail.player.backgrounds }} / {{ detail.player.mainUiSkins }}</dd>
              <dt>角色 / 武器涂装</dt><dd>{{ detail.player.fashions }} / {{ detail.player.weaponFashions }}</dd>
              <dt>邮件</dt><dd>{{ detail.player.mails }}</dd>
              <dt>创建时间</dt><dd>{{ fmtTime(detail.player.createTime) }}</dd>
              <dt>最近登录</dt><dd>{{ fmtTime(detail.player.lastLoginTime) }}</dd>
            </dl>
          </div>
        </div>
      </PanelCard>
    </div>
  </SectionCard>
</template>
