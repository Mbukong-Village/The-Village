import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { stubFinishProcessing, stubVideoApi, stubVideoControls, stubVideos } from '@village/client/api/stubVideoApi'
import { UploadError } from '@village/client/api/uploadFile'
import { videoApi } from '../api/videoApi'
import { stubSetRoles } from '@village/client/api/stubAuthApi'
import { signInDemo } from '../test/family'
import { DEMO } from '../test/renderApp'
import { renderApp } from '../test/renderApp'
import { signInDemoAs } from '../test/staff'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_SLEEP_ID } from '@village/client/api/stubPostApi'

const POTTY = '7e57c0de-0000-4000-8000-000000000003'
const joinSleep = () => stubCommunityApi.joinCommunity(STUB_SLEEP_ID)

const video = (name = 'clip.mp4', type = 'video/mp4', size = 1000) => {
  const file = new File(['x'], name, { type })
  Object.defineProperty(file, 'size', { value: size })
  return file
}

/** Fills in the form as a Mentor would; the file input is changed directly so a wrong type gets through to the check. */
async function fillIn(user: ReturnType<typeof renderApp>['user'], file = video(), title = 'Settling a baby at night') {
  fireEvent.change(await screen.findByLabelText('Video file'), { target: { files: [file] } })
  if (title) await user.type(screen.getByLabelText('Title'), title)
  await user.click(screen.getByLabelText(/I made this video or have the right to share it/))
}

afterEach(() => {
  stubVideoControls.nextSendFails = undefined
  stubVideoControls.serviceDown = undefined
  vi.restoreAllMocks()
})

describe('Upload a video (/videos/upload)', () => {
  it('is open to Parents, with the Upload video link in the menu', async () => {
    await signInDemo()
    await joinSleep()
    renderApp('/videos/upload')
    expect(await screen.findByRole('link', { name: 'Upload video' })).toHaveAttribute('href', '/videos/upload')
    expect(await screen.findByLabelText(/Title/)).toBeInTheDocument()
    expect(screen.queryByText("Only members of The Village's communities can upload videos.")).not.toBeInTheDocument()
  })

  it('is closed to someone without a community role (a Mentor waiting for approval)', async () => {
    stubSetRoles(DEMO.email, [])
    await signInDemo()
    renderApp('/videos/upload')
    expect(await screen.findByText("Only members of The Village's communities can upload videos.")).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Upload video' })).not.toBeInTheDocument()
  })

  it('uploads, shows processing, then waits for a moderator with the thumbnail', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    const { user } = renderApp('/videos/upload')
    expect(await screen.findByRole('link', { name: 'Upload video' })).toHaveAttribute('href', '/videos/upload')

    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))

    expect(await screen.findByText('Processing your video. This can take a few minutes.')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Processing your video' })).toHaveFocus()
    const [saved] = stubVideos()
    expect(saved).toMatchObject({ communityId: STUB_SLEEP_ID, title: 'Settling a baby at night', status: 'processing' })

    stubFinishProcessing(saved.id)
    expect(await screen.findByText('Waiting for a moderator. Only you can see it.')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Uploaded' })).toHaveFocus()
    expect(document.querySelector('img.video-thumbnail')).toHaveAttribute('src', `/stub-thumbnails/${saved.id}.jpg`)

    await user.click(screen.getByRole('button', { name: 'Upload another video' }))
    expect(screen.getByLabelText('Title')).toHaveValue('')
  })

  it('shows the progress, announces it in 10% steps, and can be cancelled', async () => {
    await signInDemoAs('Specialist')
    await joinSleep()
    vi.spyOn(videoApi, 'sendFile').mockImplementation((_url, _file, onProgress, signal) => new Promise((_, reject) => {
      onProgress(47, 100)
      signal?.addEventListener('abort', () => reject(new UploadError('cancelled')))
    }))
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))

    const bar = await screen.findByRole('progressbar', { name: 'Uploading your video' })
    expect(bar).toHaveAttribute('value', '47')
    expect(screen.getByText('Uploading… 47%')).toBeInTheDocument()
    expect(screen.getByText('40% uploaded')).toHaveAttribute('aria-live', 'polite')

    await user.click(screen.getByRole('button', { name: 'Cancel upload' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Upload cancelled. Your details are still here when you want to try again.')
    expect(screen.getByLabelText('Title')).toHaveValue('Settling a baby at night')
    // The started video without a file is removed.
    await waitFor(() => expect(stubVideos()).toHaveLength(0))
  })

  it('refuses the wrong type or a file over 200 MB before sending anything', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    const { user } = renderApp('/videos/upload')
    await fillIn(user, video('clip.avi', 'video/x-msvideo'))
    expect(screen.getByText("That file isn't a video we can take. Choose an MP4, MOV or WebM video.")).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(screen.getByLabelText('Video file')).toHaveFocus()
    expect(screen.getByLabelText('Video file')).toHaveAttribute('aria-invalid', 'true')

    fireEvent.change(screen.getByLabelText('Video file'), { target: { files: [video('big.mp4', 'video/mp4', 200 * 1024 * 1024 + 1)] } })
    expect(screen.getByText('That video is too large. Videos can be up to 200 MB.')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(stubVideos()).toHaveLength(0)
  })

  it('asks for a title and the rights confirmation, focusing the first one missing', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    const { user } = renderApp('/videos/upload')
    fireEvent.change(await screen.findByLabelText('Video file'), { target: { files: [video('clip.MOV', '')] } })
    await user.click(screen.getByRole('button', { name: 'Upload video' }))

    expect(screen.getByText('Give your video a title.')).toBeInTheDocument()
    expect(screen.getByText('Confirm that you have the right to share this video.')).toBeInTheDocument()
    expect(screen.getByLabelText('Title')).toHaveFocus()
    expect(stubVideos()).toHaveLength(0)
  })

  it('explains a lost connection and keeps the details for Try again', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    stubVideoControls.nextSendFails = 'network'
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))

    expect(await screen.findByRole('heading', { name: "Your video couldn't be uploaded" })).toHaveFocus()
    expect(screen.getByRole('alert')).toHaveTextContent('The upload stopped. Check your connection and try again.')
    await user.click(screen.getByRole('button', { name: 'Try again' }))
    expect(screen.getByLabelText('Title')).toHaveValue('Settling a baby at night')
    expect(screen.getByLabelText(/I made this video/)).toBeChecked()
  })

  it('explains a processing failure in plain words', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    await screen.findByText('Processing your video. This can take a few minutes.')

    stubFinishProcessing(stubVideos()[0].id, 'VideoTooLong')
    expect(await screen.findByRole('alert')).toHaveTextContent('That video is too long. Videos can be up to 10 minutes.')
  })

  it('says when the daily limit is reached', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    for (let i = 0; i < 5; i++)
      await stubVideoApi.startUpload({ communityId: STUB_SLEEP_ID, title: `Video ${i}`, fileName: 'a.mp4', contentType: 'video/mp4', sizeBytes: 10, confirmedRights: true })
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('You can upload 5 videos a day. Try again in about 24 hours.')
  })

  it('says when the video service is down', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    stubVideoControls.serviceDown = true
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(await screen.findByRole('alert')).toHaveTextContent("Video uploads aren't working right now. Try again later.")
  })

  it('asks before uploading a title with personal details', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    const { user } = renderApp('/videos/upload')
    await fillIn(user, video(), 'Call me on 07700 900123')
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('The title or description looks like it includes a phone number.')

    await user.click(screen.getByRole('button', { name: 'Upload anyway' }))
    expect(await screen.findByText('Processing your video. This can take a few minutes.')).toBeInTheDocument()
  })

  it('asks the Parent to join a community first when they are in none', async () => {
    await signInDemoAs('Mentor')
    renderApp('/videos/upload')
    expect(await screen.findByRole('heading', { name: 'Join a community first' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Discover communities' })).toHaveAttribute('href', '/communities?tab=discover')
    expect(screen.queryByLabelText('Title')).not.toBeInTheDocument()
  })

  it('with several communities, asks which one first, and shares the video there', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    await stubCommunityApi.joinCommunity(POTTY)
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(screen.getByText('Choose the community to share your video in.')).toBeInTheDocument()
    expect(screen.getByLabelText('Community')).toHaveFocus()
    expect(stubVideos()).toHaveLength(0)

    await user.selectOptions(screen.getByLabelText('Community'), 'Potty Training')
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(await screen.findByText('Processing your video. This can take a few minutes.')).toBeInTheDocument()
    expect(stubVideos()[0].communityId).toBe(POTTY)
  })

  it('picks the community it was opened from (?community=)', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    await stubCommunityApi.joinCommunity(POTTY)
    renderApp(`/videos/upload?community=${POTTY}`)
    expect(await screen.findByLabelText('Community')).toHaveDisplayValue('Potty Training')
  })

  it('says to join again if the uploader left the community in the meantime', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    const { user } = renderApp('/videos/upload')
    await fillIn(user)
    await stubCommunityApi.leaveCommunity(STUB_SLEEP_ID)
    await user.click(screen.getByRole('button', { name: 'Upload video' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Join this community to share a video in it.')
    expect(stubVideos()).toHaveLength(0)
  })

  it('is linked from a community page, for its members', async () => {
    await signInDemoAs('Mentor')
    await joinSleep()
    renderApp(`/communities/${STUB_SLEEP_ID}`)
    expect(await screen.findByRole('link', { name: 'Upload a video' })).toHaveAttribute('href', `/videos/upload?community=${STUB_SLEEP_ID}`)
  })
})
