import type { FallbackRecord } from "../ais/types";
import { isCliProfileKind } from "./factory";
import type { ModelAdapter } from "./types";

const QUOTA_OR_RATE_LIMIT_PATTERNS: RegExp[] = [
  /\b429\b/i,
  /rate[\s_-]?limit/i,
  /usage[\s_-]?limit/i,
  /quota[\s_-]?exceeded/i,
  /limit[\s_-]?reached/i,
  /5[\s-]?hour/i,
  /too many requests/i,
  /try again in \d+/i,
  /hit your limit/i,
  /resets?\s+(?:at|in)\s+\d+/i,
];

export function isQuotaOrRateLimitError(err: unknown): boolean {
  const msg = err instanceof Error ? err.message : String(err ?? "");
  return QUOTA_OR_RATE_LIMIT_PATTERNS.some((re) => re.test(msg));
}

export async function runWithCliFallback<T>(params: {
  phase: FallbackRecord["phase"];
  primaryAdapter: ModelAdapter;
  fallbackApiAdapter: ModelAdapter | null;
  fallbackEnabled: boolean;
  onFallback?: (rec: FallbackRecord) => void;
  execute: (adapter: ModelAdapter) => Promise<T>;
}): Promise<{ value: T; usedAdapter: ModelAdapter; fallback?: FallbackRecord }> {
  try {
    const value = await params.execute(params.primaryAdapter);
    return { value, usedAdapter: params.primaryAdapter };
  } catch (err) {
    const canFallback =
      params.fallbackEnabled &&
      params.fallbackApiAdapter !== null &&
      isCliProfileKind(params.primaryAdapter.profile.kind) &&
      params.fallbackApiAdapter.profile.id !== params.primaryAdapter.profile.id &&
      isQuotaOrRateLimitError(err);

    if (!canFallback || !params.fallbackApiAdapter) {
      throw err;
    }

    const reason = err instanceof Error ? err.message : String(err);
    const record: FallbackRecord = {
      phase: params.phase,
      fromProfile: params.primaryAdapter.profile.name,
      toProfile: params.fallbackApiAdapter.profile.name,
      reason: `CLI đạt giới hạn hạn mức (${reason.slice(0, 140)})`,
    };
    params.onFallback?.(record);

    const value = await params.execute(params.fallbackApiAdapter);
    return { value, usedAdapter: params.fallbackApiAdapter, fallback: record };
  }
}
