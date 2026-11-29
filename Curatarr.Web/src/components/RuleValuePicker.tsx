import { useEffect, useState } from "react";
import { api, LibraryFacets, RuleField } from "../api/client";
import { genreAllowedFor, genreName } from "../lib/genres";

const inputStyle: React.CSSProperties = {
  fontFamily: "var(--font-body)",
  fontSize: "12px",
  padding: "5px 7px",
  borderRadius: "var(--radius)",
  border: "1px solid var(--border)",
  background: "var(--surface-card)",
  color: "var(--text-primary)",
};

const chipStyle: React.CSSProperties = {
  display: "inline-flex",
  alignItems: "center",
  gap: "4px",
  padding: "2px 7px",
  borderRadius: "999px",
  border: "1px solid var(--border)",
  background: "var(--surface-card)",
  color: "var(--text-primary)",
  fontSize: "11px",
  lineHeight: "18px",
  maxWidth: "100%",
};

const chipButtonStyle: React.CSSProperties = {
  border: "none",
  background: "transparent",
  color: "var(--text-secondary)",
  cursor: "pointer",
  fontSize: "12px",
  lineHeight: "12px",
  padding: 0,
};

// Only these fields get search-as-you-type; the backend rejects the rest.
const SEARCH_FIELDS = new Set(["cast", "director", "studio", "network"]);

/** 1.5s of quiet typing before asking the server for library values. */
export const SEARCH_DEBOUNCE_MS = 1500;

/** Ratings are option-based but come from the library; keep a fallback list. */
const RATING_FALLBACK = [
  "G", "PG", "PG-13", "R", "NC-17", "NR", "Unrated",
  "TV-Y", "TV-Y7", "TV-Y7-FV", "TV-G", "TV-PG", "TV-14", "TV-MA",
];

interface PickerOption {
  value: string;
  label: string;
}

/**
 * Value control for one rule clause. Option fields (genre, rating, media type)
 * offer click-to-add choices; cast/director/studio/network search real library
 * values after a 1.5s pause. Every selection renders as a chip with an x so a
 * misclick is one click to undo, and Enter always adds the typed text.
 */
export function RuleValuePicker({
  libraryId,
  mediaType,
  field,
  facets,
  values,
  onChange,
  allowMultiple,
  disabled,
}: {
  libraryId: string;
  mediaType: string;
  field: RuleField;
  facets: LibraryFacets | null;
  values: string[];
  onChange: (values: string[]) => void;
  allowMultiple: boolean;
  disabled?: boolean;
}) {
  const isSearch = SEARCH_FIELDS.has(field.value);
  const [query, setQuery] = useState("");
  const [suggestions, setSuggestions] = useState<string[]>([]);
  const [searching, setSearching] = useState(false);
  // The query whose result is on screen, so an empty list can say so instead
  // of looking like nothing happened.
  const [searchedQuery, setSearchedQuery] = useState("");

  const options: PickerOption[] = (() => {
    if (field.value === "genre") {
      // Facets arrive in TMDB id order; the picker reads alphabetically.
      return (facets?.genres ?? [])
        .filter((g) => genreAllowedFor(mediaType, g.id))
        .map((g) => ({ id: g.id, name: genreName(g.id), count: g.count }))
        .sort((a, b) => a.name.localeCompare(b.name))
        .map((g) => ({ value: String(g.id), label: `${g.name} (${g.count})` }));
    }
    if (field.value === "rating") {
      const list = facets?.ratings?.length ? facets.ratings : RATING_FALLBACK;
      return list.map((r) => ({ value: r, label: r }));
    }
    if (field.value === "mediaType") {
      return ["Movie", "Show", "Anime"].map((m) => ({ value: m, label: m }));
    }
    return [];
  })();

  // Search-as-you-type: restart the 1.5s timer on every keystroke so the
  // server is only asked once typing pauses.
  useEffect(() => {
    if (!isSearch || query.trim().length === 0) {
      setSuggestions([]);
      setSearching(false);
      setSearchedQuery("");
      return;
    }
    let cancelled = false;
    const timer = setTimeout(() => {
      setSearching(true);
      api.searchRuleValues(libraryId, field.value, query.trim())
        .then((list) => {
          if (cancelled) return;
          setSuggestions(list);
          setSearchedQuery(query.trim());
        })
        .catch(() => {
          if (cancelled) return;
          setSuggestions([]);
          setSearchedQuery(query.trim());
        })
        .finally(() => { if (!cancelled) setSearching(false); });
    }, SEARCH_DEBOUNCE_MS);
    return () => { cancelled = true; clearTimeout(timer); };
  }, [isSearch, query, field.value, libraryId]);

  function labelFor(value: string): string {
    if (field.value === "genre") {
      const id = Number(value);
      return Number.isFinite(id) ? genreName(id) : value;
    }
    return value;
  }

  function add(raw: string) {
    const value = raw.trim();
    if (!value || disabled) return;
    if (values.includes(value)) { setQuery(""); return; }
    onChange(allowMultiple ? [...values, value] : [value]);
    setQuery("");
    setSuggestions([]);
    setSearchedQuery("");
  }

  function remove(value: string) {
    if (disabled) return;
    onChange(values.filter((v) => v !== value));
  }

  const remaining = options.filter((o) => !values.includes(o.value));
  const numeric = field.kind === "number";

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "4px", flex: "1 1 260px", minWidth: 0 }}>
      <span style={{ color: "var(--text-secondary)" }}>
        {isSearch ? `${field.label} (type to search)` : "Values"}
        {allowMultiple ? " — one or more" : ""}
      </span>

      <div style={{ display: "flex", flexWrap: "wrap", gap: "4px", minHeight: "22px" }}>
        {values.map((value) => (
          <span key={value} style={chipStyle} title={labelFor(value)}>
            <span style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
              {labelFor(value)}
            </span>
            <button
              type="button"
              onClick={() => remove(value)}
              disabled={disabled}
              aria-label={`Remove ${labelFor(value)}`}
              style={chipButtonStyle}
            >
              ×
            </button>
          </span>
        ))}
        {values.length === 0 && (
          <span style={{ color: "var(--text-muted)", fontSize: "11px" }}>Nothing selected yet.</span>
        )}
      </div>

      {isSearch ? (
        <div style={{ position: "relative" }}>
          <input
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") { e.preventDefault(); add(query); }
            }}
            placeholder={field.hint ?? "Search this library"}
            disabled={disabled}
            style={{ ...inputStyle, width: "100%" }}
          />
          {(suggestions.length > 0 || searching ||
            (query.trim().length > 0 && searchedQuery === query.trim())) && (
            <div
              style={{
                marginTop: "2px", border: "1px solid var(--border)", borderRadius: "var(--radius)",
                background: "var(--surface-raised)", maxHeight: "140px", overflowY: "auto",
                position: "absolute", zIndex: 5, left: 0, right: 0,
              }}
            >
              {searching && (
                <p style={{ margin: 0, padding: "4px 8px", color: "var(--text-muted)", fontSize: "11px" }}>
                  Searching…
                </p>
              )}
              {!searching && query.trim().length > 0 && searchedQuery === query.trim() && suggestions.length === 0 && (
                <p style={{ margin: 0, padding: "4px 8px", color: "var(--text-muted)", fontSize: "11px" }}>
                  No matching {field.label.toLowerCase()} in this library. Press Enter to use "{query.trim()}" anyway.
                </p>
              )}
              {suggestions.map((suggestion) => (
                <button
                  key={suggestion}
                  type="button"
                  onClick={() => add(suggestion)}
                  style={{
                    display: "block", width: "100%", textAlign: "left", padding: "4px 8px",
                    border: "none", background: "transparent", color: "var(--text-primary)",
                    fontFamily: "var(--font-body)", fontSize: "12px", cursor: "pointer",
                  }}
                >
                  {suggestion}
                </button>
              ))}
            </div>
          )}
        </div>
      ) : options.length > 0 ? (
        <select
          value=""
          disabled={disabled || remaining.length === 0}
          onChange={(e) => add(e.target.value)}
          style={inputStyle}
        >
          <option value="">
            {remaining.length === 0 ? `All ${field.label.toLowerCase()} values selected` : `Add ${field.label.toLowerCase()}…`}
          </option>
          {remaining.map((option) => (
            <option key={option.value} value={option.value}>{option.label}</option>
          ))}
        </select>
      ) : (
        <input
          value={query}
          type={numeric ? "number" : "text"}
          onChange={(e) => setQuery(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "Enter") { e.preventDefault(); add(query); }
          }}
          placeholder={field.hint ?? "Value"}
          disabled={disabled}
          style={inputStyle}
        />
      )}
    </div>
  );
}
