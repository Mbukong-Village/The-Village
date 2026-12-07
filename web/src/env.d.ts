/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Base address of the API, e.g. http://localhost:5190. Read from the repo-root .env (see .env.example). */
  readonly VITE_API_BASE_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
