import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, input, signal, untracked, viewChild } from '@angular/core';
import { ReplayClips } from './replayClips';
import { ReplayFlight, turnCaught, turnDragged } from './replayFlight';
import { ReplayFullScreen } from './replayFullScreen';
import { readPad } from './replayGamepad';
import { ReplayHintsComponent } from './replayHints.component';
import { ReplayIconComponent } from './replayIcon.component';
import { ReplayIdle } from './replayIdle';
import { commandOf, flightHints, flyKeys, keyGroups, PlayerCommand, writesInto } from './replayKeys';
import { ReplayMedalsComponent } from './replayMedals.component';
import { OverlayMenu, ReplayOverlayComponent } from './replayOverlay.component';
import { ReplayPlayback } from './replayPlayback';
import { ReplayPosingComponent } from './replayPosing.component';

/** How far the arrow keys move, in seconds; held longer than this (milliseconds), they run through the film. */
const arrowSeconds = 5;
const holdFor = 350;
/** The free camera's controls stay this long when nobody flies, and this long once someone does, in milliseconds. */
const hintFor = 9000;
const hintAfterUse = 1500;
/** A press that moves less than this many pixels is a click. */
const clickWithin = 5;
/** The browser frees a caught mouse with Esc itself: the same press then does nothing more (milliseconds). */
const sameEsc = 300;
/** How far a thumb pushes for full speed, in pixels. */
const thumbReach = 60;
/** A caught mouse is not believed to move further than this between two events, in pixels (browsers now and then tell of a leap). */
const leap = 400;
/** How fast a gamepad's stick turns the view, in radians a second. */
const padTurns = 2.6;

/** A pointer held on the picture: where it was pressed and where it is. `flies` is the thumb that flies (the left half). */
interface Held { startX: number, startY: number, x: number, y: number, flies: boolean, moved: boolean }

/**
 * The replay's picture (put in as its content) and what goes with it alone: full screen with the overlay over it, the
 * player's keys, and the free camera flown with keys, mouse, touches or a gamepad.
 */
@Component({
  selector: 'app-replay-stage',
  imports: [ReplayHintsComponent, ReplayIconComponent, ReplayMedalsComponent, ReplayOverlayComponent, ReplayPosingComponent],
  templateUrl: './replayStage.component.html',
  styleUrl: './replayStage.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayStageComponent {
  protected readonly playback = inject(ReplayPlayback);
  private readonly flight = inject(ReplayFlight);
  private readonly clips = inject(ReplayClips);
  /** The whole player: the keys are its own while the focus is anywhere in it. */
  readonly area = input<HTMLElement>();

  private readonly box = viewChild.required<ElementRef<HTMLElement>>('box');
  private readonly picture = viewChild.required<ElementRef<HTMLElement>>('picture');
  private readonly screen = signal<ReplayFullScreen | null>(null);
  private readonly idle = new ReplayIdle();

  /** Whether it fills the screen. */
  readonly full = computed(() => this.screen()?.on() ?? false);
  /** The mouse is caught: it looks around without a drag. */
  protected readonly caught = signal(false);
  protected readonly menu = signal<OverlayMenu | null>(null);
  protected readonly help = signal(false);
  /** The visitor hid the interface. */
  protected readonly hidden = signal(false);
  /** The keyboard's focus is on something of the overlay's. */
  private readonly focused = signal(false);
  protected readonly touch = signal(false);
  /** The thumb that flies, where it was put down and where it is. */
  protected readonly thumb = signal<Held | null>(null);
  protected readonly flying = computed(() => this.playback.view() !== '2d' && this.playback.camera() === 'free');
  protected readonly showFlight = signal(false);
  protected readonly flightHints = computed(() => flightHints(this.touch(), this.caught(), this.screen()?.keepsEsc() ?? false));
  protected readonly keyGroups = keyGroups;

  /** Whether the overlay's bar is up: not while the visitor only watches (or flies with the mouse caught). */
  protected readonly awake = computed(() => {
    if (this.hidden()) return false;
    if (this.idle.awake() || this.menu() !== null || this.help() || this.focused()) return true;
    // Flown by hand or thumb the picture is what counts, though the film stands
    return !this.playback.playing() && this.playback.scanning() === 0 && !this.caught() && !(this.flying() && this.touch());
  });

  private readonly held = new Map<number, Held>();
  private freedAt = -Infinity;
  private holding: ReturnType<typeof setTimeout> | undefined;
  private hinting: ReturnType<typeof setTimeout> | undefined;
  private padFrame = 0;
  private padAt = 0;
  private readonly padDown = new Set<number>();
  /** The free camera was turned to by flying off, not picked. */
  private flewOff = false;
  /** Pressed by the pointer: a button focused so keeps no key for itself. */
  private byPointer: Element | null = null;

  constructor() {
    // Turned to the free camera: its controls are told of, and the mouse is caught
    effect(() => {
      const flying = this.flying();
      untracked(() => (flying ? this.takeOff() : this.land()));
    });

    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const listening = new AbortController();
      const screen = new ReplayFullScreen(this.box().nativeElement);
      this.screen.set(screen);
      this.touch.set(matchMedia('(pointer: coarse)').matches);
      this.listen(listening.signal);
      destroyRef.onDestroy(() => {
        listening.abort();
        this.land();
        clearTimeout(this.holding);
        cancelAnimationFrame(this.padFrame);
        this.idle.dispose();
        screen.dispose();
      });
    });
  }

  /** By hand, not in the template: a mouse that moves would have the whole player checked for changes each time. */
  private listen(signal: AbortSignal): void {
    const [box, picture] = [this.box().nativeElement, this.picture().nativeElement];
    document.addEventListener('keydown', event => this.onKeyDown(event), { signal });
    document.addEventListener('keyup', event => this.onKeyUp(event), { signal });
    document.addEventListener('pointerlockchange', () => this.onCaught(), { signal });
    window.addEventListener('blur', () => this.letGo(), { signal });
    window.addEventListener('gamepadconnected', () => this.watchPad(), { signal });
    box.addEventListener('pointermove', event => { if (event.pointerType === 'mouse' && !this.caught()) this.idle.stir(); }, { signal });
    box.addEventListener('focusin', event => this.focused.set(this.byPointer !== event.target && !picture.contains(event.target as Node) && event.target !== box), { signal });
    box.addEventListener('focusout', () => this.focused.set(false), { signal });
    (this.area() ?? box).addEventListener('pointerdown', event => { this.byPointer = (event.target as Element).closest('button'); }, { signal, capture: true });
    picture.addEventListener('pointerdown', event => this.onDown(event), { signal });
    picture.addEventListener('pointermove', event => this.onMove(event), { signal });
    picture.addEventListener('pointerup', event => this.onUp(event), { signal });
    picture.addEventListener('pointercancel', event => this.drop(event.pointerId), { signal });
    picture.addEventListener('wheel', event => this.onWheel(event), { signal, passive: false });
    if (navigator.getGamepads?.().some(pad => pad)) this.watchPad();
  }

  /** Whether the keys are the player's: in full screen, or while the focus is in it. */
  private mine(): boolean {
    return this.full() || (this.area() ?? this.box().nativeElement).contains(document.activeElement);
  }

  private onKeyDown(event: KeyboardEvent): void {
    if (!this.mine() || writesInto(event.target)) return;
    if (event.code === 'Escape') {
      this.escape();
      return;
    }
    if (event.code in flyKeys && !event.ctrlKey && !event.metaKey && !event.altKey && this.playback.view() !== '2d') {
      event.preventDefault();
      this.flight.press(event.code, event.shiftKey);
      this.steer();
      return;
    }
    if (event.key === 'Shift') this.flight.press('', true);
    const command = commandOf(event);
    if (!command || (command === 'play' && this.isPressedByKey(event.target))) return;
    event.preventDefault();
    const steps = command === 'stepBack' || command === 'stepForward';
    if (event.repeat && !steps) return;
    if (command === 'back' || command === 'forward') this.hold(command === 'back' ? -1 : 1);
    this.run(command);
  }

  /** Whether the space bar presses what is focused: a button come to with the keyboard. */
  private isPressedByKey(target: EventTarget | null): boolean {
    return target instanceof HTMLButtonElement && target !== this.byPointer;
  }

  private onKeyUp(event: KeyboardEvent): void {
    this.flight.release(event.code, event.shiftKey);
    if (event.code === 'ArrowLeft' || event.code === 'ArrowRight') this.stopScanning();
  }

  /** An arrow kept down runs through the film until it is let go of. */
  private hold(direction: 1 | -1): void {
    clearTimeout(this.holding);
    this.holding = setTimeout(() => this.playback.scanning.set(direction), holdFor);
  }

  private stopScanning(): void {
    clearTimeout(this.holding);
    this.playback.scanning.set(0);
  }

  private letGo(): void {
    this.flight.letGo();
    this.stopScanning();
    this.held.clear();
    this.thumb.set(null);
  }

  private escape(): void {
    if (this.caught()) {
      document.exitPointerLock();
      return;
    }
    if (performance.now() - this.freedAt < sameEsc) return;
    if (this.help() || this.menu() !== null) {
      this.help.set(false);
      this.menu.set(null);
    } else this.screen()?.leave();
  }

  /** Does what a key, a button or a gamepad asks for. */
  run(command: PlayerCommand): void {
    if (command !== 'interface') this.idle.stir();
    if (command === 'back' || command === 'forward') this.playback.skip(command === 'back' ? -arrowSeconds : arrowSeconds);
    else if (command === 'fullScreen') this.toggleFullScreen();
    else if (command === 'help') this.help.update(shown => !shown);
    else if (command === 'interface') this.toggleInterface();
    else if (command === 'point') this.clips.add();
    else if (command === 'record') this.clips.toggleRecord();
    else this.playback.run(command);
  }

  toggleFullScreen(): void {
    const screen = this.screen();
    if (!screen) return;
    if (screen.on()) {
      screen.leave();
      return;
    }
    this.hidden.set(false);
    this.idle.stir();
    this.box().nativeElement.focus({ preventScroll: true });
    void screen.enter();
  }

  private toggleInterface(): void {
    if (!this.full()) return;
    this.hidden.update(hidden => !hidden);
    this.menu.set(null);
    if (this.hidden()) this.playback.say(this.touch() ? 'Tap to bring it back' : 'U brings it back');
    else this.idle.stir();
  }

  /** Someone flies: the camera is the free one from where it is, whichever it was. */
  private steer(): void {
    if (!this.flying()) {
      this.flewOff = !this.full();
      this.playback.camera.set('free');
    }
    this.flown();
  }

  /** The controls have been found: their panel goes soon. */
  private flown(): void {
    if (!this.showFlight()) return;
    clearTimeout(this.hinting);
    this.hinting = setTimeout(() => this.showFlight.set(false), hintAfterUse);
  }

  private takeOff(): void {
    this.showFlight.set(true);
    clearTimeout(this.hinting);
    this.hinting = setTimeout(() => this.showFlight.set(false), hintFor);
    if (!this.flewOff && !this.playback.takenByClip) this.catchMouse();
    this.flewOff = this.playback.takenByClip = false;
  }

  private land(): void {
    clearTimeout(this.hinting);
    this.showFlight.set(false);
    this.letGo();
    if (this.caught()) document.exitPointerLock();
  }

  /** Catches the mouse, where there is one and the browser lets it: refused (no click just before, say), a drag looks around as well. */
  private catchMouse(): void {
    // The menu it was picked in would lie there with no mouse to close it, and over the thumbs
    this.menu.set(null);
    if (this.touch()) return;
    this.picture().nativeElement.focus({ preventScroll: true });
    try {
      // Older browsers answer with nothing, not a promise
      (this.picture().nativeElement.requestPointerLock() as Promise<void> | undefined)?.catch(() => undefined);
    } catch {
      // No pointer lock at all here
    }
  }

  private onCaught(): void {
    const caught = document.pointerLockElement === this.picture().nativeElement;
    if (this.caught() && !caught) {
      this.freedAt = performance.now();
      this.idle.stir();
    }
    this.caught.set(caught);
  }

  private onDown(event: PointerEvent): void {
    this.touch.set(event.pointerType === 'touch');
    if (!this.mine()) this.picture().nativeElement.focus({ preventScroll: true });
    const box = this.picture().nativeElement.getBoundingClientRect();
    const [x, y] = [event.clientX, event.clientY];
    const held: Held = { startX: x, startY: y, x, y, moved: false, flies: event.pointerType === 'touch' && this.flying() && x < box.left + box.width / 2 };
    this.held.set(event.pointerId, held);
  }

  private onMove(event: PointerEvent): void {
    if (this.caught()) {
      const [right, down] = [event.movementX, event.movementY];
      if (Math.abs(right) > leap || Math.abs(down) > leap) return;
      this.flight.look(right, down, turnCaught);
      if (right || down) this.flown();
      return;
    }
    const held = this.held.get(event.pointerId);
    if (!held) return;
    const [right, down] = [event.clientX - held.x, event.clientY - held.y];
    const now = { ...held, x: event.clientX, y: event.clientY, moved: held.moved || Math.hypot(event.clientX - held.startX, event.clientY - held.startY) >= clickWithin };
    this.held.set(event.pointerId, now);
    if (!this.flying() || !now.moved) return;
    this.flown();
    // The bar would lie under the thumbs
    if (event.pointerType === 'touch') this.idle.rest();
    if (!now.flies) {
      this.flight.look(right, down, turnDragged);
      return;
    }
    const [x, y] = [now.x - now.startX, now.y - now.startY];
    const reach = Math.max(thumbReach, Math.hypot(x, y));
    this.flight.push('thumb', [x / reach, 0, -y / reach]);
    this.thumb.set(now);
  }

  private onUp(event: PointerEvent): void {
    const held = this.held.get(event.pointerId);
    this.drop(event.pointerId);
    if (!held || held.moved || event.button !== 0) return;
    if (event.pointerType === 'touch') this.tap();
    else if (this.caught()) document.exitPointerLock();
    else if (this.flying()) this.catchMouse();
  }

  private drop(pointer: number): void {
    if (this.held.get(pointer)?.flies) {
      this.flight.push('thumb', [0, 0, 0]);
      this.thumb.set(null);
    }
    this.held.delete(pointer);
  }

  /** A tap on the picture brings the overlay, or sends it away. */
  private tap(): void {
    if (!this.awake()) {
      this.hidden.set(false);
      this.idle.stir();
    } else if (this.menu() !== null || this.help()) {
      this.menu.set(null);
      this.help.set(false);
    } else {
      this.idle.rest();
      this.hidden.set(!this.playback.playing());
    }
  }

  private onWheel(event: WheelEvent): void {
    if (!this.flying()) return;
    event.preventDefault();
    this.flight.wheel(event.deltaY, event.deltaMode === WheelEvent.DOM_DELTA_LINE);
    this.playback.say(`Flying speed ${Math.round(this.flight.pace())} m/s`);
  }

  /** The buttons that rise and sink, for a thumb: held down. */
  protected lift(up: -1 | 0 | 1): void {
    this.flight.push('lift', [0, up, 0]);
    if (up !== 0) this.flown();
  }

  private watchPad(): void {
    cancelAnimationFrame(this.padFrame);
    const look = (now: number) => {
      const pad = navigator.getGamepads().find(p => p?.mapping === 'standard') ?? null;
      const seconds = Math.min(0.1, (now - this.padAt) / 1000);
      this.padAt = now;
      if (!pad) return;
      if (this.mine()) this.usePad(pad, seconds);
      this.padFrame = requestAnimationFrame(look);
    };
    this.padFrame = requestAnimationFrame(look);
  }

  private usePad(pad: Gamepad, seconds: number): void {
    const { fly, look, fast, commands } = readPad(pad, this.padDown);
    commands.forEach(command => this.run(command));
    if (this.playback.view() === '2d') return;
    if (fly.some(v => v !== 0)) this.steer();
    this.flight.push('pad', fly);
    this.flight.boosted = fast;
    if (this.flying()) this.flight.look(look[0] * seconds, look[1] * seconds, padTurns);
  }
}
