export function normalizeLookupId(id: string | null | undefined): string {
  return (id ?? "").trim().toLowerCase();
}

export function buildLowercaseRecordMap<T>(
  record: Readonly<Record<string, T>> | null | undefined
): Map<string, T> {
  const map = new Map<string, T>();
  if (!record || typeof record !== "object") {
    return map;
  }
  for (const [key, value] of Object.entries(record)) {
    const norm = key.trim().toLowerCase();
    if (norm && value !== undefined) {
      map.set(norm, value);
    }
  }
  return map;
}

export function lookupRecordCI<T>(
  record: Readonly<Record<string, T>> | null | undefined,
  key: string | null | undefined
): T | undefined {
  if (!record || !key) {
    return undefined;
  }
  if (Object.hasOwn(record, key)) {
    return record[key];
  }
  const trimmed = key.trim();
  if (!trimmed) {
    return undefined;
  }
  if (trimmed !== key && Object.hasOwn(record, trimmed)) {
    return record[trimmed];
  }
  const lower = trimmed.toLowerCase();
  if (Object.hasOwn(record, lower)) {
    return record[lower];
  }
  for (const [entryKey, value] of Object.entries(record)) {
    if (entryKey.trim().toLowerCase() === lower) {
      return value;
    }
  }
  return undefined;
}

export function lookupMapCI<T>(
  map: ReadonlyMap<string, T> | null | undefined,
  key: string | null | undefined
): T | undefined {
  if (!map || !key) {
    return undefined;
  }
  const direct = map.get(key);
  if (direct !== undefined) {
    return direct;
  }
  const trimmed = key.trim();
  if (!trimmed) {
    return undefined;
  }
  if (trimmed !== key) {
    const trimmedHit = map.get(trimmed);
    if (trimmedHit !== undefined) {
      return trimmedHit;
    }
  }
  const lower = trimmed.toLowerCase();
  const lowerHit = map.get(lower);
  if (lowerHit !== undefined) {
    return lowerHit;
  }
  for (const [entryKey, value] of map.entries()) {
    if (entryKey.trim().toLowerCase() === lower) {
      return value;
    }
  }
  return undefined;
}
