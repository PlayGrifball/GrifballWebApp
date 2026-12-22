/**
 * A display transform for the specs, in the render service's contract (environment.display): a grade table of `size`
 * texels a side whose every value is `value` (0 to 65535), little-endian, base64.
 */
export const testDisplay = (size = 2, value = 32768) => {
  const bytes = new Uint8Array(size ** 3 * 3 * 2);
  const view = new DataView(bytes.buffer);
  for (let i = 0; i < size ** 3 * 3; i++) view.setUint16(i * 2, value, true);
  return {
    size, encoding: 'uint16-le-rgb', lut: btoa(String.fromCodePoint(...bytes)), paperWhite: 200, shoulder: [10, 50],
    source: 'cs 1302639880 bake of bitm -83272743 and -1386738012',
  };
};
