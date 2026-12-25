/**
 * A small picture read back from the graphics card without the page waiting for it. three.js's own way
 * (readRenderTargetPixelsAsync) asks every 4 ms whether the card is done, and fetches the picture there and then: as often
 * as not just after a frame was handed over, which the browser may first work off. Here it is asked for once a frame,
 * before the frame gives the card anything to do (`look`). Each reading has a buffer of its own, as three.js's have: Chrome
 * keeps a copy of what is written to one for the page to read fast, and throws it away (and says so) when it is written again.
 */

/** What this asks of the graphics card: WebGL 2's own. */
type Card = Pick<WebGL2RenderingContext, 'createBuffer' | 'bindBuffer' | 'bufferData' | 'deleteBuffer' | 'readPixels' | 'getBufferSubData'
  | 'fenceSync' | 'getSyncParameter' | 'deleteSync' | 'flush' | 'isContextLost'
  | 'PIXEL_PACK_BUFFER' | 'STREAM_READ' | 'RGBA' | 'UNSIGNED_BYTE' | 'SYNC_GPU_COMMANDS_COMPLETE' | 'SYNC_STATUS' | 'SIGNALED'>;

/** How often (ms) the card is asked where no frame does. */
const ASK_MS = 4;

const cardOf = (renderer: unknown): Card | null => {
  const gl = (renderer as { getContext?(): Partial<Card> } | null)?.getContext?.();
  return [gl?.createBuffer, gl?.readPixels, gl?.getBufferSubData, gl?.fenceSync, gl?.getSyncParameter].every(f => typeof f === 'function') ? gl as Card : null;
};

/** Reads pictures of `width` x `height` pixels, four bytes each; null for a renderer that cannot (a test's stand-in). */
export function readBack(renderer: unknown, width: number, height: number) {
  const gl = cardOf(renderer);
  if (!gl) return null;
  const pixels = new Uint8Array(width * height * 4);
  let underway: { room: WebGLBuffer, fence: WebGLSync, come: (pixels: Uint8Array | null) => void } | null = null;

  /** Takes the picture if it is there: null for one that never will be. */
  const look = () => {
    if (!underway) return;
    const { room, fence, come } = underway, lost = gl.isContextLost();
    if (!lost && gl.getSyncParameter(fence, gl.SYNC_STATUS) !== gl.SIGNALED) return;
    underway = null;
    gl.deleteSync(fence);
    if (!lost) {
      gl.bindBuffer(gl.PIXEL_PACK_BUFFER, room);
      gl.getBufferSubData(gl.PIXEL_PACK_BUFFER, 0, pixels);
      gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    }
    gl.deleteBuffer(room);
    come(lost ? null : pixels);
  };

  return {
    /** Asks for what is in the target drawn into last, one at a time: `come` has the picture (good until the next is asked for) at a later `look`, or null when it cannot be had. */
    ask(come: (pixels: Uint8Array | null) => void) {
      const room = gl.createBuffer();
      gl.bindBuffer(gl.PIXEL_PACK_BUFFER, room);
      gl.bufferData(gl.PIXEL_PACK_BUFFER, pixels.byteLength, gl.STREAM_READ);
      gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, 0);
      gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
      const fence = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
      if (fence) underway = { room, fence, come };
      else {
        gl.deleteBuffer(room);
        come(null);
      }
    },
    look,
    /** Settles once none is underway, frames or no frames. */
    async settled() {
      if (underway) gl.flush();
      while (underway) {
        await new Promise<void>(resolve => { setTimeout(resolve, ASK_MS); });
        look();
      }
    },
    /** One underway never comes. */
    dispose() {
      if (underway) {
        gl.deleteSync(underway.fence);
        gl.deleteBuffer(underway.room);
      }
      underway = null;
    },
  };
}
