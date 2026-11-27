import { useEffect, useState } from "react";
import { api, type MetadataProviderOrder } from "../api/client";

const headingStyle: React.CSSProperties = {
  fontFamily: "var(--font-heading)",
  fontSize: "20px",
  color: "var(--text-primary)",
  margin: "0 0 16px",
};

const cardStyle: React.CSSProperties = {
  background: "var(--surface-card)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius)",
  padding: "16px",
};

const labelStyle: React.CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "12px",
  fontWeight: 600,
  color: "var(--text-muted)",
  letterSpacing: "0.5px",
  textTransform: "uppercase",
};

const buttonStyle: React.CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "13px",
  padding: "6px 14px",
  borderRadius: "var(--radius)",
  border: "1px solid var(--color-primary)",
  background: "var(--color-primary)",
  color: "var(--text-on-accent)",
  cursor: "pointer",
};

const quietButtonStyle: React.CSSProperties = {
  ...buttonStyle,
  border: "1px solid var(--border)",
  background: "transparent",
  color: "var(--text-primary)",
  padding: "2px 8px",
};

const rowStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  justifyContent: "space-between",
  gap: "12px",
  padding: "10px 0",
  borderBottom: "1px solid var(--border)",
};

const badgeStyle: React.CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "11px",
  borderRadius: "var(--radius)",
  border: "1px solid var(--border)",
  padding: "2px 8px",
  color: "var(--text-muted)",
};

/** Settings page for provider priority. Provider ids come from the API. */
export function MetadataProvidersPage() {
  const [order, setOrder] = useState<string[]>([]);
  const [savedOrder, setSavedOrder] = useState<string[]>([]);
  const [providers, setProviders] = useState<MetadataProviderOrder["providers"]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    api.getMetadataProviderOrder()
      .then((data) => {
        if (!active) return;
        setOrder(data.order);
        setSavedOrder(data.order);
        setProviders(data.providers);
        setError(null);
      })
      .catch((err) => { if (active) setError((err as Error).message); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  const dirty = order.length !== savedOrder.length ||
    order.some((id, index) => id !== savedOrder[index]);

  async function handleSave() {
    setSaving(true);
    setError(null);
    setMessage(null);
    try {
      const data = await api.saveMetadataProviderOrder(order);
      setOrder(data.order);
      setSavedOrder(data.order);
      setProviders(data.providers);
      setMessage("Provider order saved.");
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setSaving(false);
    }
  }

  function handleMove(index: number, delta: number) {
    const target = index + delta;
    if (target < 0 || target >= order.length) return;
    const next = [...order];
    [next[index], next[target]] = [next[target], next[index]];
    setOrder(next);
    setMessage(null);
  }

  return (
    <div style={{ maxWidth: "680px" }}>
      <h2 style={headingStyle}>Metadata Providers</h2>
      <div style={cardStyle}>
        <div style={{ ...labelStyle, marginBottom: "8px" }}>Priority order</div>
        <p style={{ fontFamily: "var(--font-body)", fontSize: "13px", color: "var(--text-muted)", margin: "0 0 12px" }}>
          Providers are tried in this order when resolving titles. Unconfigured providers stay in the list but are skipped during lookup.
        </p>
        {loading && <div style={{ fontFamily: "var(--font-body)", fontSize: "13px", color: "var(--text-muted)" }}>Loading…</div>}
        {!loading && order.map((id, index) => {
          const provider = providers.find((p) => p.id === id);
          const displayName = provider?.displayName ?? id;
          return (
            <div key={id} style={rowStyle}>
              <div style={{ display: "flex", alignItems: "center", gap: "10px" }}>
                <span style={{ fontFamily: "var(--font-body)", fontSize: "13px", color: "var(--text-primary)" }}>
                  {index + 1}. {displayName}
                </span>
                <span style={badgeStyle}>
                  {provider?.configured ? "Configured" : "Needs credentials"}
                </span>
              </div>
              <div style={{ display: "flex", gap: "4px" }}>
                <button
                  type="button"
                  onClick={() => handleMove(index, -1)}
                  disabled={saving || index === 0}
                  title={`Move ${displayName} earlier`}
                  aria-label={`Move ${displayName} earlier`}
                  style={quietButtonStyle}
                >
                  ↑
                </button>
                <button
                  type="button"
                  onClick={() => handleMove(index, 1)}
                  disabled={saving || index === order.length - 1}
                  title={`Move ${displayName} later`}
                  aria-label={`Move ${displayName} later`}
                  style={quietButtonStyle}
                >
                  ↓
                </button>
              </div>
            </div>
          );
        })}
        {error && <div style={{ fontFamily: "var(--font-body)", fontSize: "13px", color: "var(--color-danger)", marginTop: "12px" }}>{error}</div>}
        {message && <div style={{ fontFamily: "var(--font-body)", fontSize: "13px", color: "var(--text-primary)", marginTop: "12px" }}>{message}</div>}
        <div style={{ display: "flex", justifyContent: "flex-end", marginTop: "16px" }}>
          <button type="button" onClick={handleSave} disabled={saving || !dirty} style={{ ...buttonStyle, opacity: saving || !dirty ? 0.6 : 1, cursor: saving || !dirty ? "default" : "pointer" }}>
            {saving ? "Saving…" : "Save"}
          </button>
        </div>
      </div>
    </div>
  );
}
