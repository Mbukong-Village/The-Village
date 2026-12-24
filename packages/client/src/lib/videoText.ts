import { ApiError, type VideoFailure } from '../api/types'
import { UploadError } from '../api/uploadFile'
import { friendlyError } from './errors'
import { personalDetailsText } from './postText'
import { VIDEO_MAX_MINUTES, type VideoFileProblem } from './videoRules'

// Wording for video uploads (SPEC.md Sprint 5, stories 43–45). Plain messages, nothing technical.

export const TYPES_TEXT = 'MP4, MOV or WebM'
export const SIZE_TEXT = '200 MB'

export function fileProblemText(problem: VideoFileProblem): string {
  switch (problem) {
    case 'type': return `That file isn't a video we can take. Choose an ${TYPES_TEXT} video.`
    case 'empty': return 'That file is empty. Choose another video.'
    case 'tooLarge': return `That video is too large. Videos can be up to ${SIZE_TEXT}.`
  }
}

/** Why processing failed, as the uploader sees it. */
export function failureText(code: VideoFailure | null): string {
  switch (code) {
    case 'VideoTooLong': return `That video is too long. Videos can be up to ${VIDEO_MAX_MINUTES} minutes.`
    case 'VideoTooLarge': return `That video is too large. Videos can be up to ${SIZE_TEXT}.`
    case 'NotAVideo': return `That file isn't a video we can play. Choose an ${TYPES_TEXT} video.`
    case 'UploadExpired': return 'The upload took too long and its link expired. Try again.'
    default: return "We couldn't process that video. Try again, or choose a different file."
  }
}

/** "You can upload 5 videos a day. Try again in about 3 hours." */
export function uploadLimitText(retryAfterSeconds: unknown): string {
  const first = 'You can upload 5 videos a day.'
  if (typeof retryAfterSeconds !== 'number' || retryAfterSeconds <= 0) return `${first} Try again tomorrow.`
  const hours = Math.ceil(retryAfterSeconds / 3600)
  return `${first} Try again in ${hours <= 1 ? 'about an hour' : `about ${hours} hours`}.`
}

export function videoError(err: unknown): string {
  if (err instanceof UploadError) {
    switch (err.kind) {
      case 'network': return 'The upload stopped. Check your connection and try again.'
      case 'cancelled': return 'Upload cancelled.'
      case 'expired': return 'The upload took too long and its link expired. Try again.'
      case 'tooLarge': return `That video is too large. Videos can be up to ${SIZE_TEXT}.`
      case 'refused': return "The video service didn't accept that file. Check it's an MP4, MOV or WebM video and try again."
    }
  }
  if (err instanceof ApiError) {
    switch (err.title) {
      case 'TitleEmpty': return 'Give your video a title.'
      case 'TitleTooLong': return 'Keep the title to 100 characters or fewer.'
      case 'DescriptionTooLong': return 'Keep the description to 1,000 characters or fewer.'
      case 'VideoTypeNotAllowed': return fileProblemText('type')
      case 'VideoEmpty': return fileProblemText('empty')
      case 'VideoTooLarge': return fileProblemText('tooLarge')
      case 'RightsNotConfirmed': return 'Confirm that you have the right to share this video.'
      case 'NotACreator': return "Only members of The Village's communities can upload videos."
      case 'AccountSuspended': return "Your account is suspended, so you can't upload right now."
      case 'EmailUnverified': return 'Verify your email address to upload videos.'
      case 'HouseRulesNotAccepted': return 'Read and accept the house rules before uploading. You can do that the first time you post in a community.'
      case 'ContentBlocked': return "The title or description breaks the house rules. Change it and try again."
      case 'PersonalDetailsWarning': return `The title or description looks like it includes ${personalDetailsText(err.extras.personalDetails)}.`
      case 'RateLimited': return uploadLimitText(err.extras.retryAfterSeconds)
      case 'UploadNotReceived': return "We didn't receive your video. Try uploading it again."
      case 'CommunityNotFound': return "That community isn't available any more. Choose another one."
      case 'NotAMember': return 'Join this community to share a video in it.'
      case 'VideoNotFound': return "This video isn't available any more."
      case 'VideoServiceUnavailable': return "Video uploads aren't working right now. Try again later."
    }
  }
  return friendlyError(err)
}

/** For screen readers: the progress in steps of 10%, so they hear "40%" rather than every change. */
export const announcedPercent = (percent: number) => Math.floor(percent / 10) * 10
