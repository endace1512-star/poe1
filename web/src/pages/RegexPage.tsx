import { useCallback, useEffect, useMemo, useState } from "react";
import { api, type MapMod, type MapRegexConfig, type MapRegexResult, type RegexDataStatus, type RegexPreset } from "../api";
import { CopyBox } from "../components/CopyBox";
import { useToast } from "../components/Toast";
import { formatTime } from "../format";

const CATEGORIES: { id: string; label: string }[] = [
  { id: "Players", label: "Người chơi" },
  { id: "Monsters", label: "Quái" },
  { id: "Map boss", label: "Boss map" },
  { id: "Area", label: "Khu vực" },
  { id: "Rewards", label: "Phần thưởng" },
];

const EMPTY: MapRegexConfig = { avoid: [], want: [], wantAll: false, minQuantity: null, minRarity: null, minPackSize: null };

export function RegexPage() {
  const [mods, setMods] = useState<MapMod[]>([]);
  const [config, setConfig] = useState<MapRegexConfig>(EMPTY);
  const [result, setResult] = useState<MapRegexResult | null>(null);
  const [search, setSearch] = useState("");
  const [onlySelected, setOnlySelected] = useState(false);
  const [presets, setPresets] = useState<RegexPreset[]>([]);
  const toast = useToast();

  const loadMods = useCallback(() => api.mapMods().then(setMods).catch(() => setMods([])), []);
  const loadPresets = useCallback(() => api.regexPresets().then(setPresets).catch(() => setPresets([])), []);
  useEffect(() => {
    loadMods();
    loadPresets();
  }, [loadMods, loadPresets]);

  useEffect(() => {
    const t = window.setTimeout(() => api.mapRegex(config).then(setResult).catch(() => setResult(null)), 120);
    return () => window.clearTimeout(t);
  }, [config]);

  const state = (key: string) => (config.avoid.includes(key) ? "avoid" : config.want.includes(key) ? "want" : null);
  const toggle = (key: string, to: "avoid" | "want") => {
    const current = state(key);
    const avoid = config.avoid.filter((k) => k !== key);
    const want = config.want.filter((k) => k !== key);
    if (current !== to) (to === "avoid" ? avoid : want).push(key);
    setConfig({ ...config, avoid, want });
  };

  const shown = useMemo(() => {
    const q = search.trim().toLowerCase();
    return mods.filter((m) => (!q || m.sample.toLowerCase().includes(q) || m.text.toLowerCase().includes(q)) && (!onlySelected || state(m.key)));
  }, [mods, search, onlySelected, config]);

  const num = (v: string) => (v.trim() === "" ? null : Math.max(0, Math.min(999, Number(v) || 0)));

  const savePreset = async (name: string, kind: "map" | "custom", regex: string, cfg: MapRegexConfig | null) => {
    const body = { name: name.trim(), kind, config: cfg ? JSON.stringify(cfg) : null, regex };
    const existing = presets.find((p) => p.name.toLowerCase() === body.name.toLowerCase());
    try {
      if (existing) {
        if (!window.confirm(`Đã có preset "${existing.name}". Ghi đè?`)) return false;
        await api.updateRegexPreset(existing.id, body);
      } else {
        await api.addRegexPreset(body);
      }
      toast(`Đã lưu preset "${body.name}"`);
      loadPresets();
      return true;
    } catch (e) {
      toast((e as Error).message, "error");
      return false;
    }
  };

  const loadPreset = (p: RegexPreset) => {
    if (!p.config) return;
    const cfg = { ...EMPTY, ...(JSON.parse(p.config) as MapRegexConfig) };
    const known = new Set(mods.map((m) => m.key));
    setConfig({ ...cfg, avoid: cfg.avoid.filter((k) => known.has(k)), want: cfg.want.filter((k) => known.has(k)) });
    toast(`Đã mở preset "${p.name}"`);
  };

  return (
    <div className="regex-layout">
      <div className="card">
        <div className="card-head">
          <h2>Mod map</h2>
          <span className="muted small">Bấm "Tránh" cho mod không muốn chạy, "Cần" cho mod muốn có.</span>
          <span className="spacer" />
          <input type="text" placeholder="Tìm mod…" value={search} onChange={(e) => setSearch(e.target.value)} />
          <label className="check small">
            <input type="checkbox" checked={onlySelected} onChange={(e) => setOnlySelected(e.target.checked)} />
            Chỉ mod đã chọn
          </label>
        </div>
        {CATEGORIES.map((c) => {
          const list = shown.filter((m) => m.category === c.id);
          if (list.length === 0) return null;
          return (
            <div key={c.id} className="mod-group">
              <div className="mod-group-title">
                {c.label} <span className="faint small">({list.length})</span>
              </div>
              {list.map((m) => {
                const st = state(m.key);
                return (
                  <div key={m.key} className={`mod-row ${st ?? ""}`}>
                    <span className="mod-text" title={m.text}>
                      {m.sample}
                    </span>
                    <button className={`btn small ${st === "avoid" ? "danger active-avoid" : "ghost"}`} onClick={() => toggle(m.key, "avoid")}>
                      Tránh
                    </button>
                    <button className={`btn small ${st === "want" ? "active-want" : "ghost"}`} onClick={() => toggle(m.key, "want")}>
                      Cần
                    </button>
                  </div>
                );
              })}
            </div>
          );
        })}
        {mods.length === 0 && <div className="empty">Chưa có danh sách mod map.</div>}
      </div>

      <div className="stack regex-side">
        <div className="card">
          <div className="card-head">
            <h2>Regex</h2>
            <span className="spacer" />
            <button className="btn small ghost" onClick={() => setConfig(EMPTY)}>
              Bỏ chọn tất cả
            </button>
          </div>
          <div className="threshold-grid">
            <label>
              Quantity ≥
              <input type="number" min={0} placeholder="—" value={config.minQuantity ?? ""} onChange={(e) => setConfig({ ...config, minQuantity: num(e.target.value) })} />%
            </label>
            <label>
              Rarity ≥
              <input type="number" min={0} placeholder="—" value={config.minRarity ?? ""} onChange={(e) => setConfig({ ...config, minRarity: num(e.target.value) })} />%
            </label>
            <label>
              Pack size ≥
              <input type="number" min={0} placeholder="—" value={config.minPackSize ?? ""} onChange={(e) => setConfig({ ...config, minPackSize: num(e.target.value) })} />%
            </label>
          </div>
          {config.want.length > 1 && (
            <div className="row small" style={{ marginTop: 10 }}>
              <span className="muted">Mod cần có:</span>
              <div className="segmented">
                <button className={!config.wantAll ? "active" : ""} onClick={() => setConfig({ ...config, wantAll: false })}>
                  ít nhất 1
                </button>
                <button className={config.wantAll ? "active" : ""} onClick={() => setConfig({ ...config, wantAll: true })}>
                  tất cả
                </button>
              </div>
            </div>
          )}
          <div className="small muted" style={{ margin: "12px 0 6px" }}>
            Tránh {config.avoid.length} mod · cần {config.want.length} mod. Dán vào ô tìm kiếm của stash: map được sáng lên là map chạy được.
          </div>
          <CopyBox text={result?.regex ?? ""} limit={result?.limit ?? 250} />
          {result?.warnings.map((w) => (
            <div key={w} className="small warn" style={{ marginTop: 6 }}>
              {w}
            </div>
          ))}
          <SavePreset disabled={!result?.regex} onSave={(name) => savePreset(name, "map", result!.regex, config)} />
        </div>

        <PresetList presets={presets} onLoad={loadPreset} onDeleted={loadPresets} onAddCustom={(name, regex) => savePreset(name, "custom", regex, null)} />
        <RegexDataCard onUpdated={loadMods} />
      </div>
    </div>
  );
}

function SavePreset({ disabled, onSave }: { disabled: boolean; onSave: (name: string) => Promise<boolean> }) {
  const [name, setName] = useState("");
  return (
    <div className="row" style={{ marginTop: 12 }}>
      <input type="text" placeholder="Tên preset (vd. T16 farm)" value={name} onChange={(e) => setName(e.target.value)} style={{ flex: 1 }} />
      <button className="btn small" disabled={disabled || !name.trim()} onClick={async () => (await onSave(name)) && setName("")}>
        Lưu preset
      </button>
    </div>
  );
}

function PresetList({
  presets,
  onLoad,
  onDeleted,
  onAddCustom,
}: {
  presets: RegexPreset[];
  onLoad: (p: RegexPreset) => void;
  onDeleted: () => void;
  onAddCustom: (name: string, regex: string) => Promise<boolean>;
}) {
  const [adding, setAdding] = useState(false);
  const [name, setName] = useState("");
  const [regex, setRegex] = useState("");
  return (
    <div className="card">
      <div className="card-head">
        <h2>Preset</h2>
        <span className="spacer" />
        <button className="btn small ghost" onClick={() => setAdding(!adding)}>
          {adding ? "Đóng" : "+ Regex tự nhập"}
        </button>
      </div>
      {adding && (
        <div className="stack" style={{ gap: 8, marginBottom: 12 }}>
          <input type="text" placeholder="Tên" value={name} onChange={(e) => setName(e.target.value)} />
          <textarea rows={3} placeholder={'Dán regex, vd. "!ref|regen"'} value={regex} onChange={(e) => setRegex(e.target.value)} />
          <div className="row">
            <span className="spacer" />
            <button
              className="btn small primary"
              disabled={!name.trim() || !regex.trim()}
              onClick={async () => {
                if (await onAddCustom(name, regex.trim())) {
                  setName("");
                  setRegex("");
                  setAdding(false);
                }
              }}
            >
              Lưu
            </button>
          </div>
        </div>
      )}
      {presets.length === 0 && !adding && <div className="muted small">Chưa có preset nào.</div>}
      {presets.map((p) => (
        <div key={p.id} className="preset-row">
          <div className="row" style={{ gap: 8 }}>
            <b>{p.name}</b>
            <span className="badge soft">{p.kind === "map" ? "map" : "tự nhập"}</span>
            <span className="spacer" />
            {p.kind === "map" && (
              <button className="btn small ghost" onClick={() => onLoad(p)} title="Mở lại các mod đã chọn để sửa">
                Mở
              </button>
            )}
            <button
              className="btn small ghost"
              onClick={async () => {
                if (!window.confirm(`Xoá preset "${p.name}"?`)) return;
                await api.deleteRegexPreset(p.id);
                onDeleted();
              }}
            >
              Xoá
            </button>
          </div>
          <CopyBox text={p.regex} />
        </div>
      ))}
    </div>
  );
}

function RegexDataCard({ onUpdated }: { onUpdated: () => void }) {
  const [status, setStatus] = useState<RegexDataStatus | null>(null);
  const [busy, setBusy] = useState(false);
  const toast = useToast();
  const refresh = useCallback(() => api.regexDataStatus().then(setStatus).catch(() => {}), []);
  useEffect(() => {
    refresh();
  }, [refresh]);

  const update = async () => {
    setBusy(true);
    try {
      const r = await api.updateRegexData();
      toast(r.message);
      if (r.changed) onUpdated();
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setBusy(false);
      refresh();
    }
  };

  const reset = async () => {
    if (!window.confirm("Dùng lại danh sách mod đi kèm app?")) return;
    await api.resetRegexData();
    onUpdated();
    refresh();
  };

  const cur = status?.current;
  return (
    <div className="card">
      <div className="card-head">
        <h2>Danh sách mod map</h2>
        <span className="spacer" />
        {status?.isUpdated && (
          <button className="btn small ghost" onClick={reset} disabled={busy}>
            Về dữ liệu gốc
          </button>
        )}
        <button className="btn small" onClick={update} disabled={busy}>
          {busy ? "Đang cập nhật…" : "Cập nhật"}
        </button>
      </div>
      {cur && (
        <div className="small muted">
          {status.modCount} mod, trích từ dữ liệu game ngày {cur.generatedFrom ?? "?"} bởi{" "}
          <a href={`https://github.com/${cur.poeRedux.repo}`} target="_blank" rel="noreferrer">
            PoeRedux
          </a>{" "}
          ({cur.poeRedux.commit.slice(0, 7)}). {status.isUpdated ? `Cập nhật lúc ${formatTime(cur.updatedAt)}.` : "Bản đi kèm app."} Sang league mới thì bấm cập nhật.
        </div>
      )}
      {status?.lastError && !busy && <div className="small down" style={{ marginTop: 6 }}>Lần trước lỗi: {status.lastError}</div>}
    </div>
  );
}
