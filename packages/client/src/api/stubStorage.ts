// Where the in-memory stubs keep their data: the browser's localStorage when there is one (web pages
// and Vitest's jsdom, so a stub signed-in user survives a reload), otherwise memory (React Native, Jest).
export interface StubStorage {
  getItem(key: string): string | null
  setItem(key: string, value: string): void
  removeItem(key: string): void
}

const memory = new Map<string, string>()
const memoryStorage: StubStorage = {
  getItem: (key) => memory.get(key) ?? null,
  setItem: (key, value) => void memory.set(key, value),
  removeItem: (key) => void memory.delete(key),
}

// Read on every call, so a test environment's localStorage (cleared between tests) is always the one used.
export function stubStorage(): StubStorage {
  return (globalThis as { localStorage?: StubStorage }).localStorage ?? memoryStorage
}

/** Empties the memory store (the browser's localStorage is the caller's to clear). */
export function clearMemoryStubStorage(): void {
  memory.clear()
}

// The stubs wait briefly to feel real, except under a test runner (Vitest and Jest set NODE_ENV=test;
// in a browser there is no `process`).
export function stubDelay(ms: number): number {
  const env = (globalThis as { process?: { env?: Record<string, string | undefined> } }).process?.env
  return env?.NODE_ENV === 'test' ? 0 : ms
}
