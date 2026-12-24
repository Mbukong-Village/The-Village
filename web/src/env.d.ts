/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Optional: the API's address when it's on another site. Unset: /api on this site (see .env.example). */
  readonly VITE_API_BASE_URL?: string
  /** Development only: any test HLS stream for the stub video feed to play (unset: the stub's videos don't play). */
  readonly VITE_STUB_HLS_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
