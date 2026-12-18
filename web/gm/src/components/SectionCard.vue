<script setup lang="ts">
import type { Component } from 'vue';
import PanelCard from './PanelCard.vue';

defineProps<{
  id: string;
  title: string;
  icon?: Component;
  subtitle?: string;
}>();
</script>

<template>
  <section :id="id" class="gm-section" :aria-labelledby="`${id}-title`">
    <PanelCard :title="title" :icon="icon" :subtitle="subtitle" :title-id="`${id}-title`">
      <template v-if="$slots.action" #action>
        <slot name="action" />
      </template>
      <slot />
    </PanelCard>
  </section>
</template>
