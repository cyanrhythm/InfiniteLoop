<script setup lang="ts">
defineProps<{
  title?: string;
  subtitle?: string;
}>();
</script>

<template>
  <el-card shadow="never" class="gm-subcard">
    <template v-if="title || subtitle || $slots.action" #header>
      <div class="gm-subcard-header">
        <h3 v-if="title" class="gm-subcard-title">{{ title }}</h3>
        <div class="gm-subcard-extra">
          <span v-if="subtitle" class="gm-caption">{{ subtitle }}</span>
          <slot name="action" />
        </div>
      </div>
    </template>
    <slot />
  </el-card>
</template>
