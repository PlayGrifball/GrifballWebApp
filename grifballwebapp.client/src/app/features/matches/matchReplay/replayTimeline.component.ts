import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, signal, viewChild } from '@angular/core';
import { EventMark, eventText, markAt, marksOf } from './replayEvents';
import { clock } from './replayFile';
import { ReplayPlayback } from './replayPlayback';

/** The timeline's height in pixels, and where the film's line runs in it. */
const height = 56;
const line = 28;
/** How many events the label tells one by one. */
const told = 4;
/** Half a goal's mark, corner to corner; a death's height, and how much more each further death of a group adds. */
const goalSize = 9;
const deathHeight = 7;
const deathMore = 3;
const deathsShown = 4;

/** What the pointer is on: a moment, and the mark there if there is one. */
interface Pointed { x: number, seconds: number, mark: EventMark | null }

/**
 * The film as a line, with what happened on it: the first team's marks above, the second's below. A goal is a diamond on
 * a stem and a death a short stroke (longer for several at once), each in a team's color: the scorer's, and that of
 * whoever died. A click moves to that moment, or to just before the mark that is there. For the keyboard and a screen
 * reader it is a slider.
 */
@Component({
  selector: 'app-replay-timeline',
  templateUrl: './replayTimeline.component.html',
  styleUrl: './replayTimeline.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayTimelineComponent {
  protected readonly playback = inject(ReplayPlayback);
  private readonly strip = viewChild.required<ElementRef<HTMLElement>>('strip');
  /** The strip's width on the page, in CSS pixels. */
  protected readonly width = signal(0);
  protected readonly pointed = signal<Pointed | null>(null);
  private dragging = false;
  protected readonly height = height;
  protected readonly line = line;

  private readonly marks = computed(() => { const replay = this.playback.replay(); return replay ? marksOf(replay, this.playback.events(), this.width()) : []; });
  /** Each team's deaths as one drawing, and each goal: two hundred strokes are one element. */
  protected readonly deaths = computed(() => [0, 1].map(team => this.marks()
    .filter(mark => mark.kind === 'death' && mark.team === team)
    .map(({ from, to, events }) => {
      const tall = deathHeight + deathMore * (Math.min(deathsShown, events.length) - 1);
      const top = team === 0 ? line - 4 - tall : line + 4;
      const wide = Math.min(4, to - from + 2);
      return `M${from - 1} ${top}h${wide}v${tall}h${-wide}z`;
    }).join('')));
  protected readonly goals = computed(() => this.marks().filter(mark => mark.kind === 'goal').map(({ from, team }) => {
    const middle = team === 0 ? goalSize + 1 : height - goalSize - 1;
    return {
      x: from,
      team,
      stem: `M${from} ${middle}V${line}`,
      diamond: `M${from} ${middle - goalSize}L${from + goalSize} ${middle}L${from} ${middle + goalSize}L${from - goalSize} ${middle}z`,
    };
  }));
  /** The later rounds' starts, as thin lines across. */
  protected readonly rounds = computed(() => {
    const replay = this.playback.replay();
    const x = (tick: number) => (this.width() * (tick - replay!.start)) / (replay!.end - replay!.start);
    return (replay?.rounds ?? []).map(tick => `M${x(tick)} 4V${height - 4}`).join('');
  });
  protected readonly at = computed(() => (this.playback.duration() > 0 ? (this.playback.seconds() / this.playback.duration()) * this.width() : 0));

  /** What the label over the pointer says. */
  protected readonly label = computed(() => {
    const [pointed, replay] = [this.pointed(), this.playback.replay()];
    if (!pointed || !replay) return null;
    const names = this.playback.sides().map(side => side.name);
    const events = pointed.mark?.events ?? [];
    const lines = events.slice(0, told).map(event => ({ team: event.team, text: eventText(event, names) }));
    return {
      time: clock(replay, events[0]?.tick ?? replay.start + pointed.seconds * replay.tickRate),
      lines,
      more: events.length - lines.length,
      // Over the pointer, but never over the strip's ends
      left: `clamp(var(--tip-from, 0px), ${pointed.x}px - 150px, 100% - 300px - var(--tip-to, 0px))`,
    };
  });

  constructor() {
    // Another camera or player takes the visitor's eye off the film, and may take the mouse without its leaving
    effect(() => {
      this.playback.camera();
      this.playback.selected();
      this.pointed.set(null);
    });

    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const strip = this.strip().nativeElement;
      const observer = new ResizeObserver(() => this.width.set(strip.clientWidth));
      observer.observe(strip);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  /** The slider moved. */
  protected onSeek(event: Event): void {
    this.playback.seek(Number((event.target as HTMLInputElement).value));
  }

  private point(event: PointerEvent): Pointed {
    const box = this.strip().nativeElement.getBoundingClientRect();
    const x = Math.min(box.width, Math.max(0, event.clientX - box.left));
    const lane = event.clientY - box.top < line ? 0 : 1;
    return { x, seconds: box.width > 0 ? (x / box.width) * this.playback.duration() : 0, mark: markAt(this.marks(), x, lane) };
  }

  protected onDown(event: PointerEvent): void {
    if (event.button !== 0) return;
    const pointed = this.point(event);
    this.pointed.set(pointed);
    if (pointed.mark) {
      this.playback.jumpTo(pointed.mark.events[0]);
      return;
    }
    this.dragging = true;
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    this.playback.seek(pointed.seconds);
  }

  protected onMove(event: PointerEvent): void {
    const pointed = this.point(event);
    this.pointed.set(this.dragging ? { ...pointed, mark: null } : pointed);
    if (this.dragging) this.playback.seek(pointed.seconds);
  }

  protected onUp(event: PointerEvent): void {
    this.dragging = false;
    // A finger lifted points at nothing any more
    if (event.pointerType !== 'mouse') this.pointed.set(null);
  }

  protected onLeave(): void {
    if (!this.dragging) this.pointed.set(null);
  }
}
