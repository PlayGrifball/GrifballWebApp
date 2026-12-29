/** 'glTF', and the kinds of a GLB's two chunks: 'JSON' and 'BIN'. */
const GLB = 0x46546c67, JSON_CHUNK = 0x4e4f534a, BINARY_CHUNK = 0x004e4942;

/** A GLB's JSON and its binary chunk, for one that is no model but a file of something else. Null for anything that is no whole GLB. */
export function openGlb<T>(file: ArrayBuffer): { json: T, binary: ArrayBuffer } | null {
  const view = new DataView(file);
  if (file.byteLength < 28 || view.getUint32(0, true) !== GLB || view.getUint32(16, true) !== JSON_CHUNK) return null;
  const after = 20 + view.getUint32(12, true);
  if (after + 8 > file.byteLength || view.getUint32(after + 4, true) !== BINARY_CHUNK) return null;
  return { json: JSON.parse(new TextDecoder().decode(new Uint8Array(file, 20, after - 20))) as T, binary: file.slice(after + 8, after + 8 + view.getUint32(after, true)) };
}
