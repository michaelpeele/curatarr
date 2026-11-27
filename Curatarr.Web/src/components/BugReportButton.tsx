import { useState, type CSSProperties, type RefObject } from "react";

export function BugReportButton({
  onClick,
  buttonRef,
}: {
  onClick: () => void;
  buttonRef?: RefObject<HTMLDivElement>;
}) {
  const [hovered, setHovered] = useState(false);

  return (
    <div ref={buttonRef} style={anchorStyle}>
      <button
        type="button"
        title="Report a bug"
        aria-label="Report a bug"
        onClick={onClick}
        onMouseEnter={() => setHovered(true)}
        onMouseLeave={() => setHovered(false)}
        style={{
          ...buttonStyle,
          color: hovered ? "var(--color-primary)" : "var(--text-secondary)",
          borderColor: hovered ? "var(--color-primary)" : "var(--border)",
        }}
      >
        <svg
          width="18"
          height="18"
          viewBox="0 0 16 16"
          fill="currentColor"
          aria-hidden="true"
          focusable="false"
          shapeRendering="crispEdges"
        >
          <rect x="6" y="0" width="1" height="3" />
          <rect x="9" y="0" width="1" height="3" />
          <rect x="5" y="3" width="6" height="1" />
          <rect x="4" y="4" width="8" height="7" />
          <rect x="5" y="11" width="6" height="2" />
          <rect x="6" y="13" width="1" height="1" />
          <rect x="9" y="13" width="1" height="1" />
          <rect x="2" y="5" width="2" height="1" />
          <rect x="1" y="6" width="1" height="2" />
          <rect x="2" y="8" width="2" height="1" />
          <rect x="12" y="5" width="2" height="1" />
          <rect x="14" y="6" width="1" height="2" />
          <rect x="12" y="8" width="2" height="1" />
          <rect x="6" y="2" width="4" height="1" />
        </svg>
      </button>
    </div>
  );
}

const anchorStyle: CSSProperties = {
  display: "flex",
  justifyContent: "flex-end",
  paddingRight: "16px",
};

const buttonStyle: CSSProperties = {
  width: "34px",
  height: "34px",
  display: "inline-flex",
  alignItems: "center",
  justifyContent: "center",
  padding: 0,
  background: "var(--surface-card)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius)",
  color: "var(--text-secondary)",
  cursor: "pointer",
  transition: "color 120ms ease, border-color 120ms ease",
};
