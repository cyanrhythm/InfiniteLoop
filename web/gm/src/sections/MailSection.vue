<script setup lang="ts">
import { ref } from 'vue';
import { Message, Plus, Search } from '@element-plus/icons-vue';
import ItemPickerDialog from '../components/ItemPickerDialog.vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, sendMail, toast } from '../store';
import type { ItemCatalogItem } from '../types';

interface AttachmentDraft {
  itemId: number | null;
  name: string;
  enName: string;
  count: number;
}

const title = ref('');
const sender = ref('InfiniteLoop GM');
const content = ref('');
const attachments = ref<AttachmentDraft[]>([]);
const pickerOpen = ref(false);
const pickerIndex = ref(-1);
const sending = ref(false);

function addAttachment() {
  if (attachments.value.length >= 5) {
    toast('最多 5 个附件', 'warning');
    return;
  }
  attachments.value.push({ itemId: null, name: '', enName: '', count: 1 });
}

function removeAttachment(index: number) {
  attachments.value.splice(index, 1);
}

function openPicker(index: number) {
  pickerIndex.value = index;
  pickerOpen.value = true;
}

function onPicked(item: ItemCatalogItem) {
  const index = pickerIndex.value;
  if (index < 0 || !attachments.value[index]) return;
  attachments.value[index].itemId = item.id;
  attachments.value[index].name = item.name;
  attachments.value[index].enName = item.enName;
}

async function submit() {
  if (!title.value.trim() || !content.value.trim()) {
    toast('标题和内容必填', 'warning');
    return;
  }
  const payloadAttachments: Array<{ itemId: number; count: number }> = [];
  for (const entry of attachments.value) {
    if (!entry.itemId || !Number.isFinite(entry.count) || entry.count <= 0) {
      toast('附件道具或数量无效', 'warning');
      return;
    }
    payloadAttachments.push({ itemId: entry.itemId, count: entry.count });
  }
  sending.value = true;
  try {
    const ok = await sendMail({
      title: title.value.trim(),
      content: content.value.trim(),
      sender: sender.value.trim() || 'InfiniteLoop GM',
      attachments: payloadAttachments,
    });
    if (ok) {
      title.value = '';
      content.value = '';
      attachments.value = [];
    }
  } finally {
    sending.value = false;
  }
}
</script>

<template>
  <SectionCard id="sec-mail" title="邮件系统" :icon="Message" subtitle="发送带附件的 GM 邮件并实时推送给在线客户端">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-form-grid">
        <el-form-item label="标题" class="gm-col-12 gm-col-sm-4">
          <el-input v-model="title" maxlength="100" show-word-limit placeholder="GM 补偿" />
        </el-form-item>
        <el-form-item label="发件人" class="gm-col-12 gm-col-sm-4">
          <el-input v-model="sender" maxlength="40" placeholder="InfiniteLoop GM" />
        </el-form-item>
        <el-form-item label="附件" class="gm-col-12 gm-col-sm-4">
          <el-button :icon="Plus" :disabled="attachments.length >= 5" @click="addAttachment">添加附件</el-button>
        </el-form-item>
        <el-form-item label="正文" class="gm-col-12">
          <el-input
            v-model="content"
            type="textarea"
            :rows="5"
            maxlength="4000"
            show-word-limit
            placeholder="邮件正文"
          />
        </el-form-item>
      </div>

      <div v-if="attachments.length" class="gm-mt-12">
        <div v-for="(entry, index) in attachments" :key="index" class="gm-mail-attachment">
          <el-form-item :label="`附件 ${index + 1}`" class="gm-inline-grow">
            <div class="gm-inline-row">
              <el-input :model-value="entry.name || (entry.itemId ? `ID ${entry.itemId}` : '')" readonly placeholder="未选择道具">
                <template #append>
                  <el-button :icon="Search" @click="openPicker(index)">选择道具</el-button>
                </template>
              </el-input>
              <el-input-number v-model="entry.count" :min="1" :step="1" controls-position="right" style="width: 140px" />
              <el-button type="danger" plain @click="removeAttachment(index)">移除</el-button>
            </div>
          </el-form-item>
        </div>
      </div>
      <el-alert
        v-else
        class="gm-mt-12"
        type="info"
        :closable="false"
        title="暂无附件"
        description="点击「添加附件」可从道具表（中文名）选择最多 5 种道具奖励；邮件会走正常领取流程。"
      />

      <div class="gm-action-row gm-mt-16">
        <el-button type="primary" :loading="sending" @click="submit">发送邮件</el-button>
        <span class="gm-caption">目标：{{ detail.player.name }}（UID {{ detail.player.uid }}）</span>
      </div>
    </template>

    <ItemPickerDialog v-model="pickerOpen" title="选择附件道具（中文名）" @select="onPicked" />
  </SectionCard>
</template>
