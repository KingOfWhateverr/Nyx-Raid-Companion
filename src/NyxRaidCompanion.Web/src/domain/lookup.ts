export function normalizeLookupId(id: string | null | undefined): string {
  return (id ?? "").trim().toLowerCase();
}

/**
 * Drop-in `Map<string, V>` subclass that preserves original-case keys for
 * iteration while maintaining a normalized lowercase shadow index so both
 * case-insensitive hits AND misses resolve in strict O(1) time.
 */
export class CaseInsensitiveMap<V> extends Map<string, V> {
  private readonly byLower = new Map<string, V>();
  private readonly keyByLower = new Map<string, string>();

  constructor(entries?: Iterable<readonly [string, V]> | null) {
    super();
    if (entries) {
      for (const [key, value] of entries) {
        this.set(key, value);
      }
    }
  }

  override set(key: string, value: V): this {
    const norm = normalizeLookupId(key);
    if (norm) {
      const prevKey = this.keyByLower.get(norm);
      if (prevKey !== undefined && prevKey !== key) {
        super.delete(prevKey);
      }
      this.keyByLower.set(norm, key);
      this.byLower.set(norm, value);
    }
    return super.set(key, value);
  }

  override get(key: string): V | undefined {
    const direct = super.get(key);
    if (direct !== undefined || super.has(key)) {
      return direct;
    }
    const norm = normalizeLookupId(key);
    return norm ? this.byLower.get(norm) : undefined;
  }

  override has(key: string): boolean {
    if (super.has(key)) {
      return true;
    }
    const norm = normalizeLookupId(key);
    return norm ? this.byLower.has(norm) : false;
  }

  override delete(key: string): boolean {
    const norm = normalizeLookupId(key);
    if (super.delete(key)) {
      if (norm && this.keyByLower.get(norm) === key) {
        this.keyByLower.delete(norm);
        this.byLower.delete(norm);
      }
      return true;
    }
    if (norm) {
      const existingKey = this.keyByLower.get(norm);
      if (existingKey !== undefined) {
        this.keyByLower.delete(norm);
        this.byLower.delete(norm);
        return super.delete(existingKey);
      }
    }
    return false;
  }

  override clear(): void {
    this.byLower.clear();
    this.keyByLower.clear();
    super.clear();
  }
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

export function getConditionProgress<T>(
  conditionProgress: Readonly<Record<string, T>> | ReadonlyMap<string, T> | null | undefined,
  conditionId: string | null | undefined
): T | undefined {
  if (!conditionProgress || !conditionId) {
    return undefined;
  }
  if (conditionProgress instanceof Map) {
    return lookupMapCI(conditionProgress, conditionId);
  }
  return lookupRecordCI(conditionProgress as Readonly<Record<string, T>>, conditionId);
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
  if (map instanceof CaseInsensitiveMap) {
    return map.get(key);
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
