# Leveling route engine

Route parser and game data from [exile-leveling](https://github.com/HeartofPhos/exile-leveling)
by HeartofPhos (MIT License, see `THIRD_PARTY_NOTICES.md` at the repository root).

- `route-processing/`, `types.d.ts`: copied from `common/src` with only import paths changed.
- `web/public/leveling-data/json/*.json`, `web/public/leveling-data/routes/*.txt`: copied from `common/data`,
  loaded at runtime by `data.ts`. `version.json` records which upstream commit the bundled copy comes from.

Users get newer data with the "Cập nhật dữ liệu leveling" button (server: `Leveling/LevelingDataUpdater.cs`),
which downloads the same files from GitHub into the app's data folder. To refresh the bundled copy,
copy the same folders from a newer checkout and update `version.json`.
