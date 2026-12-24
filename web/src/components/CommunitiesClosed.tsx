// A Mentor or Specialist still waiting for approval has no role yet, so the API refuses them.
export function CommunitiesClosed({ pendingRoles }: { pendingRoles: string[] }) {
  return (
    <main className="dashboard communities">
      <header className="dashboard-header"><h1>Communities</h1></header>
      <section className="panel" aria-labelledby="not-yet-heading">
        <h2 id="not-yet-heading">Communities open once your account is approved</h2>
        <p>
          {pendingRoles.length > 0
            ? `Our team is checking your ${pendingRoles.join(' and ')} request. Once it's approved you can browse and join communities.`
            : 'Your account doesn’t have a role that can use communities yet.'}
        </p>
      </section>
    </main>
  )
}
