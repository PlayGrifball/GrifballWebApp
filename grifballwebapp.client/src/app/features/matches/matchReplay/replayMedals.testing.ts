import { soundsFile } from './replaySounds.testing';

/** A file of two medals as the render service makes it, the third of the list without a picture. */
export const medalsFile = (): ArrayBuffer => soundsFile({ medals: { size: 128, columns: 13, list: [{ name: 'Double Kill', frame: 0 }, { name: 'Triple Kill', frame: 14 }, null] } }, [1, 2, 3, 4]);
