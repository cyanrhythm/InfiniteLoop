<script setup lang="ts">
import { computed } from 'vue';
import { Brush } from '@element-plus/icons-vue';
import SectionCard from '../components/SectionCard.vue';
import { detail, executeCommand, runAction } from '../store';

const p = computed(() => detail.value?.player ?? null);
const extras = [
  { kind: 'medal', label: '勋章' },
  { kind: 'nameplate', label: '铭牌' },
  { kind: 'emoji', label: '表情' },
  { kind: 'title', label: '称号' },
  { kind: 'chatboard', label: '聊天气泡' },
];
</script>

<template>
  <SectionCard id="sec-cosmetics" title="涂装 / 场景 / 外观" :icon="Brush" subtitle="一键解锁全部外观、场景背景与界面涂装">
    <el-alert v-if="!detail?.player" title="请先在顶部或「玩家列表」选择一个玩家" type="info" :closable="false" show-icon />
    <template v-else>
      <div class="gm-stat-grid gm-mb-16">
        <div class="gm-stat-card">
          <div class="gm-stat-label">场景背景</div>
          <div class="gm-stat-value">{{ p?.backgrounds ?? 0 }}</div>
          <div class="gm-stat-label">共 19 个主界面场景</div>
        </div>
        <div class="gm-stat-card">
          <div class="gm-stat-label">界面涂装</div>
          <div class="gm-stat-value">{{ p?.mainUiSkins ?? 0 }}</div>
          <div class="gm-stat-label">与场景一一对应</div>
        </div>
        <div class="gm-stat-card">
          <div class="gm-stat-label">角色涂装</div>
          <div class="gm-stat-value">{{ p?.fashions ?? 0 }}</div>
          <div class="gm-stat-label">武器涂装 {{ p?.weaponFashions ?? 0 }}</div>
        </div>
        <div class="gm-stat-card">
          <div class="gm-stat-label">头像 / 头像框</div>
          <div class="gm-stat-value">{{ p?.headPortraits ?? 0 }}</div>
          <div class="gm-stat-label">已拥有数量</div>
        </div>
      </div>

      <div class="gm-action-grid">
        <div class="gm-action-card">
          <h4>场景与界面涂装</h4>
          <p>解锁全部 19 个主界面场景，并同步解锁 / 推送对应界面涂装（主界面外观）。</p>
          <el-button type="success" plain @click="runAction('scenes-all', '解锁全部场景与界面涂装')">一键解锁</el-button>
        </div>
        <div class="gm-action-card">
          <h4>角色与武器涂装</h4>
          <p>调用 /coating unlock all，解锁全部已拥有角色的涂装、配色与武器涂装。</p>
          <el-button type="success" plain @click="runAction('coating-all', '解锁全部角色与武器涂装')">一键解锁</el-button>
        </div>
        <div class="gm-action-card">
          <h4>头像与头像框</h4>
          <p>调用 /unlock portrait all，解锁客户端表中可发放的全部头像与头像框。</p>
          <el-button type="success" plain @click="runAction('portraits-all', '解锁全部头像与头像框')">一键解锁</el-button>
        </div>
      </div>

      <div class="gm-mt-20">
        <h3 class="gm-subheading">其他外观收集</h3>
        <p class="gm-caption">调用现有 /unlock 命令，按客户端表发放全部可获取条目。</p>
        <div class="gm-tag-row gm-mt-12">
          <el-button
            v-for="entry in extras"
            :key="entry.kind"
            @click="executeCommand('unlock', [entry.kind, 'all'], `解锁全部${entry.label}`)"
          >
            解锁全部{{ entry.label }}
          </el-button>
        </div>
      </div>
    </template>
  </SectionCard>
</template>
