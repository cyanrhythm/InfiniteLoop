# InfiniteLoop GM Console (Vue 3 + Element Plus)

`Resources/Gm/index.html` 由本目录构建生成，是 `AscNet.SDKServer` GM 控制器在 `/gm` 提供的单文件页面。**不要直接手改 `Resources/Gm/index.html`**。

- 使用 Element Plus 原生暗色主题（`html.dark` + `element-plus/theme-chalk/dark/css-vars.css`），沿用参考项目 SilverServerReborn 的布局与组件样式。
- 开发服务器默认运行在 `http://localhost:5173`，`/api` 代理到 `http://127.0.0.1:8080`。
- 页面面向 AscNet 的 `/api/gm/*` 接口；所有写操作由服务端 `GmController` 执行并写入 `gm_audit`。

## 开发与构建

```powershell
cd web\gm
npm install
npm run dev
```

```powershell
cd web\gm
npm run build
```

构建流程：`vue-tsc --noEmit` 类型检查 → Vite 打包并用 `vite-plugin-singlefile` 将 JS/CSS 内联为单个 HTML → `scripts/publish.mjs` 复制到 `Resources/Gm/index.html`。服务端每次请求 `/gm` 都读取最新文件，无需重启。

## 目录结构

- `src/App.vue`：应用壳层、响应式侧边栏/顶栏、玩家选择、区块列表。
- `src/store.ts`：全局状态与 `/api/gm/*` 操作封装。
- `src/api.ts`：请求封装、管理员密钥（`X-AscNet-Admin-Key`，localStorage）。
- `src/config.ts`：导航分组配置。
- `src/components/`：Element Plus 卡片、表格分页、道具选择弹窗等组件。
- `src/sections/`：11 个功能区块（服务、玩家、角色、装备、道具、外观、邮件、进度、命令终端、运维、设置）。
- `src/styles.css`：基于参考项目的 Element Plus 暗色布局与少量扩展样式。
