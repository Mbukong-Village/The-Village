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
  },
})
