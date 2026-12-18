<script setup lang="ts">
import { computed } from 'vue';
import { Close, Opportunity } from '@element-plus/icons-vue';
import { NAV_GROUPS, NAV_ITEMS } from '../config';
import { activeSection, jumpToSection, overview, sessions } from '../store';

defineProps<{
  showClose?: boolean;
}>();

defineEmits<{
  close: [];
}>();

const navGroups = NAV_GROUPS.map((group) => ({
  group,
  items: NAV_ITEMS.filter((item) => item.group === group),
}));
const onlineText = computed(() => {
  if (!overview.value) return '连接中…';
  return overview.value.server.gameListening ? `服务在线 · ${sessions.value.length} 个会话` : '服务未监听';
});
</script>

<template>
  <div class="gm-nav-panel">
    <div class="gm-nav-brand">
      <span class="gm-brand-badge">
        <el-icon><Opportunity /></el-icon>
      </span>
      <div class="gm-brand-text">
        <strong>InfiniteLoop</strong>
        <span>GM 控制台</span>
      </div>
      <el-button
        v-if="showClose"
        text
        circle
        :icon="Close"
        aria-label="关闭导航"
        class="gm-nav-close"
        @click="$emit('close')"
      />
    </div>

    <el-scrollbar class="gm-nav-scroll">
      <el-menu :default-active="activeSection" class="gm-nav-menu" @select="jumpToSection">
        <el-menu-item-group v-for="entry in navGroups" :key="entry.group" :title="entry.group">
          <el-menu-item v-for="item in entry.items" :key="item.id" :index="item.id">
            <el-icon><component :is="item.icon" /></el-icon>
            <span>{{ item.label }}</span>
          </el-menu-item>
        </el-menu-item-group>
      </el-menu>
    </el-scrollbar>

    <div class="gm-nav-footer">
      <span class="gm-status-dot" :class="{ 'is-on': Boolean(overview?.server.gameListening) }" />
      <div class="gm-nav-footer-text">
        <strong>{{ onlineText }}</strong>
        <span>127.0.0.1:8080 · 本地控制台</span>
      </div>
    </div>
  </div>
</template>
