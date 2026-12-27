<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { Loading, Menu, Refresh, RefreshRight } from '@element-plus/icons-vue';
import { subscribeBusy } from './api';
import { sectionMeta } from './config';
import {
  activeSection,
  bootstrap,
  busy,
  detail,
  handlePlayerSelect,
  initialLoading,
  jumpToSection,
  loadCommands,
  mobileOpen,
  overview,
  players,
  refreshAll,
  refreshing,
  selectedPlayer,
  selectedUid,
  syncActiveSectionOnScroll,
} from './store';
import { useViewport } from './composables/useViewport';
import NavPanel from './components/NavPanel.vue';
import ServerSection from './sections/ServerSection.vue';
import PlayersSection from './sections/PlayersSection.vue';
import CharactersSection from './sections/CharactersSection.vue';
import EquipSection from './sections/EquipSection.vue';
import ItemsSection from './sections/ItemsSection.vue';
import ItemGrantSection from './sections/ItemGrantSection.vue';
import CosmeticsSection from './sections/CosmeticsSection.vue';
import MailSection from './sections/MailSection.vue';
import ProgressSection from './sections/ProgressSection.vue';
import ConsoleSection from './sections/ConsoleSection.vue';
import OpsSection from './sections/OpsSection.vue';
import SettingsSection from './sections/SettingsSection.vue';

const { isMobile, isCompact } = useViewport();
const hashHandled = ref(false);
let unsubscribeBusy: (() => void) | null = null;
let scrollQueued = false;

const currentMeta = computed(() => sectionMeta(activeSection.value));
const connectionText = computed(() => {
  if (!overview.value) return '连接中…';
  return overview.value.server.gameListening ? 'AscNet 在线' : 'AscNet 离线';
});
const playerPlaceholder = computed(() => (players.value.length ? '选择玩家（可搜索）' : '暂无玩家'));

function onScroll() {
  if (scrollQueued) return;
  scrollQueued = true;
  requestAnimationFrame(() => {
    scrollQueued = false;
    syncActiveSectionOnScroll();
  });
}

async function retryInitial() {
  initialLoading.value = true;
  try {
    await bootstrap();
  } finally {
    initialLoading.value = false;
  }
}

watch(
  initialLoading,
  (loading) => {
    if (loading || hashHandled.value) return;
    hashHandled.value = true;
    const id = location.hash.replace(/^#/, '');
    if (id && document.getElementById(id)) window.setTimeout(() => jumpToSection(id), 80);
  },
  { immediate: true },
);

onMounted(() => {
  document.title = `${sectionMeta(activeSection.value).label} · InfiniteLoop GM`;
  unsubscribeBusy = subscribeBusy((value) => {
    busy.value = value;
  });
  window.addEventListener('scroll', onScroll, { passive: true });
  void bootstrap();
  void loadCommands(true);
});

onBeforeUnmount(() => {
  unsubscribeBusy?.();
  window.removeEventListener('scroll', onScroll);
});
</script>

<template>
  <div class="gm-app">
    <div v-if="busy" class="gm-busy-bar" aria-hidden="true">
      <div class="gm-busy-indicator" />
    </div>

    <aside v-if="!isMobile" class="gm-sidebar">
      <NavPanel />
    </aside>

    <el-drawer
      v-if="isMobile"
      v-model="mobileOpen"
      direction="ltr"
      size="272px"
      :with-header="false"
      append-to-body
      body-class="gm-nav-drawer-body"
      modal-class="gm-nav-drawer-overlay"
      class="gm-nav-drawer"
    >
      <NavPanel show-close @close="mobileOpen = false" />
    </el-drawer>

    <div class="gm-main-wrap">
      <header id="gm-appbar" class="gm-appbar">
        <template v-if="isMobile">
          <div class="gm-appbar-mobile-top">
            <el-button text circle :icon="Menu" aria-label="打开导航" class="gm-mobile-menu-btn" @click="mobileOpen = true" />
            <div class="gm-appbar-title">
              <el-breadcrumb separator="/">
                <el-breadcrumb-item>GM 控制台</el-breadcrumb-item>
                <el-breadcrumb-item>{{ currentMeta.label }}</el-breadcrumb-item>
              </el-breadcrumb>
            </div>
            <el-button text circle :icon="RefreshRight" :loading="refreshing" aria-label="刷新全部" @click="refreshAll" />
          </div>
          <div class="gm-appbar-mobile-controls">
            <el-select
              :model-value="selectedUid ?? undefined"
              class="gm-role-select gm-role-select--mobile"
              :placeholder="playerPlaceholder"
              :disabled="!players.length"
              filterable
              clearable
              aria-label="当前玩家"
              @change="handlePlayerSelect"
            >
              <el-option
                v-for="player in players"
                :key="player.uid"
                :label="`#${player.uid} ${player.username} · ${player.name || '未创建'} · Lv.${player.level || 0}`"
                :value="player.uid"
              />
            </el-select>
            <el-tag type="info" class="gm-connection-tag">
              <span class="gm-status-dot" :class="{ 'is-on': Boolean(overview?.server.gameListening) }" />
              {{ connectionText }}
            </el-tag>
          </div>
        </template>

        <div v-else class="gm-appbar-inner">
          <div class="gm-appbar-title">
            <el-breadcrumb separator="/">
              <el-breadcrumb-item>InfiniteLoop</el-breadcrumb-item>
              <el-breadcrumb-item>GM 控制台</el-breadcrumb-item>
              <el-breadcrumb-item>{{ currentMeta.label }}</el-breadcrumb-item>
            </el-breadcrumb>
          </div>
          <div class="gm-appbar-actions">
            <el-tag type="info" class="gm-connection-tag">
              <span class="gm-status-dot" :class="{ 'is-on': Boolean(overview?.server.gameListening) }" />
              {{ connectionText }}
            </el-tag>
            <el-select
              :model-value="selectedUid ?? undefined"
              class="gm-role-select"
              :placeholder="playerPlaceholder"
              :disabled="!players.length"
              filterable
              clearable
              aria-label="当前玩家"
              @change="handlePlayerSelect"
            >
              <el-option
                v-for="player in players"
                :key="player.uid"
                :label="`#${player.uid} ${player.username} · ${player.name || '未创建'} · Lv.${player.level || 0}${player.online ? ' · 在线' : ''}`"
                :value="player.uid"
              />
            </el-select>
            <el-button plain :icon="Refresh" :loading="refreshing" @click="refreshAll">刷新</el-button>
            <el-button type="primary" plain :icon="RefreshRight" :loading="refreshing" @click="refreshAll">
              刷新全部
            </el-button>
          </div>
        </div>
      </header>

      <main class="gm-content">
        <div v-if="initialLoading && !overview" class="gm-initial-loading">
          <el-icon class="is-loading" :size="34"><Loading /></el-icon>
          <p>正在连接 GM 服务…</p>
        </div>

        <el-card v-else-if="!overview" shadow="never" class="gm-panel-card gm-error-card">
          <el-result icon="error" title="无法加载服务数据" sub-title="请确认 AscNet 服务端仍在运行，或在「设置」中填写管理员密钥。">
            <template #extra>
              <el-button type="primary" @click="retryInitial">重试</el-button>
            </template>
          </el-result>
        </el-card>

        <template v-else>
          <div v-if="detail?.player" class="gm-wide-player-banner">
            <span class="gm-status-dot" :class="{ 'is-on': detail.online }" />
            <strong>{{ detail.player.name }}</strong>
            <el-tag size="small" effect="dark" type="info">UID {{ detail.player.uid }}</el-tag>
            <el-tag size="small" effect="dark" :type="detail.online ? 'success' : 'info'">
              {{ detail.online ? '在线' : '离线' }}
            </el-tag>
            <span class="gm-caption">等级 {{ detail.player.level }} · 角色 {{ detail.characters.length }}/{{ detail.player.ownableCharacters }} · 装备 {{ detail.equips.length }} · 道具 {{ detail.inventory.length }} · 场景 {{ detail.player.backgrounds }} · 界面涂装 {{ detail.player.mainUiSkins }}</span>
          </div>
          <ServerSection />
          <PlayersSection />
          <CharactersSection />
          <EquipSection />
          <ItemsSection />
          <ItemGrantSection />
          <CosmeticsSection />
          <MailSection />
          <ProgressSection />
          <ConsoleSection />
          <OpsSection />
          <SettingsSection />
          <footer class="gm-footer">
            <span>InfiniteLoop · GM Console</span>
            <span>本地管理控制台 · 所有写操作都会记录到 gm_audit</span>
          </footer>
        </template>
      </main>
    </div>
  </div>
</template>
