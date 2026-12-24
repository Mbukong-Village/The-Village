import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'

const root = createRoot(document.getElementById('root')!)

if (!import.meta.env.VITE_API_BASE_URL) {
  // Fail clearly instead of sending requests nowhere.
  root.render(
    <main style={{ fontFamily: 'system-ui', padding: '2rem' }}>
      <h1>The Village isn't configured</h1>
      <p>Set <code>VITE_API_BASE_URL</code> (for example <code>http://localhost:5190</code>) in the repo-root
        <code> .env</code> file (copy <code>.env.example</code>), then restart <code>npm run dev</code>.</p>
    </main>,
  )
} else {
  root.render(
    <StrictMode>
      <App />
    </StrictMode>,
  )
}
