import { stubAuthApi, stubSetRoles } from '@village/client/api/stubAuthApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_HOUSE_RULES, STUB_SLEEP_ID, stubPostApi } from '@village/client/api/stubPostApi'
import type { Post } from '@village/client/api/types'
import { DEMO } from './renderApp'
import { signInDemo } from './family'

export const WRITER = { email: 'writer@village.test', password: 'Writer!pass1', displayName: 'Wren' }
/** Matches the stub's screening, so the post waits for review. */
export const FLAGGED_TEXT = 'Some days I feel like I could end it all. How do you cope?'

/** Wren, a Parent in Sleep who has agreed to the house rules, writes a post; then everyone is signed out. */
export async function writerPosts(body = FLAGGED_TEXT): Promise<Post> {
  try {
    await stubAuthApi.register({ email: WRITER.email, password: WRITER.password, dateOfBirth: '1990-01-01', role: 'Parent' })
  } catch { /* already registered */ }
  await stubAuthApi.login(WRITER.email, WRITER.password)
  await stubAuthApi.updateProfile({ firstName: 'Wren', lastName: 'Writer', displayName: WRITER.displayName })
  await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
  await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
  const post = await stubPostApi.createPost(STUB_SLEEP_ID, { body })
  await stubAuthApi.logout()
  return post
}

/** Signs in as the writer again (before renderApp). */
export const signInWriter = () => stubAuthApi.login(WRITER.email, WRITER.password)

/** Dana, the demo Parent, with extra roles, signed in. */
export async function signInDemoAs(...roles: string[]) {
  stubSetRoles(DEMO.email, ['Parent', ...roles])
  await signInDemo()
}

/** A small picture file for upload tests (the stub checks only its type and size). */
export const photo = (name = 'park.jpg', type = 'image/jpeg', size = 2048) =>
  new File([new Uint8Array(size)], name, { type })

/** Wren comments on a post with a picture (it waits for review); then everyone is signed out. */
export async function writerCommentsWithPicture(postId: string, body = 'Ours at the park') {
  await signInWriter()
  const image = await stubPostApi.uploadImage(photo())
  const comment = await stubPostApi.addComment(postId, { body, imageIds: [image.id], childDeclaration: true })
  await stubAuthApi.logout()
  return comment
}

/** Wren posts pictures in Sleep (it waits for review); then everyone is signed out. */
export async function writerPostsPictures(count = 2, body = 'Our first beach day') {
  await writerPosts('Hello from Wren')
  await signInWriter()
  const ids = []
  for (let i = 0; i < count; i++) ids.push((await stubPostApi.uploadImage(photo(`beach-${i}.jpg`))).id)
  const post = await stubPostApi.createPost(STUB_SLEEP_ID, { body, imageIds: ids, childDeclaration: true })
  await stubAuthApi.logout()
  return post
}
