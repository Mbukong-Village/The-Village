// Puts an HLS playlist into a <video>. Phone browsers (iPhone Safari, Android Chrome) play HLS
// themselves; elsewhere hls.js is loaded, only then, starting at the lowest quality so the first
// frames come quickly on a slow connection. Returns a function that detaches it.
export async function attachHls(video: HTMLVideoElement, url: string, onFatal: () => void): Promise<() => void> {
  if (video.canPlayType('application/vnd.apple.mpegurl')) {
    video.src = url
    return () => { video.removeAttribute('src'); video.load() }
  }
  const { default: Hls } = await import('hls.js')
  if (!Hls.isSupported()) throw new Error('HLS is not supported in this browser')
  const hls = new Hls({ startLevel: 0, capLevelToPlayerSize: true, maxBufferLength: 10 })
  hls.on(Hls.Events.ERROR, (_event, data) => { if (data.fatal) onFatal() })
  hls.loadSource(url)
  hls.attachMedia(video)
  return () => hls.destroy()
}
