import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { ACCOUNT_TEXT } from '../lib/accountText'
import { roles, slides, SLIDE_MS } from './landingContent'

const YEAR = new Date().getFullYear()

const prefersReducedMotion = () => window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false

// Public landing page for signed-out visitors (signed-in visitors are sent to /home, the video feed).
export function LandingPage() {
  const [active, setActive] = useState(0)
  // People land here after deleting their account in Settings.
  const deleted = useAuth().accountDeleted

  // Slowly cycle the headlines, unless the visitor asks for less motion.
  useEffect(() => {
    if (prefersReducedMotion()) return
    const id = setInterval(() => setActive((i) => (i + 1) % slides.length), SLIDE_MS)
    return () => clearInterval(id)
  }, [active])

  return (
    <>
      <main className="landing">
        <section className="hero" aria-labelledby="hero-title">
          {deleted && <Alert kind="success">{ACCOUNT_TEXT.deletedNotice}</Alert>}
          <p className="eyebrow enter">A community for families</p>
          {/* Screen readers get one steady heading; the rotating text is visual only. */}
          <h1 id="hero-title" className="visually-hidden">{slides[0].title} {slides[0].line}</h1>
          <div className="rotator enter enter-2" aria-hidden="true">
            {slides.map((s, i) => (
              <div key={s.title} className={`slide${i === active ? ' active' : ''}`} data-testid="slide" data-active={i === active}>
                <p className="slide-title">{s.title}</p>
                <p className="slide-line">{s.line}</p>
              </div>
            ))}
          </div>
          <div className="dots enter enter-2">
            {slides.map((s, i) => (
              <button key={s.title} type="button" aria-label={`Show headline ${i + 1} of ${slides.length}`}
                aria-current={i === active} onClick={() => setActive(i)} />
            ))}
          </div>
          <div className="cta enter enter-3">
            <Link to="/register" className="btn btn-primary">Join the village</Link>
            <Link to="/login" className="btn btn-secondary">Log in</Link>
          </div>
        </section>

        <section className="roles" aria-label="Who The Village is for">
          {roles.map((r, i) => (
            <article key={r.name}>
              <span className="number">0{i + 1}</span>
              <h2>{r.name}</h2>
              <p>{r.text}</p>
            </article>
          ))}
        </section>
      </main>
      <footer className="site-footer">© {YEAR} The Village</footer>
    </>
  )
}
