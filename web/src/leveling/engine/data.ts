import type { GameData } from "./types.js";

/**
 * Game data used by the route engine. Filled at runtime by loadLevelingData() from /leveling-data/,
 * which the server serves from the bundled copy or from a newer copy downloaded with
 * "Cập nhật dữ liệu leveling". The engine reads these properties at call time, so replacing them is enough.
 */
export const Data = {
  Areas: {} as GameData.Areas,
  AwakenedGemLookup: {} as GameData.VariantGemLookup,
  Characters: {} as GameData.Characters,
  GemColours: {} as GameData.GemColours,
  Gems: {} as GameData.Gems,
  KillWaypoints: {} as GameData.KillWaypoints,
  Quests: {} as GameData.Quests,
  VaalGemLookup: {} as GameData.VariantGemLookup,
};

export interface SourceVersion {
  repo: string;
  commit: string;
  date: string;
}

export interface LevelingDataVersion {
  exileLeveling: SourceVersion;
  exileUi: SourceVersion;
  /** Null for the copy bundled with the app; set when downloaded by the updater. */
  updatedAt: string | null;
  routes: string[];
}

export interface LoadedLevelingData {
  version: LevelingDataVersion;
  /** Route files (act-1 … act-10) in order. */
  routes: string[];
  /** Changes whenever the data changes; append to URLs so the browser doesn't reuse old files. */
  cacheKey: string;
}

const FILES: [keyof typeof Data, string][] = [
  ["Areas", "areas"],
  ["AwakenedGemLookup", "awakened-gem-lookup"],
  ["Characters", "characters"],
  ["GemColours", "gem-colours"],
  ["Gems", "gems"],
  ["KillWaypoints", "kill-waypoints"],
  ["Quests", "quests"],
  ["VaalGemLookup", "vaal-gem-lookup"],
];

async function get(url: string, as: "json" | "text") {
  const res = await fetch(url);
  if (!res.ok) throw new Error(`Không tải được ${url} (HTTP ${res.status})`);
  return as === "json" ? res.json() : res.text();
}

export async function loadLevelingData(): Promise<LoadedLevelingData> {
  const version: LevelingDataVersion = await get(`/leveling-data/version.json?t=${Date.now()}`, "json");
  const cacheKey = `${version.exileLeveling.commit.slice(0, 7)}-${version.exileUi.commit.slice(0, 7)}`;
  const [json, routes] = await Promise.all([
    Promise.all(FILES.map(([, file]) => get(`/leveling-data/json/${file}.json?v=${cacheKey}`, "json"))),
    Promise.all(version.routes.map((r) => get(`/leveling-data/routes/${encodeURIComponent(r)}?v=${cacheKey}`, "text") as Promise<string>)),
  ]);
  FILES.forEach(([key], i) => {
    (Data as Record<string, unknown>)[key] = json[i];
  });
  return { version, routes, cacheKey };
}
