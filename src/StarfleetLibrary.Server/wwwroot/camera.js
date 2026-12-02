function cameraError(error) {
  switch (error?.name) {
    case 'NotAllowedError':
    case 'SecurityError':
      return new Error('Allow camera access in your browser’s website settings, or enter the barcode below.');
    case 'NotFoundError':
    case 'OverconstrainedError':
      return new Error('No camera is available. Enter the barcode below.');
    case 'NotReadableError':
      return new Error('The camera is busy. Close other camera apps and try again, or enter the barcode below.');
    default:
      return new Error('The camera could not scan this book. Try again or enter the barcode below.');
  }
}

// Request the camera on the user's tap. Camera frames and decoded pixels stay on this device.
export function scanBarcode(video, signal) {
  return new Promise((resolve, reject) => {
    let stream;
    let timer;
    let settled = false;

    function finish(result, error) {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      signal.removeEventListener('abort', cancel);
      document.removeEventListener('visibilitychange', onVisibilityChange);
      window.removeEventListener('pagehide', cancel);
      for (const track of stream?.getTracks() ?? []) {
        track.removeEventListener('ended', onTrackEnded);
        track.stop();
      }
      if (stream && video.srcObject === stream) {
        video.pause();
        video.srcObject = null;
      }
      if (error) reject(error);
      else resolve(result);
    }
    function cancel() { finish(null, new DOMException('Scanning canceled.', 'AbortError')); }
    function onVisibilityChange() { if (document.hidden) cancel(); }
    function onTrackEnded() { finish(null, new Error('The camera stopped. Scan again or enter the barcode below.')); }

    if (signal.aborted || document.hidden) { cancel(); return; }
    if (!navigator.mediaDevices?.getUserMedia) {
      finish(null, new Error('Camera access is unavailable in this browser. Enter the barcode below.'));
      return;
    }
    signal.addEventListener('abort', cancel, {once: true});
    document.addEventListener('visibilitychange', onVisibilityChange);
    window.addEventListener('pagehide', cancel, {once: true});
    video.muted = true;
    video.autoplay = true;
    video.playsInline = true;

    async function start() {
      const acquired = await navigator.mediaDevices.getUserMedia({
        audio: false,
        video: {facingMode: {ideal: 'environment'}, width: {ideal: 1280}, height: {ideal: 720}},
      });
      // A browser permission prompt can finish after the user entered a code or closed the dialog.
      if (settled) { for (const track of acquired.getTracks()) track.stop(); return; }
      stream = acquired;
      for (const track of stream.getVideoTracks()) track.addEventListener('ended', onTrackEnded, {once: true});
      video.srcObject = stream;
      await video.play();
      if (settled) return;
      const {decodeRetailFrame} = await import('./retail-decoder.js');
      const canvas = document.createElement('canvas');
      const context = canvas.getContext('2d', {willReadFrequently: true});
      if (!context) throw new Error('Camera pixels unavailable.');

      async function readFrame() {
        if (settled) return;
        try {
          if (video.readyState >= 2 && video.videoWidth && video.videoHeight) {
            const scale = Math.min(1, 1280 / Math.max(video.videoWidth, video.videoHeight));
            const width = Math.max(1, Math.round(video.videoWidth * scale));
            const height = Math.max(1, Math.round(video.videoHeight * scale));
            if (canvas.width !== width || canvas.height !== height) {
              canvas.width = width;
              canvas.height = height;
            }
            context.drawImage(video, 0, 0, width, height);
            const result = await decodeRetailFrame(context.getImageData(0, 0, width, height));
            if (result) { finish(result); return; }
          }
          if (!settled) timer = setTimeout(readFrame, 150);
        } catch (error) { finish(null, cameraError(error)); }
      }
      await readFrame();
    }
    start().catch(error => finish(null, cameraError(error)));
  });
}
