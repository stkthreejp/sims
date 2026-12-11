// After a deploy, a tab opened earlier still references the old hashed
// chunk files, which no longer exist. Opening a lazy page then fails with
// "Failed to fetch dynamically imported module" and the error boundary shows
// "Something went wrong". Reload once to pick up the new build instead.

const RELOAD_KEY = 'sims:stale-chunk-reload-at'
const RELOAD_WINDOW_MS = 30_000

const CHUNK_ERROR =
  /Failed to fetch dynamically imported module|error loading dynamically imported module|Importing a module script failed|Unable to preload CSS|ChunkLoadError/i

export function isStaleChunkError(error: unknown): boolean {
  const msg = error instanceof Error ? `${error.name} ${error.message}` : String(error ?? '')
  return CHUNK_ERROR.test(msg)
}

/** Reloads the page once. Returns false if a reload already happened in the
 *  last 30 s, so a genuinely missing file can't cause a reload loop. */
export function reloadForStaleChunk(): boolean {
  try {
    const last = Number(sessionStorage.getItem(RELOAD_KEY) ?? 0)
    if (Date.now() - last < RELOAD_WINDOW_MS) return false
    sessionStorage.setItem(RELOAD_KEY, String(Date.now()))
  } catch {
    // sessionStorage unavailable: still reload once.
  }
  window.location.reload()
  return true
}

export function installStaleChunkReload(): void {
  window.addEventListener('vite:preloadError', (event) => {
    if (reloadForStaleChunk()) event.preventDefault()
  })
}
