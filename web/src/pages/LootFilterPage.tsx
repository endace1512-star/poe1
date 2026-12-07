import { useCallback, useEffect, useRef, useState } from "react";
import { api, type LootFilterConfig, type LootFilterState } from "../api";
import { useToast } from "../components/Toast";
import { formatTime } from "../format";

const CATEGORIES: { id: string; label: string }[] = [
  { id: "currency", label: "Currency" },
  { id: "fragment", label: "Fragment, Emblem, Splinter" },
  { id: "scarab", label: "Thread / Scarab" },
  { id: "card", label: "Divination Card" },
  { id: "essence", label: "Essence" },
  { id: "delve", label: "Fossil, Resonator" },
  { id: "oil", label: "Oil" },
  { id: "delirium", label: "Delirium Orb" },
  { id: "ancestor", label: "Tattoo, Omen" },
  { id: "runegraft", label: "Runegraft" },
  { id: "expedition", label: "Expedition (Artifact)" },
];

const KIND_LABEL: Record<string, string> = {
  online: "Follow trên trang chủ PoE",
  local: "Trong thư mục filter của game",
  upload: "Đã tải lên tool",
};

export function LootFilterPage() {
  const [state, setState] = useState<LootFilterState | null>(null);
  const [config, setConfig] = useState<LootFilterConfig | null>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<string | null>(null);
  const fileInput = useRef<HTMLInputElement>(null);
  const toast = useToast();

  const load = useCallback(async () => {
    try {
      const s = await api.lootFilter();
      setState(s);
      setConfig((c) => c ?? s.config);
    } catch (e) {
      toast((e as Error).message, "error");
    }
  }, [toast]);

  useEffect(() => {
    load();
  }, [load]);

  // Save edits (debounced) and refresh the preview of what gets hidden.
  const first = useRef(true);
  useEffect(() => {
    if (!config) return;
    if (first.current) {
      first.current = false;
      return;
    }
    const t = window.setTimeout(async () => {
      await api.saveLootFilterConfig(config);
      const s = await api.lootFilter();
      setState(s);
    }, 400);
    return () => window.clearTimeout(t);
  }, [config]);

  if (!state || !config) return <div className="card muted">Đang tải…</div>;

  const set = (patch: Partial<LootFilterConfig>) => setConfig({ ...config, ...patch });
  const soundChoice = (key: string) => config.sounds.find((s) => s.key === key)?.with ?? "keep";
  const setSound = (key: string, value: string) =>
    set({ sounds: [...config.sounds.filter((s) => s.key !== key), ...(value === "keep" ? [] : [{ key, with: value }])] });

  const onFile = async (file: File) => {
    try {
      const text = await file.text();
      const source = await api.uploadLootFilter(file.name, text);
      setConfig({ ...config, source: source.path });
      toast(`Đã nạp ${source.name}`);
      load();
    } catch (e) {
      toast((e as Error).message, "error");
    }
  };

  const generate = async () => {
    setBusy(true);
    try {
      const r = await api.generateLootFilter(config);
      setResult(`Đã ghi ${r.path} — ẩn ${r.hiddenItems} loại item, đổi ${r.soundLines} dòng âm thanh.`);
      toast("Đã tạo filter. Vào game tải lại filter để áp dụng.");
      load();
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setBusy(false);
    }
  };

  const outputFile = state.outputPath.split(/[\\/]/).pop();
  const groups = ["online", "local", "upload"].map((k) => ({ kind: k, items: state.sources.filter((s) => s.kind === k) })).filter((g) => g.items.length > 0);

  return (
    <div className="stack" style={{ maxWidth: 1100 }}>
      {state.error && <div className="notice error">{state.error}</div>}

      <div className="card">
        <div className="card-head">
          <h2>1. Filter gốc</h2>
          <span className="muted small">Lấy layout, màu sắc từ filter bạn đang dùng; tool chỉ thêm phần tuỳ chỉnh.</span>
        </div>
        <div className="row">
          <select value={config.source ?? ""} onChange={(e) => set({ source: e.target.value || null })} style={{ flex: 1, minWidth: 280 }}>
            <option value="">— chọn filter —</option>
            {groups.map((g) => (
              <optgroup key={g.kind} label={KIND_LABEL[g.kind]}>
                {g.items.map((s) => (
                  <option key={s.path} value={s.path}>
                    {s.name}
                  </option>
                ))}
              </optgroup>
            ))}
          </select>
          <button className="btn small" onClick={load}>
            Tải lại danh sách
          </button>
          <button className="btn small" onClick={() => fileInput.current?.click()}>
            Chọn file .filter…
          </button>
          <input
            ref={fileInput}
            type="file"
            accept=".filter,text/plain"
            style={{ display: "none" }}
            onChange={(e) => e.target.files?.[0] && onFile(e.target.files[0])}
          />
        </div>
        {state.source && (
          <p className="small muted" style={{ margin: "8px 0 0" }}>
            {KIND_LABEL[state.source.kind]} · {state.blocks} block · sửa lúc {formatTime(state.source.modified, false)}
          </p>
        )}
        <p className="faint small" style={{ margin: "8px 0 0" }}>
          Thư mục filter: {state.folder} {state.folderExists ? "" : "(không tìm thấy — đặt lại trong Cài đặt)"}. Filter bạn follow trên
          pathofexile.com được game tự tải vào thư mục con OnlineFilters khi bạn vào game. Nếu không thấy trong danh sách, tải file .filter (ví dụ
          từ FilterBlade) rồi bấm "Chọn file .filter…".
        </p>
      </div>

      <div className="card">
        <div className="card-head">
          <h2>2. Ẩn đồ rẻ</h2>
          <label className="check">
            <input type="checkbox" checked={config.hideCheap} onChange={(e) => set({ hideCheap: e.target.checked })} />
            Bật
          </label>
          <label className="row small" style={{ gap: 6 }}>
            ẩn món dưới
            <input type="number" min={0} step="0.5" value={config.minChaos} onChange={(e) => set({ minChaos: Number(e.target.value) || 0 })} />
            chaos
          </label>
          <label className="row small" style={{ gap: 6 }}>
            trừ khi chồng ≥
            <input type="number" min={0} value={config.keepStacksOf || ""} placeholder="—" onChange={(e) => set({ keepStacksOf: Number(e.target.value) || 0 })} />
          </label>
        </div>
        {config.hideCheap && (
          <>
            <div className="checklist" style={{ maxHeight: "none" }}>
              {CATEGORIES.map((c) => (
                <label key={c.id} className="check small">
                  <input
                    type="checkbox"
                    checked={config.categories.includes(c.id)}
                    onChange={(e) => set({ categories: e.target.checked ? [...config.categories, c.id] : config.categories.filter((x) => x !== c.id) })}
                  />
                  {c.label}
                </label>
              ))}
              <label className="check small" title="Filter chỉ phân biệt unique theo base: base bị ẩn khi mọi unique trên base đó đều rẻ">
                <input type="checkbox" checked={config.hideCheapUniques} onChange={(e) => set({ hideCheapUniques: e.target.checked })} />
                Unique (theo base)
              </label>
            </div>
            <label className="small muted" style={{ display: "block", marginTop: 10 }}>
              Luôn hiện (mỗi dòng một tên, ví dụ Chaos Orb):
              <textarea
                rows={2}
                value={config.alwaysShow.join("\n")}
                onChange={(e) => set({ alwaysShow: e.target.value.split("\n") })}
                style={{ marginTop: 4 }}
              />
            </label>
            <div className="small" style={{ marginTop: 10 }}>
              <span className="muted">
                Giá poe.ninja ({state.league}, {formatTime(state.pricesAt, false)}). Món chưa có giá thì không bị ẩn.{" "}
              </span>
              {state.hidden.length === 0 ? (
                <span className="muted">Không có món nào bị ẩn.</span>
              ) : (
                <ul className="plan-list" style={{ marginTop: 6 }}>
                  {state.hidden.map((h) => (
                    <li key={h.category}>
                      <b>{h.label}</b>: ẩn {h.count} loại — {h.examples.join(", ")}
                      {h.count > h.examples.length ? ", …" : ""}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </>
        )}
      </div>

      <div className="card">
        <div className="card-head">
          <h2>3. Âm thanh</h2>
          <span className="muted small">Màu và layout giữ nguyên; chỉ đổi âm thanh của các block dùng âm đó.</span>
        </div>
        {state.sounds.length === 0 ? (
          <div className="muted small">{state.source ? "Filter này không dùng âm thanh nào." : "Chọn filter gốc trước."}</div>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Âm trong filter</th>
                  <th className="num">Số block</th>
                  <th>Dùng cho (ví dụ)</th>
                  <th>Đổi thành</th>
                </tr>
              </thead>
              <tbody>
                {state.sounds.map((s) => (
                  <tr key={s.key}>
                    <td>{s.label}</td>
                    <td className="num dim-cell">{s.blocks}</td>
                    <td className="dim-cell small">{s.examples.join(", ")}</td>
                    <td>
                      <select value={soundChoice(s.key)} onChange={(e) => setSound(s.key, e.target.value)}>
                        <option value="keep">Giữ nguyên</option>
                        {Array.from({ length: 16 }, (_, i) => i + 1).map((n) => (
                          <option key={n} value={String(n)}>
                            Âm số {n}
                          </option>
                        ))}
                        {state.soundFiles.map((f) => (
                          <option key={f} value={`file:${f}`}>
                            File: {f}
                          </option>
                        ))}
                        <option value="mute">Tắt âm</option>
                      </select>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="faint small" style={{ margin: "8px 0 0" }}>
          Muốn dùng âm thanh riêng: chép file .mp3/.wav vào thư mục filter rồi bấm "Tải lại danh sách", file sẽ hiện trong ô "Đổi thành". Âm số 1–16 là âm có sẵn
          của game.
        </p>
      </div>

      <div className="card">
        <div className="card-head">
          <h2>4. Tạo filter</h2>
        </div>
        <div className="row">
          <label className="row small" style={{ gap: 6 }}>
            Tên file
            <input type="text" value={config.outputName} onChange={(e) => set({ outputName: e.target.value })} />
            .filter
          </label>
          <label className="check small">
            <input type="checkbox" checked={config.autoRegenerate} onChange={(e) => set({ autoRegenerate: e.target.checked })} />
            Tự tạo lại mỗi khi giá cập nhật
          </label>
          <span className="spacer" />
          <a className="btn small ghost" href="/api/lootfilter/download">
            Tải file về
          </a>
          <button className="btn primary" onClick={generate} disabled={busy || !config.source}>
            {busy ? "Đang tạo…" : "Tạo filter"}
          </button>
        </div>
        {result && <div className="notice ok" style={{ marginTop: 10 }}>{result}</div>}
        {state.lastGenerated && !result && <p className="faint small">Lần tạo gần nhất: {formatTime(state.lastGenerated)}</p>}
        <ol className="plan-list" style={{ marginTop: 10 }}>
          <li>
            Trong game: <b>Options → Game → Item Filter</b>, chọn <b>{outputFile?.replace(/\.filter$/, "")}</b>.
          </li>
          <li>Mỗi lần tạo lại filter: bấm nút tải lại (↻) cạnh ô Item Filter để game đọc bản mới.</li>
          <li>Filter gốc không bị sửa; muốn quay lại thì chọn lại filter gốc trong game.</li>
        </ol>
      </div>
    </div>
  );
}
