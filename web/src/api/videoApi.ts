import type { VideoApi } from '@village/client/api/videoApi'
import { createApiClient } from '@village/client/api/apiClient'
import { apiBaseUrl } from './authApi'
import { stubVideoApi } from '@village/client/api/stubVideoApi'
import { uploadFile } from '@village/client/api/uploadFile'

export type { VideoApi }

export const videoApi: VideoApi = import.meta.env.MODE === 'test'
  ? stubVideoApi
  : { ...createApiClient(apiBaseUrl), sendFile: (target, file, onProgress, signal) => uploadFile(target, file, onProgress, signal) }
