<script setup lang="ts">
import { ref, watch } from 'vue';
import { Search } from '@element-plus/icons-vue';
import { catalog, catalogLoading, searchCatalog } from '../store';
import type { ItemCatalogItem } from '../types';

const props = defineProps<{
  modelValue: boolean;
  title?: string;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  select: [item: ItemCatalogItem];
}>();

const keyword = ref('');

watch(
  () => props.modelValue,
  (open) => {
    if (open) {
      keyword.value = '';
      void searchCatalog('');
    }
  },
);

function close() {
  emit('update:modelValue', false);
}

function choose(item: ItemCatalogItem) {
  emit('select', item);
  close();
}
</script>

<template>
  <el-dialog
    :model-value="modelValue"
    :title="title || '选择道具（中文名称）'"
    width="720px"
    append-to-body
    @update:model-value="emit('update:modelValue', $event)"
  >
    <el-form inline class="gm-inline-row" @submit.prevent="searchCatalog(keyword)">
      <el-form-item class="gm-inline-grow">
        <el-input
          v-model="keyword"
          placeholder="输入道具 ID、中文名或英文名搜索"
          clearable
          :prefix-icon="Search"
          @keyup.enter="searchCatalog(keyword)"
        />
      </el-form-item>
      <el-form-item>
        <el-button type="primary" :loading="catalogLoading" @click="searchCatalog(keyword)">搜索</el-button>
      </el-form-item>
    </el-form>
    <div class="gm-picker-list" v-loading="catalogLoading">
      <div v-if="!catalog.length" class="gm-picker-empty">没有匹配的道具</div>
      <button
        v-for="item in catalog"
        :key="item.id"
        type="button"
        class="gm-picker-row"
        @click="choose(item)"
      >
        <span class="gm-picker-main">
          <strong>{{ item.name }}</strong>
          <el-tag size="small" effect="plain">ID {{ item.id }}</el-tag>
          <span class="gm-caption">{{ item.enName }}</span>
        </span>
        <span class="gm-picker-meta">
          <span>品质 {{ item.quality }}</span>
          <span>上限 {{ item.maxCount }}</span>
        </span>
      </button>
    </div>
  </el-dialog>
</template>
