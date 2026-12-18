<script setup lang="ts">
import type { Component } from 'vue';

defineProps<{
  title: string;
  icon?: Component;
  subtitle?: string;
  titleId?: string;
}>();
</script>

<template>
  <el-card shadow="never" class="gm-panel-card">
    <template #header>
      <div class="gm-card-header">
        <div class="gm-card-heading">
          <span v-if="icon" class="gm-icon-badge">
            <el-icon><component :is="icon" /></el-icon>
          </span>
          <h2 :id="titleId" class="gm-card-title">{{ title }}</h2>
        </div>
        <div v-if="subtitle || $slots.action" class="gm-card-extra">
          <span v-if="subtitle" class="gm-caption">{{ subtitle }}</span>
          <slot name="action" />
        </div>
      </div>
    </template>
    <slot />
  </el-card>
</template>
