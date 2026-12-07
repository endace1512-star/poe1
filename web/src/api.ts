// Typed wrappers for the local server's /api endpoints.

export interface Snapshot {
  id: number;
  ts: string;
  league: string;
  totalChaos: number;
  divineChaos: number;
  itemCount: number;
  itemsPruned: boolean;
}

export interface Source {
  sourceKey: string;
  name: string;
  kind: "tab" | "character";
  idx: number;
  colour: string | null;
  itemCount: number;
  valueChaos: number;
}

export interface Item {
  itemKey: string;
  name: string;
  category: string;
  icon: string | null;
  frameType: number;
  quantity: number;
  unitChaos: number;
  totalChaos: number;
  sourceKey: string | null;
  sourceName: string | null;
}

export interface Overview {
  league: string;
  snapshot: Snapshot | null;
  perHourChaos?: number | null;
  sources?: Source[];
  topItems?: Item[];
}

export interface HistoryPoint {
  ts: string;
  totalChaos: number;
  divineChaos: number;
}

export interface Status {
  running: boolean;
  progress: string | null;
  lastError: string | null;
  lastSnapshotAt: string | null;
  nextSnapshotAt: string | null;
  pricesUpdatedAt: string | null;
  priceError: string | null;
  divineChaos: number;
}

export interface PriceChange {
  itemKey: string;
  name: string;
  icon: string | null;
  category: string;
  sources: string;
  quantity: number;
  oldUnit: number;
  newUnit: number;
  changePercent: number;
  heldChange: number;
}

export interface PriceChangeReport {
  currentTs: string | null;
  referenceTs: string | null;
  rising: number;
  falling: number;
  netHeldChange: number;
  items: PriceChange[];
}

export interface FarmSession {
  id: number;
  name: string;
  league: string;
  startTs: string;
  endTs: string | null;
  startSnapshotId: number;
  endSnapshotId: number | null;
  startChaos: number;
  endChaos: number | null;
  divineChaos: number;
  notes: string | null;
}

export interface ItemDelta {
  itemKey: string;
  name: string;
  icon: string | null;
  category: string;
  startQty: number;
  endQty: number;
  deltaQty: number;
  unitChaos: number;
  deltaValue: number;
}

export interface FarmReport {
  session: FarmSession;
  comparedTs: string;
  durationHours: number;
  netWorthChange: number;
  lootValue: number;
  perHour: number;
  gained: ItemDelta[];
  spent: ItemDelta[];
}

export interface Settings {
  accountName: string;
  realm: string;
  league: string;
  hasSessionId: boolean;
  autoSnapshot: boolean;
  snapshotIntervalMinutes: number;
  selectedTabIds: string[];
  includeCharacters: boolean;
  selectedCharacters: string[];
  priceRefreshMinutes: number;
  minListingCount: number;
  alertMinChangePercent: number;
  alertMinHeldChaos: number;
  alertCompareHours: number;
  alertDesktopNotify: boolean;
  clientLogPath: string;
  filterFolder: string;
  dataDir: string;
}

export type SettingsUpdate = Partial<Omit<Settings, "hasSessionId" | "dataDir">> & { sessionId?: string };

export interface StashTab {
  id: string;
  name: string;
  index: number;
  type: string;
  colour: string | null;
}

export interface Character {
  name: string;
  league: string | null;
  class: string | null;
  level: number;
}

export interface AreaEvent {
  areaId: string;
  areaLevel: number;
  areaName: string | null;
  ts: string;
}

export interface LevelEvent {
  character: string;
  class: string | null;
  level: number;
  ts: string;
}

export interface LevelingState {
  watching: boolean;
  logPath: string | null;
  error: string | null;
  area: AreaEvent | null;
  character: LevelEvent | null;
}

export interface SavedBuild {
  id: number;
  name: string;
  source: string | null;
  character: string | null;
  createdTs: string;
}

export interface StageOption {
  index: number;
  title: string;
  match: number;
  levelHint: number | null;
}

export interface StageInfo {
  specs: StageOption[];
  itemSets: StageOption[];
  skillSets: StageOption[];
  detectedSpec: number;
  detectedItemSet: number;
  detectedSkillSet: number;
  spec: number;
  itemSet: number;
  skillSet: number;
}

export interface ItemView {
  name: string;
  baseType: string;
  rarity: string;
  links: number;
  sockets: string | null;
  implicits: string[];
  explicits: string[];
  icon: string | null;
}

export interface SlotReport {
  key: string;
  slot: string;
  status: "ok" | "partial" | "missing" | "empty";
  score: number;
  ignored: string | null;
  build: ItemView;
  current: ItemView | null;
  mods: { text: string; state: "ok" | "low" | "missing"; current: string | null }[];
  stats: { stat: string; build: number; current: number }[];
  notes: string[];
}

export interface GemGroupReport {
  key: string;
  label: string;
  slot: string | null;
  status: "ok" | "partial" | "missing";
  ignored: string | null;
  linked: boolean;
  gems: { name: string; support: boolean; buildLevel: number; buildQuality: number; state: "ok" | "low" | "elsewhere" | "missing"; currentLevel: number | null; where: string | null }[];
}

export interface BuildReport {
  character: { name: string; level: number | null; class: string | null; fetchedAt: string; demo: boolean };
  buildClass: string;
  buildAscendancy: string | null;
  buildLevel: number;
  stage: StageInfo;
  summary: { ok: number; partial: number; missing: number; ignored: number; gemGroupsOk: number; gemGroupsTotal: number; score: number };
  slots: SlotReport[];
  gems: GemGroupReport[];
  jewels: SlotReport[];
  tree: { allocated: number; target: number; matched: number; missingNotables: string[]; missingOther: number; extraNotables: string[]; extraOther: number; url: string | null };
  missingGems: string[] | null;
  missingGemsRegex: string[] | null;
}

export interface MapMod {
  key: string;
  text: string;
  sample: string;
  category: string;
}

export interface MapRegexConfig {
  avoid: string[];
  want: string[];
  wantAll: boolean;
  minQuantity: number | null;
  minRarity: number | null;
  minPackSize: number | null;
}

export interface MapRegexResult {
  regex: string;
  length: number;
  limit: number;
  warnings: string[];
}

export interface RegexPreset {
  id: number;
  name: string;
  kind: "map" | "custom";
  config: string | null;
  regex: string;
  createdTs: string;
}

export interface RegexDataStatus {
  current: { poeRedux: LevelingSourceVersion; generatedFrom: string | null; updatedAt: string | null };
  modCount: number;
  isUpdated: boolean;
  lastError: string | null;
}

export interface LevelingSourceVersion {
  repo: string;
  commit: string;
  date: string;
}

export interface LevelingDataStatus {
  current: { exileLeveling: LevelingSourceVersion; exileUi: LevelingSourceVersion; updatedAt: string | null };
  isUpdated: boolean;
  running: boolean;
  lastError: string | null;
}

export interface SoundReplacement {
  key: string;
  with: string;
}

export interface LootFilterConfig {
  source: string | null;
  outputName: string;
  hideCheap: boolean;
  minChaos: number;
  categories: string[];
  hideCheapUniques: boolean;
  keepStacksOf: number;
  alwaysShow: string[];
  sounds: SoundReplacement[];
  autoRegenerate: boolean;
}

export interface FilterSource {
  path: string;
  name: string;
  kind: "online" | "local" | "upload";
  size: number;
  modified: string;
}

export interface LootFilterState {
  folder: string | null;
  folderExists: boolean;
  sources: FilterSource[];
  config: LootFilterConfig;
  source: FilterSource | null;
  blocks: number;
  sounds: { key: string; label: string; blocks: number; examples: string[] }[];
  soundFiles: string[];
  hidden: { category: string; label: string; count: number; examples: string[] }[];
  pricesAt: string | null;
  league: string;
  outputPath: string;
  lastGenerated: string | null;
  error: string | null;
}

export class ApiError extends Error {}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const res = await fetch(url, {
    method,
    headers: body === undefined ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  const data = text ? JSON.parse(text) : undefined;
  if (!res.ok) throw new ApiError(data?.error ?? `HTTP ${res.status}`);
  return data as T;
}

const qs = (params: Record<string, string | number | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== "") p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : "";
};

export const api = {
  status: () => request<Status>("GET", "/api/status"),
  overview: () => request<Overview>("GET", "/api/overview"),
  history: (hours?: number) => request<HistoryPoint[]>("GET", `/api/history${qs({ hours })}`),
  sources: () => request<Source[]>("GET", "/api/sources"),
  items: (p: { source?: string; search?: string; category?: string; minValue?: number }) =>
    request<Item[]>("GET", `/api/items${qs(p)}`),
  alerts: (p: { pct?: number; minHeld?: number; hours?: number }) =>
    request<PriceChangeReport>("GET", `/api/alerts${qs(p)}`),
  takeSnapshot: () => request<{ started: boolean; id?: number; message?: string }>("POST", "/api/snapshots"),
  refreshPrices: () => request<{ lines: number; divineChaos: number; fetchedAt: string }>("POST", "/api/prices/refresh"),

  settings: () => request<Settings>("GET", "/api/settings"),
  saveSettings: (u: SettingsUpdate) => request<Settings>("PUT", "/api/settings", u),
  leagues: () => request<string[]>("GET", "/api/leagues"),
  stashTabs: () => request<StashTab[]>("GET", "/api/stash/tabs"),
  characters: () => request<Character[]>("GET", "/api/characters"),

  farmList: () => request<FarmSession[]>("GET", "/api/farm"),
  farmReport: (id: number) => request<FarmReport>("GET", `/api/farm/${id}`),
  farmStart: (name: string) => request<{ id: number }>("POST", "/api/farm/start", { name }),
  farmStop: (id: number) => request<FarmReport>("POST", `/api/farm/${id}/stop`),
  farmUpdate: (id: number, name: string, notes: string | null) => request<void>("PUT", `/api/farm/${id}`, { name, notes }),
  farmDelete: (id: number) => request<void>("DELETE", `/api/farm/${id}`),

  builds: () => request<SavedBuild[]>("GET", "/api/builds"),
  importBuild: (input: string) => request<SavedBuild>("POST", "/api/builds", { input }),
  updateBuild: (id: number, p: { name?: string; character?: string }) => request<void>("PUT", `/api/builds/${id}`, p),
  deleteBuild: (id: number) => request<void>("DELETE", `/api/builds/${id}`),
  ignoreBuildItem: (id: number, key: string, reason: string | null) => request<void>("PUT", `/api/builds/${id}/ignore`, { key, reason }),
  buildCharacters: () => request<Character[]>("GET", "/api/builds/characters"),
  buildReport: (id: number, p: { character?: string; spec?: number; itemSet?: number; skillSet?: number; refresh?: boolean }) =>
    request<BuildReport>("GET", `/api/builds/${id}/report${qs({ ...p, refresh: p.refresh ? "true" : undefined })}`),

  mapMods: () => request<MapMod[]>("GET", "/api/regex/map-mods"),
  mapRegex: (c: MapRegexConfig) => request<MapRegexResult>("POST", "/api/regex/map", c),
  regexPresets: () => request<RegexPreset[]>("GET", "/api/regex/presets"),
  addRegexPreset: (p: { name: string; kind: string; config: string | null; regex: string }) => request<{ id: number }>("POST", "/api/regex/presets", p),
  updateRegexPreset: (id: number, p: { name: string; kind: string; config: string | null; regex: string }) => request<{ id: number }>("PUT", `/api/regex/presets/${id}`, p),
  deleteRegexPreset: (id: number) => request<void>("DELETE", `/api/regex/presets/${id}`),
  regexDataStatus: () => request<RegexDataStatus>("GET", "/api/regex/data"),
  updateRegexData: () => request<{ changed: boolean; message: string }>("POST", "/api/regex/data/update"),
  resetRegexData: () => request<void>("POST", "/api/regex/data/reset"),
  lootFilter: () => request<LootFilterState>("GET", "/api/lootfilter"),
  saveLootFilterConfig: (c: LootFilterConfig) => request<void>("PUT", "/api/lootfilter/config", c),
  uploadLootFilter: (name: string, text: string) => request<FilterSource>("POST", "/api/lootfilter/upload", { name, text }),
  generateLootFilter: (c: LootFilterConfig) =>
    request<{ path: string; written: boolean; hiddenItems: number; soundLines: number }>("POST", "/api/lootfilter/generate", c),
  levelingDataStatus: () => request<LevelingDataStatus>("GET", "/api/leveling/data"),
  updateLevelingData: () => request<{ changed: boolean; message: string }>("POST", "/api/leveling/data/update"),
  resetLevelingData: () => request<void>("POST", "/api/leveling/data/reset"),
  levelingState: () => request<LevelingState>("GET", "/api/leveling/state"),
  simulateArea: (areaId: string, level?: number) => request<void>("POST", "/api/leveling/simulate", { areaId, level }),
};
