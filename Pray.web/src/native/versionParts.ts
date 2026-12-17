/**
 * The numbers of a web version, in order: "0.0.3.1111" → [0, 0, 3, 1111]. A part may also be a word, "-" and a number,
 * as in GitHub's builds "0.0.3.1111.git-5" → [0, 0, 3, 1111, 5]: build 5 made on top of 1111, newer than 1111 and older
 * than 1112. Null when the text is not a version.
 */
export function versionParts(value: string): number[] | null {
  if (!value) return null;
  const parts = value.trim().split(".").map((part) =>
    /^\d+$/.test(part) ? Number(part) : /^[a-z]+-\d+$/i.test(part) ? Number(part.slice(part.indexOf("-") + 1)) : Number.NaN);
  return parts.every(Number.isFinite) ? parts : null;
}

/** Above 0 when `a` is newer than `b`, below 0 when older, 0 when the same; missing parts count as 0. */
export function compareVersionParts(a: number[], b: number[]): number {
  for (let index = 0; index < Math.max(a.length, b.length); index += 1) {
    const difference = (a[index] ?? 0) - (b[index] ?? 0);
    if (difference) return difference;
  }
  return 0;
}
