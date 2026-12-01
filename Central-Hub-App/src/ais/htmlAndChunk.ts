import type { BraveSearchHit, EvidenceSource } from "./types";

export const MAX_CLEAN_PAGE_CHARS = 80_000;
export const CHUNK_TARGET_CHARS = 1_200;
export const MAX_CONTEXT_CHUNKS = 8;
export const MAX_CHUNKS_PER_SOURCE = 2;
export const MAX_RANKED_RESULTS = 5;

const LOW_EXTRACTION_EXTENSIONS = [
  ".pdf",
  ".doc",
  ".docx",
  ".ppt",
  ".pptx",
  ".xls",
  ".xlsx",
  ".zip",
  ".rar",
  ".7z",
];

const BOILERPLATE_PHRASES = [
  "accept all cookies",
  "manage cookie preferences",
  "cookie settings",
  "privacy choices",
  "we use cookies",
  "skip to content",
  "back to top",
  "all rights reserved",
  "subscribe to our newsletter",
  "sign up for our newsletter",
];

const EXACT_BOILERPLATE_LABELS = new Set([
  "advertisement",
  "sponsored",
  "skip to content",
  "back to top",
]);

const TINY_STOPWORDS = new Set([
  "of",
  "to",
  "in",
  "on",
  "is",
  "it",
  "an",
  "as",
  "at",
  "by",
  "or",
  "be",
  "we",
  "if",
  "no",
  "so",
  "do",
  "up",
]);

/**
 * Fix #4: Unicode-aware term extraction preserving Vietnamese 2-character words
 * (ăn, ở, xe, mỹ, độ, vị...) and short technical/SKU codes (AI, Go, M4, 4K, 5G, i5, v2, C#).
 */
export function extractTerms(text: string): Set<string> {
  const matches = String(text).toLowerCase().match(/[\p{L}\p{N}]+(?:[#+][\p{L}\p{N}]*)?/gu) ?? [];
  const terms = new Set<string>();
  for (const raw of matches) {
    const hasDigitOrSymbol = /[\d#+]/.test(raw);
    if (raw.length >= 2 && (hasDigitOrSymbol || !TINY_STOPWORDS.has(raw))) {
      terms.add(raw);
    }
  }
  return terms;
}

export function domainForUrl(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./i, "").toLowerCase();
  } catch {
    return "";
  }
}

export function likelyExtractableUrl(url: string): boolean {
  try {
    const parsed = new URL(url);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return false;
    const p = parsed.pathname.toLowerCase();
    return !LOW_EXTRACTION_EXTENSIONS.some((ext) => p.endsWith(ext));
  } catch {
    return false;
  }
}

export function decodeHtmlEntities(input: string): string {
  return input
    .replace(/&nbsp;/gi, " ")
    .replace(/&amp;/gi, "&")
    .replace(/&lt;/gi, "<")
    .replace(/&gt;/gi, ">")
    .replace(/&quot;/gi, '"')
    .replace(/&#39;|&apos;/gi, "'")
    .replace(/&#(\d+);/g, (_m, dec) => {
      const code = Number(dec);
      return Number.isFinite(code) && code > 0 && code <= 0x10ffff ? String.fromCodePoint(code) : " ";
    })
    .replace(/&#x([0-9a-f]+);/gi, (_m, hex) => {
      const code = parseInt(hex, 16);
      return Number.isFinite(code) && code > 0 && code <= 0x10ffff ? String.fromCodePoint(code) : " ";
    });
}

/**
 * Fix #3: Robust HTML text extraction that strips paired noisy elements cleanly
 * without getting stuck on unclosed <nav>/<aside>/<header> tags.
 */
export function extractReadableText(html: string): string {
  let s = html;
  // Remove HTML comments
  s = s.replace(/<!--[\s\S]*?-->/g, " ");
  // Remove paired non-content blocks (only matched open+close pairs, so unclosed tags never swallow the rest of the page)
  const stripBlocks = ["script", "style", "noscript", "svg", "template", "iframe", "nav", "footer", "header", "aside", "form"];
  for (const tag of stripBlocks) {
    const re = new RegExp(`<${tag}\\b[^>]*>[\\s\\S]*?<\\/${tag}\\s*>`, "gi");
    s = s.replace(re, "\n");
  }
  // Insert line breaks around block-level tags
  s = s.replace(/<\/?(?:p|br|li|h[1-6]|article|main|section|div|tr|td|th|blockquote|pre|dt|dd)\b[^>]*>/gi, "\n");
  // Strip remaining tags (including any unclosed <nav> / <aside> opening tag)
  s = s.replace(/<[^>]+>/g, " ");
  s = decodeHtmlEntities(s);
  s = s.replace(/[ \t\r\f\v]+/g, " ");
  s = s.replace(/\n[ \t]+/g, "\n");
  s = s.replace(/\n{3,}/g, "\n\n");
  return s.trim();
}

/**
 * Fix #2 & #3: Retain up to 80,000 chars before chunking, and only filter boilerplate
 * on short lines (< 120 chars) so real article paragraphs mentioning "advertisement"
 * or "cookie settings" are preserved intact.
 */
export function cleanPageContent(rawText: string): string {
  const cleaned: string[] = [];
  const seen = new Set<string>();

  for (const line of rawText.replace(/\u00a0/g, " ").split(/\r?\n/)) {
    const para = line.replace(/\s+/g, " ").trim();
    if (!para) continue;
    const norm = para.toLowerCase();

    if (
      EXACT_BOILERPLATE_LABELS.has(norm) ||
      (para.length < 80 && BOILERPLATE_PHRASES.some((phrase) => norm.includes(phrase)))
    ) {
      continue;
    }
    if (seen.has(norm)) continue;
    seen.add(norm);
    cleaned.push(para);
  }

  return cleaned.join("\n\n").slice(0, MAX_CLEAN_PAGE_CHARS).trimEnd();
}

export function rankSearchResults(
  results: BraveSearchHit[],
  query: string,
  searchQuery: string,
  maxResults = MAX_RANKED_RESULTS
): BraveSearchHit[] {
  const queryTerms = extractTerms(`${query} ${searchQuery}`);
  const seenUrls = new Set<string>();
  const seenDomains = new Set<string>();

  const scored = results.map((result, idx) => {
    const domain = domainForUrl(result.url);
    const titleTerms = extractTerms(result.title);
    const descTerms = extractTerms(result.description);

    let titleOverlap = 0;
    for (const t of titleTerms) if (queryTerms.has(t)) titleOverlap++;
    let descOverlap = 0;
    for (const t of descTerms) if (queryTerms.has(t)) descOverlap++;

    let score = titleOverlap * 4 + descOverlap * 2;
    if (result.url && seenUrls.has(result.url)) score -= 8;
    if (domain && seenDomains.has(domain)) score -= 3;
    score += likelyExtractableUrl(result.url) ? 1 : -4;

    if (result.url) seenUrls.add(result.url);
    if (domain) seenDomains.add(domain);

    return { result, score, originalPos: idx };
  });

  scored.sort((a, b) => b.score - a.score || a.originalPos - b.originalPos);
  return scored.slice(0, maxResults).map((x) => x.result);
}

export function splitContentChunks(content: string): string[] {
  const paragraphs = content
    .split(/\n\n+/)
    .map((p) => p.trim())
    .filter(Boolean);
  const chunks: string[] = [];
  let current: string[] = [];
  let currentLen = 0;

  for (const para of paragraphs) {
    if (current.length > 0 && currentLen + para.length > CHUNK_TARGET_CHARS) {
      chunks.push(current.join("\n\n"));
      current = [];
      currentLen = 0;
    }
    // Split an oversized single paragraph cleanly if needed
    if (para.length > CHUNK_TARGET_CHARS * 2) {
      for (let i = 0; i < para.length; i += CHUNK_TARGET_CHARS) {
        chunks.push(para.slice(i, i + CHUNK_TARGET_CHARS));
      }
      continue;
    }
    current.push(para);
    currentLen += para.length;
  }
  if (current.length > 0) {
    chunks.push(current.join("\n\n"));
  }
  return chunks;
}

export function selectContextChunks(
  query: string,
  searchQuery: string,
  sources: EvidenceSource[]
): EvidenceSource[] {
  const queryTerms = extractTerms(`${query} ${searchQuery}`);

  interface ChunkCandidate {
    score: number;
    source: EvidenceSource;
    position: number;
    content: string;
  }

  const allCandidates: ChunkCandidate[] = [];
  const firstChunkFallback: ChunkCandidate[] = [];

  for (const source of sources) {
    const body = source.content || source.snippet || "";
    if (!body.trim()) continue;
    const chunks = splitContentChunks(body);
    const titleTerms = extractTerms(source.title);

    chunks.forEach((chunk, position) => {
      const cTerms = extractTerms(chunk);
      let qOverlap = 0;
      for (const t of cTerms) if (queryTerms.has(t)) qOverlap++;
      let tOverlap = 0;
      for (const t of cTerms) if (titleTerms.has(t)) tOverlap++;

      const entry: ChunkCandidate = {
        score: qOverlap * 3 + tOverlap,
        source,
        position,
        content: chunk,
      };
      allCandidates.push(entry);
      if (position === 0) firstChunkFallback.push(entry);
    });
  }

  allCandidates.sort(
    (a, b) => b.score - a.score || a.source.index - b.source.index || a.position - b.position
  );

  const positive = allCandidates.filter((c) => c.score > 0);
  const chosenPool = positive.length > 0 ? positive : firstChunkFallback;

  const perSource = new Map<number, string[]>();
  let totalChunks = 0;

  for (const item of chosenPool) {
    const list = perSource.get(item.source.index) ?? [];
    if (list.length >= MAX_CHUNKS_PER_SOURCE) continue;
    list.push(item.content);
    perSource.set(item.source.index, list);
    totalChunks++;
    if (totalChunks >= MAX_CONTEXT_CHUNKS) break;
  }

  const out: EvidenceSource[] = [];
  for (const source of sources) {
    const parts = perSource.get(source.index);
    if (!parts || parts.length === 0) continue;
    out.push({
      ...source,
      content: parts.join("\n\n---\n\n"),
    });
  }
  return out;
}
