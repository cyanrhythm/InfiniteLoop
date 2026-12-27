import type { Component } from 'vue';
import {
  Box,
  Brush,
  DataBoard,
  Key,
  Message,
  Monitor,
  Operation,
  Promotion,
  Search,
  Setting,
  Suitcase,
  Tools,
  User,
  UserFilled,
} from '@element-plus/icons-vue';

export interface NavItem {
  id: string;
  group: string;
  label: string;
  eyebrow: string;
  icon: Component;
}

export const NAV_ITEMS: NavItem[] = [
  { id: 'sec-server', group: '服务与总览', label: '服务与游戏启动', eyebrow: 'SERVICE', icon: Monitor },
  { id: 'sec-players', group: '服务与总览', label: '玩家列表', eyebrow: 'PLAYERS', icon: User },
  { id: 'sec-characters', group: '角色与物品', label: '角色', eyebrow: 'CHARACTER', icon: UserFilled },
  { id: 'sec-equips', group: '角色与物品', label: '武器与装备', eyebrow: 'EQUIPMENT', icon: Suitcase },
  { id: 'sec-items', group: '角色与物品', label: '货币与道具', eyebrow: 'INVENTORY', icon: Box },
  { id: 'sec-item-grant', group: '角色与物品', label: '道具检索发放', eyebrow: 'GRANT', icon: Search },
  { id: 'sec-cosmetics', group: '外观与内容', label: '涂装 / 场景 / 外观', eyebrow: 'COSMETICS', icon: Brush },
  { id: 'sec-mail', group: '外观与内容', label: '邮件系统', eyebrow: 'MAIL', icon: Message },
  { id: 'sec-progress', group: '功能与运维', label: '进度与解锁', eyebrow: 'PROGRESS', icon: Promotion },
  { id: 'sec-console', group: '功能与运维', label: 'GM 命令终端', eyebrow: 'CONSOLE', icon: Operation },
  { id: 'sec-ops', group: '功能与运维', label: '运维与备份', eyebrow: 'OPS', icon: Tools },
  { id: 'sec-settings', group: '功能与运维', label: '设置', eyebrow: 'SETTINGS', icon: Setting },
];

export const NAV_GROUPS = Array.from(new Set(NAV_ITEMS.map((item) => item.group)));

export function sectionMeta(id: string): NavItem {
  return NAV_ITEMS.find((item) => item.id === id) ?? NAV_ITEMS[0];
}
