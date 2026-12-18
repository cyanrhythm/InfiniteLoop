<script setup lang="ts">
import { ref } from 'vue';
import { Key, Setting } from '@element-plus/icons-vue';
import SectionCard from '../components/SectionCard.vue';
import { adminKey } from '../api';
import { overview, saveAdminKey } from '../store';

const keyInput = ref(adminKey.value);

function save() {
  saveAdminKey(keyInput.value);
  keyInput.value = adminKey.value;
}
</script>

<template>
  <SectionCard id="sec-settings" title="设置" :icon="Setting" subtitle="管理员密钥与接口说明">
    <div class="gm-form-grid">
      <el-form-item label="管理员密钥（X-AscNet-Admin-Key）" class="gm-col-12 gm-col-sm-6">
        <el-input
          v-model="keyInput"
          type="password"
          show-password
          clearable
          placeholder="本机默认不需要；设置了环境变量时填写"
          :prefix-icon="Key"
        />
      </el-form-item>
      <el-form-item label=" " class="gm-col-12 gm-col-sm-6">
        <div class="gm-row-actions">
          <el-button type="primary" @click="save">保存密钥</el-button>
          <el-button @click="keyInput = ''; save()">清除密钥</el-button>
        </div>
      </el-form-item>
    </div>

    <el-alert
      type="info"
      :closable="false"
      show-icon
      title="访问控制规则"
      description="未配置 ASCNET_ADMIN_API_KEY 且非公开托管时，只允许本机（127.0.0.1）访问 API；一旦配置管理员密钥或开启公开托管，所有 /api/gm/* 请求都需要正确的 X-AscNet-Admin-Key 请求头。"
    />

    <div class="gm-mt-20">
      <h3 class="gm-subheading">接口与开发</h3>
      <dl class="gm-kv-grid gm-mt-12">
        <dt>服务版本</dt><dd class="gm-code">{{ overview?.server.version || '—' }}</dd>
        <dt>GM 页面</dt><dd class="gm-code">http://127.0.0.1:8080/gm</dd>
        <dt>前端工程</dt><dd><span class="gm-code">web/gm</span>（Vue 3 + TypeScript + Element Plus + Vite 单文件构建）</dd>
        <dt>构建命令</dt><dd class="gm-code">cd web/gm &amp;&amp; npm run build</dd>
        <dt>产物位置</dt><dd class="gm-code">Resources/Gm/index.html</dd>
        <dt>管理员 Key 头</dt><dd class="gm-code">X-AscNet-Admin-Key</dd>
        <dt>主要接口</dt>
        <dd class="gm-code gm-code-wrap">/api/gm/overview · /api/gm/players · /api/gm/player/{uid} · /api/gm/command · /api/gm/action · /api/gm/item · /api/gm/mail · /api/gm/sessions · /api/gm/kick · /api/gm/backup · /api/gm/logs · /api/gm/audit</dd>
      </dl>
    </div>
  </SectionCard>
</template>
