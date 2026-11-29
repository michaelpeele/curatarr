import { useEffect, useMemo, useRef, useState } from "react";
import {
  api,
  LibraryFacets,
  LibraryRule,
  MediaKind,
  RuleAction,
  RuleClauseInput,
  RuleCombinator,
  RuleField,
  RuleOperator,
  RulePreview,
} from "../api/client";
import { useToast } from "../context/ToastContext";
import { genreName } from "../lib/genres";
import type { StoredRuleDraft } from "../lib/ruleDraft";
import { RuleValuePicker } from "./RuleValuePicker";

const inputStyle: React.CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "12px",
  padding: "5px 7px",
  borderRadius: "var(--radius)",
  border: "1px solid var(--border)",
  background: "var(--surface-card)",
  color: "var(--text-primary)",
};
const buttonStyle: React.CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "12px",
  padding: "5px 10px",
  borderRadius: "var(--radius)",
  border: "1px solid var(--color-primary)",
  background: "var(--color-primary)",
  color: "var(--text-on-accent)",
  cursor: "pointer",
};
const quietButton: React.CSSProperties = {
  ...buttonStyle,
  border: "1px solid var(--border)",
  background: "transparent",
  color: "var(--text-primary)",
};

interface ClauseDraft {
  field: string;
  operator: RuleOperator;
  values: string[];
}

interface RuleDisplay {
  key: string;
  clauses: LibraryRule[];
  combinator: RuleCombinator;
  action: RuleAction;
  priority: number;
  enabled: boolean;
}

const emptyDraft: ClauseDraft = { field: "", operator: "in", values: [] };

function valueLabel(field: string, value: string): string {
  if (field === "genre") {
    const id = Number(value);
    return Number.isFinite(id) ? genreName(id) : value;
  }
  return value;
}

function splitValues(value: string): string[] {
  return value.split(/[,\|]/).map((token) => token.trim()).filter(Boolean);
}

function clauseText(field: string, operator: string, value: string): string {
  const values = splitValues(value).map((token) => valueLabel(field, token));
  return `${field} ${operator} ${values.join(", ")}`;
}

function draftText(part: ClauseDraft): string {
  return clauseText(part.field, part.operator, part.values.join(","));
}

function fieldLabel(field: string, fields: RuleField[]): string {
  return fields.find((f) => f.value === field)?.label ?? field;
}

/**
 * Per-library automatic rules panel. Fields/operators come from the shared
 * backend registry (/api/library-fields), so adding a grid filter later needs
 * no changes here. A rule is one or more clauses joined by AND/OR; the values
 * inside a clause are OR'ed. Preview never writes; Apply asks for confirmation
 * and reminds the user that Sync is still required for removals on disk.
 */
export function LibraryRulesPanel({
  libraryId,
  mediaType,
  canEdit,
  prefill,
  onPrefillConsumed,
}: {
  libraryId: string;
  mediaType: MediaKind;
  canEdit: boolean;
  /** Grid filters handed over by "Save as rule"; consumed once on mount. */
  prefill?: StoredRuleDraft | null;
  onPrefillConsumed?: () => void;
}) {
  const { showToast } = useToast();
  const [fields, setFields] = useState<RuleField[]>([]);
  const [rules, setRules] = useState<LibraryRule[]>([]);
  const [facets, setFacets] = useState<LibraryFacets | null>(null);
  const [draft, setDraft] = useState<ClauseDraft>(emptyDraft);
  const [parts, setParts] = useState<ClauseDraft[]>([]);
  const [combinator, setCombinator] = useState<RuleCombinator>("and");
  const [action, setAction] = useState<RuleAction>("approve");
  const [error, setError] = useState<string | null>(null);
  const [preview, setPreview] = useState<RulePreview | null>(null);
  const [busy, setBusy] = useState(false);
  const [previewing, setPreviewing] = useState(false);
  const [previewKind, setPreviewKind] = useState<"saved" | "draft">("saved");
  const [notice, setNotice] = useState<string | null>(null);
  const previewRef = useRef<HTMLDivElement | null>(null);

  function refresh() {
    api.listRules(libraryId).then(setRules).catch((e) => setError(e.message));
  }

  useEffect(() => {
    setError(null);
    setPreview(null);
    setPreviewKind("saved");
    setNotice(null);
    setDraft(emptyDraft);
    setParts([]);
    // A draft handed over from the grid arrives already staged, never saved.
    if (prefill) {
      setParts(prefill.parts);
      setCombinator(prefill.combinator);
      setAction(prefill.action);
      setPreviewKind("draft");
      onPrefillConsumed?.();
    }
    api.listRuleFields().then(setFields).catch((e) => setError(e.message));
    api.listLibraryFacets({ libraryId, mediaType, view: "all" })
      .then(setFacets)
      .catch(() => setFacets(null));
    refresh();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [libraryId]);

  // Only fields that apply to this library's media type (e.g. no Network on
  // a Movie library). The registry is the single source of truth.
  const usableFields = fields.filter((f) => f.mediaTypes.includes(mediaType));
  const selected = usableFields.find((f) => f.value === draft.field);
  const allowMultiple = selected
    ? !(selected.kind === "number" && draft.operator !== "in")
    : true;

  // One row per user-facing rule: clauses share a groupId, and a legacy row
  // without one is a complete single-clause rule.
  const groups = useMemo<RuleDisplay[]>(() => {
    const sorted = [...rules].sort((a, b) => a.priority - b.priority || a.id.localeCompare(b.id));
    const byKey = new Map<string, LibraryRule[]>();
    for (const rule of sorted) {
      const key = rule.groupId ?? rule.id;
      const list = byKey.get(key) ?? [];
      list.push(rule);
      byKey.set(key, list);
    }
    return [...byKey.entries()]
      .map(([key, clauses]) => ({
        key,
        clauses,
        combinator: clauses[0].combinator ?? "and",
        action: clauses[0].action,
        priority: clauses[0].priority,
        enabled: clauses[0].enabled,
      }))
      .sort((a, b) => a.priority - b.priority || a.key.localeCompare(b.key));
  }, [rules]);

  function chooseField(next: string) {
    const def = usableFields.find((f) => f.value === next);
    const operator = def
      ? (def.operators.includes("in" as RuleOperator) ? "in" as RuleOperator : def.operators[0])
      : "in" as RuleOperator;
    setDraft({ field: next, operator, values: [] });
  }

  function chooseOperator(next: RuleOperator) {
    setDraft((current) => ({
      ...current,
      operator: next,
      // Comparisons take one value; keep the latest chip so the request is valid.
      values: next !== "in" && current.values.length > 1 ? [current.values[current.values.length - 1]] : current.values,
    }));
  }

  function addPart() {
    setError(null);
    if (!selected) { setError("Choose a field first."); return; }
    if (draft.values.length === 0) { setError(`Choose at least one ${selected.label.toLowerCase()} value.`); return; }
    setParts((current) => [...current, draft]);
    setDraft({ field: "", operator: "in", values: [] });
  }

  function removePart(index: number) {
    setParts((current) => current.filter((_, i) => i !== index));
  }

  async function addRule() {
    const staged = (draft.field && draft.values.length > 0) ? [...parts, draft] : parts;
    if (staged.length === 0) { setError("Add at least one part before saving the rule."); return; }
    setError(null);
    setBusy(true);
    try {
      const clauses: RuleClauseInput[] = staged.map((part) => ({
        field: part.field,
        operator: part.operator,
        value: part.values.join(","),
      }));
      await api.createRuleGroup(libraryId, {
        clauses,
        combinator,
        action,
        priority: groups.length,
        enabled: true,
      });
      setParts([]);
      setDraft(emptyDraft);
      setAction("approve");
      setPreview(null);
      refresh();
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  function groupTarget(group: RuleDisplay) {
    return group.clauses[0].groupId
      ? { groupId: group.clauses[0].groupId }
      : { id: group.clauses[0].id };
  }

  async function handleToggle(group: RuleDisplay) {
    try {
      await api.updateRuleSettings(libraryId, { ...groupTarget(group), enabled: !group.enabled });
      setPreview(null);
      refresh();
    } catch (err) {
      setError((err as Error).message);
    }
  }

  async function handleDelete(group: RuleDisplay) {
    const label = group.clauses
      .map((clause) => clauseText(fieldLabel(clause.field, fields), clause.operator, clause.value))
      .join(` ${group.combinator.toUpperCase()} `);
    if (!confirm(`Delete rule: ${label} → ${group.action}?`)) return;
    try {
      await api.deleteRuleGroup(libraryId, groupTarget(group));
      setPreview(null);
      refresh();
    } catch (err) {
      setError((err as Error).message);
    }
  }

  async function handleMove(index: number, delta: number) {
    const target = index + delta;
    if (target < 0 || target >= groups.length) return;
    const ordered = [...groups];
    [ordered[index], ordered[target]] = [ordered[target], ordered[index]];
    try {
      // Reassign contiguous priorities so later rules reliably override earlier ones.
      await Promise.all(ordered.map((group, i) =>
        api.updateRuleSettings(libraryId, { ...groupTarget(group), priority: i })
      ));
      setPreview(null);
      refresh();
    } catch (err) {
      setError((err as Error).message);
    }
  }

  // A preview always runs the rule the user is looking at: the staged draft
  // when there is one, otherwise the saved rules. This is why Preview stays
  // clickable with an empty library -- it explains what is missing instead of
  // doing nothing.
  function stagedParts(): ClauseDraft[] {
    return draft.field && draft.values.length > 0 ? [...parts, draft] : parts;
  }

  async function handlePreview() {
    setError(null);
    setNotice(null);
    const staged = stagedParts();
    if (staged.length === 0 && groups.length === 0) {
      setNotice(
        "Nothing to preview yet. Pick a field and value above, then Preview runs that draft — " +
        "or click Add rule to save it for Apply."
      );
      return;
    }

    setBusy(true);
    setPreviewing(true);
    try {
      if (staged.length > 0) {
        setPreview(await api.previewRules(libraryId, {
          clauses: staged.map((part) => ({
            field: part.field,
            operator: part.operator,
            value: part.values.join(","),
          })),
          combinator,
          action,
        }));
        setPreviewKind("draft");
      } else {
        setPreview(await api.previewRules(libraryId));
        setPreviewKind("saved");
      }
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setPreviewing(false);
      setBusy(false);
    }
  }

  // The panel can be taller than the viewport; bring a fresh result into view.
  useEffect(() => {
    if (!preview) return;
    previewRef.current?.scrollIntoView({ behavior: "smooth", block: "nearest" });
  }, [preview]);

  async function handleApply() {
    if (!confirm(
      "Apply these rules and change approval/hide state now?\n\n" +
      "Physical removals from the library happen on the next Sync — " +
      "you must press Sync afterwards for removals to take effect on disk and in Plex."
    )) return;
    setError(null);
    setBusy(true);
    try {
      const result = await api.applyRules(libraryId);
      showToast(
        `Rules applied: ${result.approved} approved, ${result.hidden} hidden, ` +
        `${result.unapproved} unapproved, ${result.unhidden} unhidden. Sync is still required for removals.`,
        "warning"
      );
      setPreview(null);
      refresh();
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div style={{ background: "var(--surface-raised)", borderRadius: "var(--radius)", padding: "10px 12px", fontSize: "12px" }}>
      <p style={{ margin: "0 0 8px", color: "var(--text-secondary)" }}>
        Rules write the same approvals and hidden markers as manual curation. Manual decisions always
        win; later rules override earlier ones. A rule can combine several parts with AND or OR, and
        picking several values in one part matches any of them. Applying a rule never syncs links —
        press Sync afterwards for library removals to take effect on disk.
      </p>

      {groups.length > 0 && (
        <table style={{ width: "100%", borderCollapse: "collapse", marginBottom: "0.5rem" }}>
          <thead>
            <tr style={{ textAlign: "left", color: "var(--text-muted)" }}>
              <th style={{ padding: "4px" }}>#</th>
              <th style={{ padding: "4px" }}>Rule</th>
              <th style={{ padding: "4px" }}>Action</th>
              <th style={{ padding: "4px" }}>On</th>
              <th style={{ padding: "4px" }}></th>
            </tr>
          </thead>
          <tbody>
            {groups.map((group, index) => (
              <tr key={group.key} style={{ borderTop: "1px solid var(--border)" }}>
                <td style={{ padding: "4px", color: "var(--text-muted)" }}>{index + 1}</td>
                <td style={{ padding: "4px", color: "var(--text-primary)" }}>
                  {group.clauses.map((clause, clauseIndex) => (
                    <span key={clause.id}>
                      {clauseIndex > 0 && (
                        <strong style={{ color: "var(--color-primary)" }}>
                          {" "}{group.combinator.toUpperCase()}{" "}
                        </strong>
                      )}
                      {fieldLabel(clause.field, fields)}{" "}
                      <span style={{ color: "var(--text-secondary)" }}>{clause.operator}</span>{" "}
                      <strong>
                        {splitValues(clause.value).map((token) => valueLabel(clause.field, token)).join(", ")}
                      </strong>
                    </span>
                  ))}
                </td>
                <td style={{ padding: "4px", color: group.action === "hide" ? "var(--color-danger)" : "var(--color-success)" }}>
                  {group.action}
                </td>
                <td style={{ padding: "4px" }}>
                  <input
                    type="checkbox"
                    checked={group.enabled}
                    disabled={!canEdit}
                    onChange={() => handleToggle(group)}
                    aria-label={`Enable rule ${index + 1}`}
                  />
                </td>
                <td style={{ padding: "4px", whiteSpace: "nowrap" }}>
                  {canEdit && (
                    <>
                      <button onClick={() => handleMove(index, -1)} disabled={index === 0} style={{ ...quietButton, padding: "2px 6px" }} title="Move earlier">↑</button>{" "}
                      <button onClick={() => handleMove(index, 1)} disabled={index === groups.length - 1} style={{ ...quietButton, padding: "2px 6px" }} title="Move later">↓</button>{" "}
                      <button onClick={() => handleDelete(group)} style={{ ...quietButton, padding: "2px 6px" }} title="Delete rule">✕</button>
                    </>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {groups.length === 0 && <p style={{ color: "var(--text-muted)" }}>No rules yet for this library.</p>}

      {canEdit && (
        <div style={{ borderTop: "1px solid var(--border)", paddingTop: "0.5rem", marginTop: "0.5rem" }}>
          {parts.length > 0 && (
            <div style={{ marginBottom: "0.5rem" }}>
              <span style={{ color: "var(--text-secondary)" }}>
                Rule being built ({combinator.toUpperCase()}):
              </span>
              <div style={{ display: "flex", flexWrap: "wrap", gap: "4px", marginTop: "4px" }}>
                {parts.map((part, index) => (
                  <span
                    key={`${index}-${part.field}-${part.values.join(",")}`}
                    style={{
                      display: "inline-flex", alignItems: "center", gap: "4px",
                      padding: "2px 7px", borderRadius: "999px",
                      border: "1px solid var(--border)", background: "var(--surface-card)",
                      fontSize: "11px",
                    }}
                  >
                    {draftText(part)}
                    <button
                      type="button"
                      onClick={() => removePart(index)}
                      aria-label={`Remove part ${index + 1}`}
                      style={{ border: "none", background: "transparent", color: "var(--text-secondary)", cursor: "pointer", padding: 0 }}
                    >
                      ×
                    </button>
                  </span>
                ))}
              </div>
            </div>
          )}

          <form
            onSubmit={(e) => { e.preventDefault(); addPart(); }}
            style={{ display: "flex", gap: "0.4rem", flexWrap: "wrap", alignItems: "flex-end" }}
          >
            <label style={{ display: "flex", flexDirection: "column", gap: "2px" }}>
              <span style={{ color: "var(--text-secondary)" }}>Field</span>
              <select value={draft.field} onChange={(e) => chooseField(e.target.value)} style={inputStyle} required>
                <option value="">Select…</option>
                {usableFields.map((f) => <option key={f.value} value={f.value}>{f.label}</option>)}
              </select>
            </label>
            <label style={{ display: "flex", flexDirection: "column", gap: "2px" }}>
              <span style={{ color: "var(--text-secondary)" }}>Operator</span>
              <select
                value={draft.operator}
                onChange={(e) => chooseOperator(e.target.value as RuleOperator)}
                style={inputStyle}
                disabled={!selected}
              >
                {(selected?.operators ?? []).map((op) => <option key={op} value={op}>{op}</option>)}
              </select>
            </label>
            {selected && (
              <RuleValuePicker
                key={`${selected.value}-${draft.operator}`}
                libraryId={libraryId}
                mediaType={mediaType}
                field={selected}
                facets={facets}
                values={draft.values}
                onChange={(values) => setDraft((current) => ({ ...current, values }))}
                allowMultiple={allowMultiple}
              />
            )}
            <button type="submit" disabled={!selected} style={quietButton}>Add part</button>
          </form>

          <div style={{ display: "flex", gap: "0.5rem", flexWrap: "wrap", alignItems: "flex-end", marginTop: "0.5rem" }}>
            <label style={{ display: "flex", flexDirection: "column", gap: "2px" }}>
              <span style={{ color: "var(--text-secondary)" }}>Combine parts with</span>
              <select
                value={combinator}
                onChange={(e) => setCombinator(e.target.value as RuleCombinator)}
                style={inputStyle}
                title="AND: every part must match. OR: any part may match."
              >
                <option value="and">AND</option>
                <option value="or">OR</option>
              </select>
            </label>
            <label style={{ display: "flex", flexDirection: "column", gap: "2px" }}>
              <span style={{ color: "var(--text-secondary)" }}>Action</span>
              <select value={action} onChange={(e) => setAction(e.target.value as RuleAction)} style={inputStyle}>
                <option value="approve">approve</option>
                <option value="hide">hide</option>
              </select>
            </label>
            <button type="button" onClick={addRule} disabled={busy || (parts.length === 0 && draft.values.length === 0)} style={buttonStyle}>
              Add rule
            </button>
            {(parts.length > 0 || draft.field) && (
              <button
                type="button"
                onClick={() => { setParts([]); setDraft(emptyDraft); setError(null); }}
                style={quietButton}
              >
                Clear
              </button>
            )}
          </div>
        </div>
      )}

      <div style={{ display: "flex", gap: "0.5rem", marginTop: "0.75rem", alignItems: "center", flexWrap: "wrap" }}>
        <button
          onClick={handlePreview}
          disabled={busy}
          title="Dry run the rule being built, or the saved rules when there is no draft"
          style={quietButton}
        >
          {previewing ? "Previewing…" : "Preview"}
        </button>
        {canEdit && <button onClick={handleApply} disabled={busy || groups.length === 0} style={buttonStyle}>Apply…</button>}
        <span style={{ color: "var(--text-muted)" }}>
          {groups.length === 0 && stagedParts().length === 0
            ? "Preview needs a rule: build a part above and click Preview, or Add rule to save it."
            : groups.length === 0
              ? "Preview runs the rule being built. Add rule saves it so Apply can use it."
              : "Preview is a dry run — nothing is changed."}
        </span>
      </div>

      {preview && (
        <div ref={previewRef} style={{ marginTop: "0.5rem", padding: "8px", border: "1px solid var(--border)", borderRadius: "var(--radius)" }}>
          <strong style={{ color: "var(--text-primary)" }}>
            {previewKind === "draft" ? "Draft dry run" : "Dry run"}:{" "}
            {preview.toApprove} to approve, {preview.toHide} to hide
          </strong>
          {preview.matched > 0 && (
            <p style={{ margin: "4px 0 0", color: "var(--text-secondary)" }}>
              Matched {preview.matched} titles: {preview.settled} already in that state,{" "}
              {preview.blockedByManual} blocked by manual decisions (those always win).
            </p>
          )}
          {preview.matched === 0 && (
            <p style={{ margin: "4px 0 0", color: "var(--text-secondary)" }}>
              {previewKind === "draft"
                ? "No titles in this library match this draft — Cast and Director only match names that exist in this library's metadata."
                : "No titles match these rules yet."}
            </p>
          )}
          {preview.samples.length > 0 && (
            <p style={{ margin: "4px 0 0", color: "var(--text-secondary)" }}>
              Samples: {preview.samples.join(", ")}
            </p>
          )}
          <p style={{ margin: "4px 0 0", color: "var(--text-muted)" }}>
            Preview changes nothing. Apply still requires a separate Sync for removals.
          </p>
        </div>
      )}
      {notice && <p style={{ color: "var(--color-warning)", fontSize: "12px", marginTop: "6px" }}>{notice}</p>}
      {error && <p style={{ color: "var(--color-danger)", fontSize: "12px", marginTop: "6px" }}>{error}</p>}

      {previewing && (
        <div
          role="status"
          aria-live="polite"
          style={{
            position: "fixed", inset: 0, zIndex: 1000, background: "rgba(0,0,0,0.45)",
            display: "flex", alignItems: "center", justifyContent: "center", padding: "1rem",
          }}
        >
          <div
            style={{
              background: "var(--surface-raised)", border: "1px solid var(--border)",
              borderRadius: "var(--radius)", padding: "18px 22px", maxWidth: "360px",
              textAlign: "center", color: "var(--text-primary)",
            }}
          >
            <div style={{ fontSize: "22px", marginBottom: "6px" }}>⏳</div>
            <strong style={{ fontSize: "13px" }}>Dry-running rules…</strong>
            <p style={{ margin: "6px 0 0", fontSize: "12px", color: "var(--text-secondary)" }}>
              Checking every title in this library. Large libraries take a few seconds; nothing is being changed.
            </p>
          </div>
        </div>
      )}
    </div>
  );
}
