import { Injectable, signal } from '@angular/core';

/** Where the picture that shows for a site user is asked for. */
export function userPictureUrl(userID: number): string {
  return `/api/users/${userID}/profile-picture`;
}

/** Where the picture that shows for an Xbox account (its user's choice) is asked for. */
export function xboxPictureUrl(xboxUserID: number | string): string {
  return `/api/xbox-accounts/${xboxUserID}/profile-picture`;
}

/**
 * Makes a user's picture show anew at once, in this browser, after they change it: the server lets browsers keep a picture
 * for 5 minutes. Everyone else sees the change once theirs runs out.
 */
@Injectable({ providedIn: 'root' })
export class ProfilePictureRefresh {
  private readonly changes = signal<ReadonlyMap<string, number>>(new Map());

  /** What a page open now adds to a picture's address to ask for it again; null for an address whose picture has not changed. */
  version(url: string): number | null {
    return this.changes().get(url) ?? null;
  }

  /**
   * The user's picture changed, wherever it is asked for: by the user, and by their Xbox account when they have one. The
   * browser's kept copies are replaced (so pages opened from now on have the new one), then the pictures already on screen
   * are asked for again.
   */
  async changed(userID: number, xboxUserID: number | null = null): Promise<void> {
    const urls = [userPictureUrl(userID), ...(xboxUserID ? [xboxPictureUrl(xboxUserID)] : [])];
    // Offline, or refused: the pictures on screen still ask again below
    await Promise.allSettled(urls.map(url => fetch(url, { cache: 'reload' })));
    // The time, not a count: an address used before this page was loaded may still be kept
    const at = Date.now();
    this.changes.update(changes => urls.reduce((next, url) => next.set(url, at), new Map(changes)));
  }
}
