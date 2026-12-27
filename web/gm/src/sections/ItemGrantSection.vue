<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { Search } from '@element-plus/icons-vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, editItem, itemGrantPreset, searchCatalog, toast } from '../store';
import type { ItemCatalogItem } from '../types';

const itemSearchText = ref('');
const itemId = ref<number | null>(null);
const itemName = ref('');
const itemEnName = ref('');
const selectedCatalog = ref<ItemCatalogItem | null>(null);
const count = ref(100);
const mode = ref<'add' | 'remove' | 'set'>('add');

const inventoryItem = computed(() => detail.value?.inventory.find((item) => item.id === itemId.value) ?? null);
const maxCount = computed(() => selectedCatalog.value?.maxCount ?? inventoryItem.value?.maxCount ?? null);
const quality = computed(() => selectedCatalog.value?.quality ?? inventoryItem.value?.quality ?? null);

watch(
  itemGrantPreset,
  (preset) => {
    if (!preset) return;
    itemId.value = preset.id;
    itemName.value = preset.name;
    itemEnName.value = preset.enName || '';
    itemSearchText.value = `${preset.name} (#${preset.id})`;
    selectedCatalog.value = null;
    itemGrantPreset.value = null;
  },
  { immediate: true },
);

async function fetchItemSuggestions(queryString: string, cb: (items: Array<{ value: string; item: ItemCatalogItem }>) => void) {
  const items = await searchCatalog(queryString.trim());
  cb(items.slice(0, 30).map((item) => ({ value: `${item.name} (#${item.id})`, item })));
}

function onSuggestionSelect(suggestion: Record<string, any>) {
  const item = suggestion.item as ItemCatalogItem | undefined;
  if (!item) return;
  itemId.value = item.id;
  itemName.value = item.name;
  itemEnName.value = item.enName;
  itemSearchText.value = `${item.name} (#${item.id})`;
  selectedCatalog.value = item;
}

async function resolveItemId(): Promise<number | null> {
  const raw = itemSearchText.value.trim();
  if (!raw) return itemId.value;
  if (/^\d+$/.test(raw)) {
    itemId.value = Number(raw);
    const found = detail.value?.inventory.find((item) => item.id === itemId.value);
    if (found) {
      itemName.value = found.name;
      itemEnName.value = found.enName || '';
      selectedCatalog.value = null;
    }
    return itemId.value;
  }
  const selected = raw.match(/^(.*?)\s*\(#(\d+)\)$/);
  if (selected) {
    itemName.value = selected[1];
    itemId.value = Number(selected[2]);
    return itemId.value;
  }
  if (itemId.value && (itemName.value === raw || itemEnName.value.toLowerCase() === raw.toLowerCase()))
    return itemId.value;
  const items = await searchCatalog(raw);
  if (!items.length) {
    toast(`没有找到道具：${raw}`, 'warning');
    return null;
  }
  const match = items.find((item) => item.name === raw || item.enName.toLowerCase() === raw.toLowerCase()) ?? items[0];
  itemId.value = match.id;
  itemName.value = match.name;
  itemEnName.value = match.enName;
  itemSearchText.value = `${match.name} (#${match.id})`;
  selectedCatalog.value = match;
  return match.id;
}

async function apply() {
  if (!Number.isFinite(count.value) || count.value < 0) {
    toast('请输入有效的数量', 'warning');
    return;
  }
  const id = await resolveItemId();
  if (!id) {
    toast('请选择或输入有效的道具', 'warning');
    return;
  }
  await editItem(id, count.value, mode.value);
}

</script>

<template>
  <SectionCard id="sec-item-grant" title="道具检索发放" :icon="Search" subtitle="搜索道具 ID / 中文名 / 英文名，直接修改玩家背包数量">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-action-card gm-mb-12">
        <h4>当前选中道具</h4>
        <div class="gm-tag-row">
          <el-tag v-if="itemId" size="small" effect="plain">ID {{ itemId }}</el-tag>
          <el-tag v-if="itemName || itemId" size="small" type="primary">{{ itemName || inventoryItem?.name || '未命名道具' }}</el-tag>
          <el-tag v-if="itemEnName || inventoryItem?.enName" size="small" effect="plain">
            {{ itemEnName || inventoryItem?.enName }}
          </el-tag>
          <el-tag v-if="quality !== null" size="small" effect="plain">品质 {{ quality }}</el-tag>
          <el-tag v-if="maxCount !== null" size="small" effect="plain">上限 {{ maxCount }}</el-tag>
          <el-tag size="small" type="success" effect="plain">
            背包数量 {{ inventoryItem?.count ?? 0 }}
          </el-tag>
        </div>
        <p>
          输入 ID、中文名或英文名后从联想列表选择，或直接输入数字 ID；选择「增加 / 减少 / 设为」后点击「应用修改」。
          目标：{{ detail.player.name }}（UID {{ detail.player.uid }}）
        </p>
      </div>

      <el-form label-position="top" class="gm-item-form-grid" @submit.prevent>
        <el-form-item label="道具（ID / 中文名 / 英文名）" class="gm-item-search">
          <el-autocomplete
            v-model="itemSearchText"
            class="gm-full-width"
            :fetch-suggestions="fetchItemSuggestions"
            :trigger-on-focus="true"
            clearable
            placeholder="输入 ID、中文名或英文名，例如：2 或 黑卡"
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
        <el-form-item label="数量">
          <el-input-number v-model="count" :min="0" :step="10" controls-position="right" class="gm-full-width" />
        </el-form-item>
        <el-form-item label="操作">
          <el-select v-model="mode" class="gm-full-width">
            <el-option label="增加" value="add" />
            <el-option label="减少" value="remove" />
            <el-option label="设为" value="set" />
          </el-select>
        </el-form-item>
        <el-form-item class="gm-form-action">
          <el-button type="primary" @click="apply">应用修改</el-button>
        </el-form-item>
      </el-form>

    </template>
  </SectionCard>
</template>
