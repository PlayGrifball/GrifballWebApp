import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, ElementRef, inject, signal, viewChildren } from '@angular/core';
import { ReplayPlayback } from './replayPlayback';
import { PoseHandle, poseHandles } from './replayPosing';

/** How far an arrow key drags a handle, in pixels. */
const keySteps: Record<string, readonly [number, number]> = { ArrowLeft: [-8, 0], ArrowRight: [8, 0], ArrowUp: [0, -8], ArrowDown: [0, 8] };

/** The dots on a Spartan that is posed by hand, over the picture, to be dragged; and what puts the film's own pose back. */
@Component({
  selector: 'app-replay-posing',
  template: `
    @for (item of handles; track item.handle) {
      <button #dot type="button" class="rh-dot" hidden [attr.aria-label]="'Drag: ' + item.name" [title]="item.name" (pointerdown)="take($event)" (pointermove)="drag($event, item.handle)"
        (pointerup)="letGo($event)" (pointercancel)="letGo($event)" (keydown)="step($event, item.handle)"></button>
    }
    <div class="rh-bar" (pointerdown)="$event.stopPropagation()">
      <span class="rh-name">{{name()}}</span>
      <button type="button" class="hud-btn" [disabled]="!posed()" (click)="undo()">Undo this pose</button>
      <button type="button" class="hud-btn" (click)="undoAll()">Undo all</button>
      <button type="button" class="hud-btn" (click)="playback.pose(false)">Done</button>
      <span class="rh-hint">Drag the picture to turn. Shift turns a hand or foot.</span>
    </div>`,
  styleUrl: './replayPosing.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayPosingComponent {
  protected readonly playback = inject(ReplayPlayback);
  protected readonly handles = poseHandles;
  private readonly dots = viewChildren<ElementRef<HTMLButtonElement>>('dot');
  /** Bumped with each change made here: the scene does not tell of them. */
  private readonly changes = signal(0);
  protected readonly name = computed(() => this.playback.watched()?.player.name ?? 'Nobody');
  protected readonly posed = computed(() => {
    this.changes();
    this.playback.tick();
    const player = this.playback.selected();
    return player !== null && (this.playback.posable()?.posed(player) ?? false);
  });
  private last: { pointer: number, x: number, y: number } | null = null;

  constructor() {
    const destroyRef = inject(DestroyRef), host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    afterNextRender(() => {
      // On the page the button that asks for this lies under the picture, which may be out of sight then
      host.scrollIntoView({ block: 'center' });
      let frame = 0;
      // By hand, not in the template: the dots go with the picture, which is drawn anew each frame
      const follow = () => {
        this.place();
        frame = requestAnimationFrame(follow);
      };
      follow();
      destroyRef.onDestroy(() => cancelAnimationFrame(frame));
    });
  }

  /** Puts each dot where the picture has its part of the Spartan now. */
  private place(): void {
    const player = this.playback.selected();
    const seen = new Map((player === null ? [] : this.playback.posable()?.handles(player) ?? []).map(at => [at.handle, at]));
    this.dots().forEach(({ nativeElement: dot }, i) => {
      const at = seen.get(poseHandles[i].handle);
      dot.hidden = !at;
      if (!at) return;
      dot.style.left = `${at.x * 100}%`;
      dot.style.top = `${at.y * 100}%`;
    });
  }

  private bend(handle: PoseHandle, across: number, down: number, turns: boolean): void {
    const player = this.playback.selected();
    if (player === null) return;
    this.playback.posable()?.bend(player, handle, across, down, turns);
    this.changes.update(n => n + 1);
  }

  /** A dot is taken: what lies under it (the camera's mouse) does not hear of it. */
  protected take(event: PointerEvent): void {
    event.stopPropagation();
    if (event.button !== 0) return;
    (event.target as Element).setPointerCapture(event.pointerId);
    this.last = { pointer: event.pointerId, x: event.clientX, y: event.clientY };
  }

  protected drag(event: PointerEvent, handle: PoseHandle): void {
    if (this.last?.pointer !== event.pointerId) return;
    event.stopPropagation();
    this.bend(handle, event.clientX - this.last.x, event.clientY - this.last.y, event.shiftKey);
    this.last = { pointer: event.pointerId, x: event.clientX, y: event.clientY };
  }

  protected letGo(event: PointerEvent): void {
    event.stopPropagation();
    this.last = null;
  }

  /** The arrow keys drag the dot that has the focus; the film does not hear of them. */
  protected step(event: KeyboardEvent, handle: PoseHandle): void {
    const by = keySteps[event.key];
    if (!by) return;
    event.preventDefault();
    event.stopPropagation();
    this.bend(handle, by[0], by[1], event.shiftKey);
  }

  protected undo(): void {
    this.playback.posable()?.unpose(this.playback.selected() ?? undefined);
    this.changes.update(n => n + 1);
  }

  protected undoAll(): void {
    this.playback.posable()?.unpose();
    this.changes.update(n => n + 1);
  }
}
