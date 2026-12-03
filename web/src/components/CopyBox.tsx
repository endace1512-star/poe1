import { useState } from "react";

/** A search string with its length against the game's 250-character limit, and a copy button. */
export function CopyBox({ text, limit = 250 }: { text: string; limit?: number }) {
  const [copied, setCopied] = useState(false);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      // Clipboard API unavailable: fall back to selecting a temporary textarea.
      const t = document.createElement("textarea");
      t.value = text;
      document.body.appendChild(t);
      t.select();
      document.execCommand("copy");
      t.remove();
    }
    setCopied(true);
    window.setTimeout(() => setCopied(false), 1500);
  };
  const over = text.length > limit;
  return (
    <div className="copy-box">
      <code className="copy-text">{text || "—"}</code>
      <div className="copy-actions">
        <span className={`small ${over ? "down" : "faint"}`}>
          {text.length}/{limit}
        </span>
        <button className="btn small primary" onClick={copy} disabled={!text}>
          {copied ? "Đã copy" : "Copy"}
        </button>
      </div>
    </div>
  );
}
