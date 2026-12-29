/** Unpacked, a second of sound takes four bytes a sample: so many seconds are kept at most, some 19 MB at a computer's rate and half that at a phone's. */
const KEPT = 100;
/** One asked for within so many seconds of the visitor's own time is not let go of, whatever that comes to. */
const LATELY = 3;

/** A match's recordings, each unpacked once something is about to play it, and let go of when others need the room. */
export class Recordings {
  /** The unpacked ones, and those on their way (null), the longest not asked for first. */
  private readonly kept = new Map<number, { buffer: AudioBuffer | null, asked: number }>();

  /** `pieces` says where in `file` each one is (from, bytes), `unpack` how one becomes sound, `now` the time in seconds. */
  constructor(
    private readonly file: ArrayBuffer, private readonly pieces: readonly (readonly [number, number])[],
    private readonly unpack: (piece: ArrayBuffer) => Promise<AudioBuffer>, private readonly now: () => number = () => performance.now() / 1000) { }

  /** Has a recording ready soon. */
  ask(number: number): void {
    const had = this.kept.get(number), piece = this.pieces[number];
    if (had) {
      // (put behind the others again)
      this.kept.delete(number);
      this.kept.set(number, { ...had, asked: this.now() });
    } else if (piece) {
      this.kept.set(number, { buffer: null, asked: this.now() });
      const [from, bytes] = piece;
      this.unpack(this.file.slice(from, from + bytes)).then(buffer => this.keep(number, buffer), () => this.kept.delete(number));
    }
  }

  /** A recording to play now; null while it is not unpacked. */
  ready(number: number): AudioBuffer | null {
    this.ask(number);
    return this.kept.get(number)?.buffer ?? null;
  }

  /** How many seconds of sound are unpacked. */
  seconds(): number {
    return [...this.kept.values()].reduce((sum, { buffer }) => sum + (buffer?.duration ?? 0), 0);
  }

  private keep(number: number, buffer: AudioBuffer): void {
    this.kept.set(number, { buffer, asked: this.kept.get(number)?.asked ?? this.now() });
    let over = this.seconds() - KEPT;
    for (const [old, { buffer: had, asked }] of this.kept) {
      if (over <= 0 || this.now() - asked < LATELY) return;
      this.kept.delete(old);
      over -= had?.duration ?? 0;
    }
  }
}
