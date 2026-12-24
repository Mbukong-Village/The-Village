/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  // One .env for the whole repo: VITE_* variables are read from the repo-root .env (see .env.example).
  envDir: '..',
  // Development: the API is on its own port; forward to it so the app calls /api on its own site, as it
  // does in production, where the API serves the built app (DECISIONS.md 8).
  server: {
    proxy: {
      '/api': 'http://localhost:5190',
      '/health': 'http://localhost:5190',
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    // Tests run in Node, which would pick tus-js-client's Node build (it can't read a browser File);
    // the app itself is built with the browser one, so the tests use that too.
    alias: { 'tus-js-client': 'tus-js-client/lib.esm/browser/index.js' },
  },
})
