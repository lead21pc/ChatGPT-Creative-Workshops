import type { AuthoringForm, ParsedDirectives, SearchDirectiveSpan } from "./types";

const VALID_AT_FORMS = new Set<AuthoringForm>(["/AT", "/AT P1", "/AT P2"]);

/**
 * Mask quoted lines, fenced code blocks, and inline code so directive tokens
 * appearing inside data/examples cannot trigger control activation.
 */
function maskNonDirectiveRegions(input: string): string {
  const lines = input.split(/\r?\n/);
  const maskedLines: string[] = [];
  let activeFence: string | null = null;

  for (const line of lines) {
    const trimmedStart = line.trimStart();
    const fenceMatch = trimmedStart.match(/^(`{3,}|~{3,})/);
    if (fenceMatch) {
      const marker = fenceMatch[1][0];
      if (!activeFence) {
        activeFence = marker;
      } else if (activeFence === marker) {
        activeFence = null;
      }
      maskedLines.push(" ".repeat(line.length));
      continue;
    }

    if (activeFence || trimmedStart.startsWith(">")) {
      maskedLines.push(" ".repeat(line.length));
      continue;
    }

    // Mask inline code spans (`...`) and quoted segments ("...")
    let out = "";
    let inBacktick = false;
    let inDoubleQuote = false;
    for (let i = 0; i < line.length; i++) {
      const ch = line[i];
      if (!inDoubleQuote && ch === "`") {
        inBacktick = !inBacktick;
        out += " ";
        continue;
      }
      if (!inBacktick && ch === '"' && (i === 0 || line[i - 1] !== "\\")) {
        inDoubleQuote = !inDoubleQuote;
        out += " ";
        continue;
      }
      out += inBacktick || inDoubleQuote ? " " : ch;
    }
    maskedLines.push(out);
  }

  return maskedLines.join("\n");
}

function parseAuthoringDirective(input: string): {
  authoring: ParsedDirectives["authoring"];
  rejectedReason: string | null;
} {
  const rawLines = input.split(/\r?\n/);
  let firstIdx = -1;
  for (let i = 0; i < rawLines.length; i++) {
    // Skip leading empty or space/tab-only lines (per HUB_PACKAGE_CATALOG_v2.2.yaml)
    if (!/^[ \t]*$/.test(rawLines[i])) {
      firstIdx = i;
      break;
    }
  }
  if (firstIdx === -1) {
    return { authoring: null, rejectedReason: null };
  }

  // Exact match WITHOUT trimming a non-empty line
  const firstLine = rawLines[firstIdx];
  if (VALID_AT_FORMS.has(firstLine as AuthoringForm)) {
    const body = rawLines.slice(firstIdx + 1).join("\n").trim();
    return {
      authoring: { form: firstLine as AuthoringForm, body },
      rejectedReason: null,
    };
  }

  // Detect invalid/legacy attempts on first non-empty line without normalizing or activating
  const trimmed = firstLine.trim();
  if (/^\/at\b/i.test(trimmed) || /^\/author\b/i.test(trimmed)) {
    return {
      authoring: null,
      rejectedReason:
        "Cú pháp Authoring không hợp lệ (chỉ chấp nhận đúng /AT, /AT P1 hoặc /AT P2 trên dòng không rỗng đầu tiên, không khoảng trắng thừa và không tự sửa cú pháp).",
    };
  }

  return { authoring: null, rejectedReason: null };
}

function parseSearchSpans(input: string): {
  spans: SearchDirectiveSpan[];
  warnings: string[];
} {
  const normalizedOriginal = input.replace(/\r\n/g, "\n");
  const masked = maskNonDirectiveRegions(normalizedOriginal);

  // Tokenize standalone whitespace-separated tokens while tracking exact character offsets
  const tokens: Array<{ text: string; start: number; end: number }> = [];
  const tokenRegex = /\S+/g;
  let m: RegExpExecArray | null;
  while ((m = tokenRegex.exec(masked)) !== null) {
    tokens.push({ text: m[0], start: m.index, end: m.index + m[0].length });
  }

  const spans: SearchDirectiveSpan[] = [];
  const warnings: string[] = [];

  let i = 0;
  while (i < tokens.length) {
    const tok = tokens[i];
    if (tok.text === "/SEARCH") {
      let closeIdx = -1;
      let nestedDirective = false;
      for (let j = i + 1; j < tokens.length; j++) {
        if (tokens[j].text === "#") {
          closeIdx = j;
          break;
        }
        if (/^\/[A-Z][A-Z0-9_-]*$/.test(tokens[j].text)) {
          nestedDirective = true;
        }
      }

      if (closeIdx === -1) {
        warnings.push("Bỏ qua span /SEARCH chưa có dấu đóng '#' độc lập.");
        break;
      }

      if (nestedDirective) {
        warnings.push("Từ chối nhóm /SEARCH chứa lệnh mở lồng bên trong trước dấu '#'.");
        i = closeIdx + 1;
        continue;
      }

      const rawBody = normalizedOriginal.slice(tok.end, tokens[closeIdx].start).trim();
      if (!rawBody) {
        warnings.push("Bỏ qua span /SEARCH rỗng.");
      } else {
        spans.push({ instruction: rawBody });
      }
      i = closeIdx + 1;
      continue;
    }

    if (tok.text.toUpperCase() === "/SEARCH" && tok.text !== "/SEARCH") {
      warnings.push(`Bỏ qua lệnh '${tok.text}' sai chữ hoa/thường (yêu cầu đúng '/SEARCH').`);
    }
    i++;
  }

  return { spans, warnings };
}

export function parseUserDirectives(input: string): ParsedDirectives {
  const { authoring, rejectedReason } = parseAuthoringDirective(input);
  const { spans, warnings } = parseSearchSpans(input);
  return {
    authoring,
    authoringRejectedReason: rejectedReason,
    searchSpans: spans,
    searchWarnings: warnings,
  };
}
