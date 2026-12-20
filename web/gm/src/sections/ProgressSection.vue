<script setup lang="ts">
import { ref, watch } from 'vue';
import { Promotion } from '@element-plus/icons-vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, runAction, selectedUid, toast, updatePlayer } from '../store';

const name = ref('');
const sign = ref('');
const level = ref(1);
const saving = ref(false);

watch(
  () => detail.value?.player,
  (player) => {
    if (!player) return;
    name.value = player.name;
    sign.value = player.sign || '';
    level.value = player.level;
  },
  { immediate: true },
);

async function savePlayer() {
  if (!selectedUid.value) {
    toast('请先选择玩家', 'warning');
    return;
  }
  if (!name.value.trim()) {
    toast('称呼不能为空', 'warning');
    return;
  }
  saving.value = true;
  try {
    await updatePlayer({ name: name.value.trim(), sign: sign.value, level: level.value });
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <SectionCard id="sec-progress" title="进度与解锁" :icon="Promotion" subtitle="一键补齐角色、武器、外观、等级、主线与新手引导">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-action-grid">
        <div class="gm-action-card">
          <h4>一键全套解锁</h4>
          <p>角色与武器发放并升满、涂装、头像框、场景与界面涂装、等级 120、主线全通、通用引导补全。</p>
          <el-button type="primary" @click="runAction('all-content', '一键全套解锁')">一键全套解锁</el-button>
        </div>
        <div class="gm-action-card">
          <h4>等级与主线</h4>
          <p>Commandant 等级拉满（/level max），主线关卡全部通关（/stage all）并解锁隐藏关卡。</p>
          <div class="gm-tag-row">
            <el-button @click="runAction('level-max', '等级拉满')">等级拉满</el-button>
            <el-button @click="runAction('stages-all', '主线全通')">主线全通</el-button>
          </div>
        </div>
        <div class="gm-action-card">
          <h4>新手引导</h4>
          <p>补齐全部非忽略、无奖励的通用引导，跳过新手流程；当前已有 {{ detail.player.guides }} 个引导。</p>
          <el-button @click="runAction('guides-skip', '补齐通用引导')">跳过通用引导</el-button>
        </div>
        <div class="gm-action-card">
          <h4>新手任务</h4>
          <p>把全部 Beginner Guide Mission 标记完成，并领取剩余的新手进度奖励与荣誉奖励。</p>
          <el-button type="success" plain @click="runAction('newbie-tasks', '新手任务全完成')">新手任务全完成</el-button>
        </div>
      </div>

      <div class="gm-mt-20">
        <h3 class="gm-subheading">玩家基础信息</h3>
        <p class="gm-caption">名称与签名重新登录后显示；等级修改会立即推送等级通知。</p>
        <div class="gm-form-grid gm-mt-12">
          <el-form-item label="称呼" class="gm-col-12 gm-col-sm-4">
            <el-input v-model="name" maxlength="20" show-word-limit />
          </el-form-item>
          <el-form-item label="等级" class="gm-col-12 gm-col-sm-3">
            <el-input-number v-model="level" :min="1" :max="120" controls-position="right" class="gm-full-width" />
          </el-form-item>
          <el-form-item label="签名" class="gm-col-12 gm-col-sm-5">
            <el-input v-model="sign" maxlength="60" show-word-limit />
          </el-form-item>
        </div>
        <div class="gm-action-row">
          <el-button type="primary" :loading="saving" @click="savePlayer">保存玩家信息</el-button>
          <span class="gm-caption">UID {{ detail.player.uid }} · 当前等级 {{ detail.player.level }} · 主线 {{ detail.player.stagesPassed }}/{{ detail.player.stagesKnown }}</span>
        </div>
      </div>
    </template>
  </SectionCard>
</template>
