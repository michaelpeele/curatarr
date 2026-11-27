import { useEffect, useRef, useState, type CSSProperties, type FormEvent, type RefObject } from "react";
import { api } from "../api/client";
import { useToast } from "../context/ToastContext";
import { captureBugScreenshot } from "../lib/bugCapture";
import { PAGE_LABELS } from "./Sidebar";

const MAX_DETAILS_LENGTH = 4000;

export function BugReportPanel({
  currentPage,
  onClose,
  buttonRef,
}: {
  currentPage: string;
  onClose: () => void;
  buttonRef?: RefObject<HTMLDivElement>;
}) {
  const panelRef = useRef<HTMLDivElement>(null);
  const { showToast } = useToast();
  const [page, setPage] = useState(PAGE_LABELS.includes(currentPage) ? currentPage : PAGE_LABELS[0]);
  const [details, setDetails] = useState("");
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    const onMouseDown = (event: MouseEvent) => {
      const target = event.target as Node | null;
      if (!target) return;
      if (panelRef.current?.contains(target)) return;
      if (buttonRef?.current?.contains(target)) return;
      onClose();
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") onClose();
    };
    document.addEventListener("mousedown", onMouseDown);
    document.addEventListener("keydown", onKeyDown);
    return () => {
      document.removeEventListener("mousedown", onMouseDown);
      document.removeEventListener("keydown", onKeyDown);
    };
  }, [buttonRef, onClose]);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed = details.trim();
    if (!trimmed) return;

    setSubmitting(true);
    const screenshot = await captureBugScreenshot();
    const reportDetails = screenshot ? trimmed : `screenshot unavailable\n${trimmed}`.slice(0, MAX_DETAILS_LENGTH);

    try {
      await api.submitBugReport({
        page,
        details: reportDetails,
        screenshot: screenshot ?? undefined,
        capturedAt: new Date().toISOString(),
      });
      showToast("Bug report sent.", "success");
      onClose();
    } catch (error) {
      const message = error instanceof Error ? error.message : "Could not send bug report.";
      showToast(message, "error");
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <div ref={panelRef} style={panelStyle} role="dialog" aria-label="Report a bug">
      <h2 style={headingStyle}>Report a bug</h2>
      <form onSubmit={handleSubmit}>
        <label style={fieldStyle}>
          <span style={labelStyle}>Page</span>
          <select style={inputStyle} value={page} onChange={(event) => setPage(event.target.value)}>
            {PAGE_LABELS.map((label) => (
              <option key={label} value={label}>
                {label}
              </option>
            ))}
          </select>
        </label>
        <label style={fieldStyle}>
          <span style={labelStyle}>Details</span>
          <textarea
            style={{ ...inputStyle, minHeight: "120px", resize: "vertical" }}
            value={details}
            maxLength={MAX_DETAILS_LENGTH}
            required
            onChange={(event) => setDetails(event.target.value)}
          />
        </label>
        <div style={actionsStyle}>
          <button type="button" style={secondaryButtonStyle} onClick={onClose}>
            Cancel
          </button>
          <button
            type="submit"
            style={{ ...primaryButtonStyle, opacity: submitting || !details.trim() ? 0.6 : 1 }}
            disabled={submitting || !details.trim()}
          >
            {submitting ? "Sending..." : "Send report"}
          </button>
        </div>
      </form>
    </div>
  );
}

const panelStyle: CSSProperties = {
  position: "fixed",
  top: "58px",
  right: "16px",
  zIndex: 1000,
  width: "min(420px, calc(100vw - 32px))",
  padding: "16px",
  background: "var(--surface-card)",
  border: "1px solid var(--border-strong)",
  borderRadius: "var(--radius-card)",
  boxShadow: "0 12px 32px rgba(0, 0, 0, 0.28)",
  color: "var(--text-primary)",
  fontFamily: "var(--font-body)",
};

const headingStyle: CSSProperties = {
  margin: "0 0 14px",
  fontSize: "18px",
  fontWeight: 600,
};

const fieldStyle: CSSProperties = {
  display: "block",
  marginBottom: "12px",
};

const labelStyle: CSSProperties = {
  display: "block",
  marginBottom: "6px",
  color: "var(--text-secondary)",
  fontSize: "13px",
};

const inputStyle: CSSProperties = {
  width: "100%",
  boxSizing: "border-box",
  fontFamily: "var(--font-body)",
  fontSize: "14px",
  padding: "8px 10px",
  borderRadius: "var(--radius)",
  border: "1px solid var(--border)",
  background: "var(--surface-raised)",
  color: "var(--text-primary)",
};

const actionsStyle: CSSProperties = {
  display: "flex",
  justifyContent: "flex-end",
  gap: "8px",
  marginTop: "16px",
};

const baseButtonStyle: CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "14px",
  padding: "8px 14px",
  borderRadius: "var(--radius)",
  cursor: "pointer",
};

const secondaryButtonStyle: CSSProperties = {
  ...baseButtonStyle,
  background: "var(--surface-raised)",
  border: "1px solid var(--border)",
  color: "var(--text-secondary)",
};

const primaryButtonStyle: CSSProperties = {
  ...baseButtonStyle,
  background: "var(--color-primary)",
  border: "1px solid var(--color-primary)",
  color: "var(--text-on-accent)",
};
