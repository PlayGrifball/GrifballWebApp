import { signal } from '@angular/core';

/** The browser's keyboard lock (Chrome and Edge): with it, Esc comes to the page first; held, it still leaves full screen. */
interface KeyboardLock { lock?(keys: string[]): Promise<void>, unlock?(): void }
/** Turning a phone's screen on its side, where a page may. */
interface TurningScreen { lock?(orientation: string): Promise<void> }

/**
 * An element shown on the whole screen, with all that lies in it. Where the browser has no full screen for elements (an
 * iPhone), it fills the window instead: put on the browser's top layer (as a popover), so no box round it can cut it off.
 */
export class ReplayFullScreen {
  /** Whether it fills the screen, or the window. */
  readonly on = signal(false);
  /** Whether Esc comes to the page: the browser then does not leave full screen by itself. */
  readonly keepsEsc = signal(false);
  private filled = false;
  private readonly changed = () => {
    if (this.filled) return;
    this.on.set(document.fullscreenElement === this.element);
    if (!this.on()) this.letGo();
  };

  constructor(private readonly element: HTMLElement) {
    document.addEventListener('fullscreenchange', this.changed);
  }

  async enter(): Promise<void> {
    try {
      // Not there on an iPhone, whatever the types say
      await (this.element as Partial<HTMLElement>).requestFullscreen!({ navigationUI: 'hide' });
    } catch {
      this.fill();
      return;
    }
    await this.lockEsc();
    // A phone turns on its side, where it lets a page ask for it
    await (screen.orientation as TurningScreen | undefined)?.lock?.('landscape').catch(() => undefined);
  }

  leave(): void {
    if (this.filled) this.unfill();
    else if (document.fullscreenElement === this.element) void document.exitFullscreen().catch(() => undefined);
  }

  dispose(): void {
    document.removeEventListener('fullscreenchange', this.changed);
    this.leave();
  }

  private async lockEsc(): Promise<void> {
    try {
      const { keyboard } = navigator as { keyboard?: KeyboardLock };
      if (!keyboard?.lock) return;
      await keyboard.lock(['Escape']);
      this.keepsEsc.set(this.on());
    } catch {
      // Refused: Esc leaves full screen at once, as everywhere else
    }
  }

  private letGo(): void {
    this.keepsEsc.set(false);
    (navigator as { keyboard?: KeyboardLock }).keyboard?.unlock?.();
  }

  private fill(): void {
    this.filled = true;
    if ('showPopover' in this.element) {
      this.element.setAttribute('popover', 'manual');
      this.element.showPopover();
    }
    document.documentElement.style.overflow = 'hidden';
    this.keepsEsc.set(true);
    this.on.set(true);
  }

  private unfill(): void {
    this.filled = false;
    this.element.removeAttribute('popover');
    document.documentElement.style.overflow = '';
    this.keepsEsc.set(false);
    this.on.set(false);
  }
}
