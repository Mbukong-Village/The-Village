import { createVideoFeedApi, type VideoFeedApi } from '@village/client/api/videoFeedApi'
import { stubVideoFeedApi, stubVideoFeedConfig } from '@village/client/api/stubVideoFeedApi'
import { apiBaseUrl } from './authApi'

export type { VideoFeedApi }

// The API's feed (GET /feed/videos and the video endpoints), except in tests, which use the stub.
// The stub can still play any test HLS stream (VITE_STUB_HLS_URL in the root .env).
stubVideoFeedConfig.hlsUrl = import.meta.env.VITE_STUB_HLS_URL || undefined

export const videoFeedApi: VideoFeedApi = import.meta.env.MODE === 'test' ? stubVideoFeedApi : createVideoFeedApi(apiBaseUrl)
