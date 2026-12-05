import { Injectable, signal } from '@angular/core';

/**
 * Makes a user's picture show anew at once, in this browser, after they change it: the server lets browsers keep a picture
 * for 5 minutes. Everyone else sees the change once theirs runs out.
 */
@Injectable({ providedIn: 'root' })
export class ProfilePictureRefresh {
  private readonly changes = signal<ReadonlyMap<number, number>>(new Map());

  /** What a page open now adds to the picture's address to ask for it again; null for a user whose picture has not changed. */
  version(userID: number): number | null {
    return this.changes().get(userID) ?? null;
  }

  /**
   * The user's picture changed. The browser's kept copy is replaced (so pages opened from now on have the new one), then the
   * pictures already on screen are asked for again.
   */
  async changed(userID: number): Promise<void> {
    try {
      await fetch(`/api/users/${userID}/profile-picture`, { cache: 'reload' });
    } catch {
      // Offline, or refused: the pictures on screen still ask again below
    }
    // The time, not a count: an address used before this page was loaded may still be kept
    this.changes.update(changes => new Map(changes).set(userID, Date.now()));
  }
}
