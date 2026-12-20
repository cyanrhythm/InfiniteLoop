export interface DataTableColumn {
  field: string;
  label: string;
  width?: number;
  minWidth?: number;
  align?: 'left' | 'center' | 'right';
  sortable?: boolean;
  slot?: string;
  formatter?: (row: Record<string, any>, value: unknown) => string;
}

export interface SessionRow {
  sessionId: string;
  uid: number;
  name: string;
  level: number;
  endpoint: string;
}

export interface OverviewResponse {
  ok: boolean;
  server: {
    version: string;
    gameListening: boolean;
    gameHost: string;
    gamePort: number;
    databaseHost: string;
    databasePort: number;
    databaseName: string;
    maintenance: boolean;
    maintenanceMessage: string;
  };
  stats: {
    accounts: number;
    players: number;
    characters: number;
    inventories: number;
    online: number;
    items: number;
    characterTemplates: number;
    equipTemplates: number;
  };
  sessions: SessionRow[];
}

export interface PlayerSummary {
  uid: number;
  username: string;
  name: string;
  level: number;
  lastLogin: number;
  online: boolean;
  hasPlayer: boolean;
}

export interface ItemRow {
  id: number;
  name: string;
  enName?: string;
  count: number;
  maxCount: number;
  quality: number;
}

export interface CharacterRow {
  id: number;
  name: string;
  level: number;
  quality: number;
  star: number;
  grade: number;
  trust: number;
  liberate: number;
  skills: number;
  enhances: number;
  equips: number;
}

export interface EquipRow {
  id: number;
  templateId: number;
  name: string;
  site: number;
  star: number;
  level: number;
  breakthrough: number;
  characterId: number;
  overrun: number;
  resonance: number;
}

export interface PlayerInfo {
  uid: number;
  name: string;
  level: number;
  honorLevel: number;
  sign: string;
  createTime: number;
  lastLoginTime: number;
  guides: number;
  communications: number;
  headPortraits: number;
  backgrounds: number;
  mainUiSkins: number;
  mails: number;
  claimedTasks: number;
  stagesPassed: number;
  stagesKnown: number;
  fashions: number;
  weaponFashions: number;
  ownableCharacters: number;
}

export interface PlayerDetailResponse {
  ok: boolean;
  online: boolean;
  account: { uid: number; username: string };
  player: PlayerInfo | null;
  inventory: ItemRow[];
  characters: CharacterRow[];
  equips: EquipRow[];
  message?: string;
}

export interface ItemCatalogItem {
  id: number;
  name: string;
  enName: string;
  itemType: number;
  quality: number;
  maxCount: number;
  valid: boolean;
}

export interface ItemCatalogResponse {
  ok: boolean;
  items: ItemCatalogItem[];
  total: number;
}

export interface AuditRow {
  _id?: unknown;
  time: number;
  action: string;
  uid: number;
  detail: string;
  remote?: string;
}

export interface BackupRow {
  id: string;
  uid: number;
  time: number;
  note: string;
}

export interface CommandInfo {
  name: string;
  help: string;
}

export interface ActionResult {
  ok: boolean;
  message: string;
  online?: boolean;
}

export interface GameFileStatus {
  name: string;
  exists: boolean;
  status: string;
}

export interface GameSettings {
  gamePath: string;
  patchDir: string;
  resolvedPatchDir: string;
  gamePathExists: boolean;
  gamePathValid: boolean;
  patchDirExists: boolean;
  sourceReady: boolean;
  missingSourceFiles: string[];
  cnLayout: boolean;
  state: string;
  files: GameFileStatus[];
  gameRunning: boolean;
  gameProcesses: Array<{ pid: number; name: string }>;
  serverPid: number;
  serverListening: boolean;
  origin: string;
  gmUrl: string;
  sdk: SdkSettings;
}

export interface SdkAccount {
  cuid: string;
  username: string;
  loginType: string;
  kind: string;
}

export interface SdkAccountView {
  lastLoginCuid: string;
  lastLoginName: string;
  lastLoginKind: string;
  accounts: SdkAccount[];
}

export interface SdkProfileInfo extends SdkAccountView {
  exists: boolean;
  savedAt: number;
}

export interface SdkSettings {
  available: boolean;
  dataDir: string;
  profileDir: string;
  activeProfile: string;
  current: SdkAccountView;
  profiles: {
    official: SdkProfileInfo;
    offline: SdkProfileInfo;
  };
}

export interface SdkSwitchResult {
  switched: boolean;
  bootstrapped: boolean;
  restored: boolean;
  activeProfile: string;
  message: string;
}

export interface SettingsResponse {
  ok: boolean;
  settings: GameSettings;
  message?: string;
}

export interface LaunchGameResponse extends SettingsResponse {
  pid: number;
  gamePath: string;
  origin: string;
  stopped: number;
  appliedFiles: number;
  sdkSwitch?: SdkSwitchResult;
}

export interface LaunchOfficialGameResponse extends SettingsResponse {
  pid: number;
  gamePath: string;
  stopped: number;
  patchRestored: boolean;
  sdkSwitch?: SdkSwitchResult;
}

export interface StopGameResponse extends SettingsResponse {
  message: string;
  stopped: number;
}
