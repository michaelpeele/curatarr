import type { RuleAction, RuleCombinator, RuleOperator } from "../api/client";

/**
 * A grid filter handed to the rule builder without saving anything. Written by
 * the grid's "Save as rule" button and consumed once by RulesPage, so the user
 * can review the clauses and decide whether to create the rule.
 */
export interface RuleDraftPart {
  field: string;
  operator: RuleOperator;
  values: string[];
}

export interface StoredRuleDraft {
  libraryId: string | null;
  parts: RuleDraftPart[];
  combinator: RuleCombinator;
  action: RuleAction;
  createdAt: string;
}

const RULE_DRAFT_KEY = "curatarr.rule-draft";

export function saveRuleDraft(draft: StoredRuleDraft): void {
  try { localStorage.setItem(RULE_DRAFT_KEY, JSON.stringify(draft)); } catch { /* storage disabled */ }
}

export function readRuleDraft(): StoredRuleDraft | null {
  try {
    const raw = localStorage.getItem(RULE_DRAFT_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as StoredRuleDraft;
    if (!Array.isArray(parsed.parts) || parsed.parts.length === 0) return null;
    return parsed;
  } catch {
    return null;
  }
}

export function clearRuleDraft(): void {
  try { localStorage.removeItem(RULE_DRAFT_KEY); } catch { /* storage disabled */ }
}

/**
 * Maps the grid toolbar's metadata filters to rule clauses. Free-text search,
 * the letter jump and the Library/Unmarked/Hidden view describe what is shown,
 * not a rule condition, so they are intentionally left out.
 */
export function ruleDraftFromGridFilters(filters: {
  libraryId: string | null;
  genre: number | null;
  rating: string | null;
  studio: string | null;
  network: string | null;
}): StoredRuleDraft | null {
  const parts: RuleDraftPart[] = [];
  if (filters.genre !== null) parts.push({ field: "genre", operator: "in", values: [String(filters.genre)] });
  if (filters.rating) parts.push({ field: "rating", operator: "equals", values: [filters.rating] });
  if (filters.studio) parts.push({ field: "studio", operator: "equals", values: [filters.studio] });
  if (filters.network) parts.push({ field: "network", operator: "equals", values: [filters.network] });
  if (parts.length === 0) return null;

  return {
    libraryId: filters.libraryId,
    parts,
    combinator: "and",
    action: "approve",
    createdAt: new Date().toISOString(),
  };
}
