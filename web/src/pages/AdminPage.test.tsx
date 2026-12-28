import { screen, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_SLEEP_ID, stubPostApi } from '@village/client/api/stubPostApi'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'
import { signInDemoAs, signInWriter, WRITER, writerPosts } from '../test/staff'

describe('Admin (/admin)', () => {
  it('is only for Admins', async () => {
    await signInDemoAs('Moderator')
    renderApp('/admin')

    expect(await screen.findByText('This page is for Admins.')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Admin' })).not.toBeInTheDocument()
  })

  it('publishes as Community Team at once; members see it with the Team badge and no Block', async () => {
    await signInDemoAs('Admin')
    const { user, router } = renderApp('/admin')
    expect(await screen.findByRole('link', { name: 'Admin' })).toHaveAttribute('href', '/admin')

    await user.selectOptions(await screen.findByLabelText('Community'), 'Sleep')
    await user.type(screen.getByLabelText('Post'), 'Welcome, everyone!')
    await user.click(screen.getByRole('button', { name: 'Publish as Community Team' }))

    const done = await screen.findByRole('status')
    expect(done).toHaveTextContent('Published in Sleep.')
    expect(screen.getByLabelText('Post')).toHaveValue('')
    await user.click(within(done).getByRole('link', { name: 'View the post' }))
    expect(router.state.location.pathname).toMatch(new RegExp(`^/communities/${STUB_SLEEP_ID}/posts/`))

    // A member's view.
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const [team] = (await stubPostApi.postFeed(STUB_SLEEP_ID)).items
    expect(team).toMatchObject({ isTeam: true, isPending: false, author: { displayName: 'Community Team' } })
    await expect(stubPostApi.blockAuthor(team.id)).rejects.toMatchObject({ title: 'CannotBlockTeam' })
  })

  it('asks for a community and some text before publishing', async () => {
    await signInDemoAs('Admin')
    const { user } = renderApp('/admin')

    await user.click(await screen.findByRole('button', { name: 'Publish as Community Team' }))
    expect(screen.getByRole('alert')).toHaveTextContent('Choose a community first.')

    await user.selectOptions(screen.getByLabelText('Community'), 'Sleep')
    await user.click(screen.getByRole('button', { name: 'Publish as Community Team' }))
    expect(screen.getByRole('alert')).toHaveTextContent('Write something first.')
  })

  it('has no Admin or Review links for Parents', async () => {
    await signInDemo()
    renderApp('/home')
    expect(await screen.findByRole('link', { name: 'Communities' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Admin' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Review' })).not.toBeInTheDocument()
  })
})

describe('Admin → People', () => {
  // Wren exists (a Parent in Sleep); Dana is signed in as an Admin.
  async function wrenAndAdmin() {
    await writerPosts('Hello')
    await signInDemoAs('Admin')
    return renderApp('/admin')
  }
  const people = () => screen.findByRole('region', { name: 'People' })
  const personCard = async (name: string) =>
    (await within(await people()).findAllByRole('listitem')).find((li) => li.textContent?.includes(name))!

  it('finds people by part of their email or name, and by status', async () => {
    const { user } = await wrenAndAdmin()
    const section = await people()
    expect(await within(section).findByText('2 people')).toBeInTheDocument()

    await user.type(within(section).getByLabelText('Email or name'), 'wren')
    await user.click(within(section).getByRole('button', { name: 'Search' }))
    expect(await within(section).findByText('1 person')).toBeInTheDocument()
    const wren = await personCard('Wren')
    expect(wren).toHaveTextContent(WRITER.email)
    expect(wren).toHaveTextContent('Active')

    await user.selectOptions(within(section).getByLabelText('Status'), 'suspended')
    await user.click(within(section).getByRole('button', { name: 'Search' }))
    expect(await within(section).findByText('Nobody matches that search.')).toBeInTheDocument()
  })

  it('suspends with a reason, and lifts it; the suspended person can no longer post', async () => {
    const { user } = await wrenAndAdmin()
    await user.click(within(await personCard('Wren')).getByRole('button', { name: 'Suspend Wren' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Suspend Wren?' })
    await user.click(within(dialog).getByRole('button', { name: 'Suspend' }))
    expect(within(dialog).getByText('Give a reason first.')).toBeInTheDocument()

    await user.type(within(dialog).getByLabelText(/Reason/), 'Rude replies')
    await user.click(within(dialog).getByRole('button', { name: 'Suspend' }))
    expect(await screen.findByText('Wren is suspended.')).toBeInTheDocument()
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(await personCard('Wren')).toHaveTextContent('Suspended')

    await signInWriter()
    await expect(stubPostApi.createPost(STUB_SLEEP_ID, { body: 'Still here?' })).rejects.toMatchObject({ title: 'AccountSuspended' })
    await stubAuthApi.logout()
    await signInDemoAs('Admin')

    await user.click(within(await personCard('Wren')).getByRole('button', { name: 'Lift suspension: Wren' }))
    const lift = screen.getByRole('alertdialog', { name: "Lift Wren's suspension?" })
    await user.type(within(lift).getByLabelText(/Reason/), 'Talked it through')
    await user.click(within(lift).getByRole('button', { name: 'Lift suspension' }))
    expect(await screen.findByText('Wren can post again.')).toBeInTheDocument()
    expect(await personCard('Wren')).toHaveTextContent('Active')
  })

  it("offers no Suspend for yourself or other Admins", async () => {
    await wrenAndAdmin()
    const dana = await personCard('Dana')
    expect(dana).toHaveTextContent('Dana (You)')
    expect(within(dana).queryByRole('button', { name: /Suspend/ })).not.toBeInTheDocument()
    expect(within(dana).getByRole('button', { name: 'Send reset link to Dana' })).toBeInTheDocument()
  })

  it('sends a reset link, and says when too many were sent', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    const { user } = await wrenAndAdmin()
    const send = async () => {
      await user.click(within(await personCard('Wren')).getByRole('button', { name: 'Send reset link to Wren' }))
      const dialog = screen.getByRole('alertdialog', { name: 'Send Wren a reset link?' })
      await user.click(within(dialog).getByRole('button', { name: 'Send reset link' }))
      return dialog
    }
    for (let i = 0; i < 3; i++) {
      await send()
      expect(await screen.findByText('A reset link is on its way to Wren.')).toBeInTheDocument()
    }
    const dialog = await send()
    expect(await within(dialog).findByText(/sent to them several times in the last hour/)).toBeInTheDocument()
    warn.mockRestore()
  })

  it('shows people waiting for a role, and approves or rejects with a reason', async () => {
    for (const email of ['sam@village.test', 'kim@village.test'])
      await stubAuthApi.register({ email, password: 'Spec!pass12', dateOfBirth: '1985-01-01', role: 'Specialist' })
    const { user } = await wrenAndAdmin()
    const section = await people()
    await user.click(within(section).getByLabelText('Only people waiting for role approval'))
    await user.click(within(section).getByRole('button', { name: 'Search' }))
    expect(await within(section).findByText('2 people')).toBeInTheDocument()
    expect(await personCard('sam@village.test')).toHaveTextContent('Asked to be: Specialist')

    await user.click(within(await personCard('sam@village.test')).getByRole('button', { name: 'Approve Specialist: sam@village.test' }))
    const approve = screen.getByRole('alertdialog', { name: 'Approve sam@village.test as Specialist?' })
    await user.click(within(approve).getByRole('button', { name: 'Approve Specialist' }))
    expect(await screen.findByText('sam@village.test is now a Specialist.')).toBeInTheDocument()
    expect(await within(section).findByText('1 person')).toBeInTheDocument()

    await user.click(within(await personCard('kim@village.test')).getByRole('button', { name: 'Reject Specialist: kim@village.test' }))
    const reject = screen.getByRole('alertdialog', { name: "Reject kim@village.test's Specialist request?" })
    await user.click(within(reject).getByRole('button', { name: 'Reject Specialist' }))
    expect(within(reject).getByText('Give a reason first.')).toBeInTheDocument()
    await user.type(within(reject).getByLabelText(/Reason/), 'No licence on file')
    await user.click(within(reject).getByRole('button', { name: 'Reject Specialist' }))
    expect(await screen.findByText("kim@village.test's Specialist request was rejected.")).toBeInTheDocument()
    expect(await within(section).findByText('Nobody matches that search.')).toBeInTheDocument()

    await stubAuthApi.logout()
    await stubAuthApi.login('sam@village.test', 'Spec!pass12')
    expect((await stubAuthApi.getMe())!.roles).toEqual(['Specialist'])
  })

  it('changes roles, keeping Admin as it is', async () => {
    const { user } = await wrenAndAdmin()
    await user.click(within(await personCard('Wren')).getByRole('button', { name: 'Change roles: Wren' }))
    const dialog = screen.getByRole('alertdialog', { name: "Change Wren's roles" })
    expect(within(dialog).getByRole('checkbox', { name: /^Parent/ })).toBeChecked()
    await user.click(within(dialog).getByRole('checkbox', { name: /^Moderator/ }))
    await user.click(within(dialog).getByRole('button', { name: 'Save roles' }))
    expect(await screen.findByText("Wren's roles are saved.")).toBeInTheDocument()
    expect(await personCard('Wren')).toHaveTextContent('Moderator, Parent')

    await user.click(within(await personCard('Dana')).getByRole('button', { name: 'Change roles: Dana' }))
    const mine = screen.getByRole('alertdialog', { name: "Change Dana's roles" })
    expect(within(mine).getByText(/Kept as they are: Admin/)).toBeInTheDocument()
    expect(within(mine).queryByRole('checkbox', { name: /^Admin/ })).not.toBeInTheDocument()
  })
})
