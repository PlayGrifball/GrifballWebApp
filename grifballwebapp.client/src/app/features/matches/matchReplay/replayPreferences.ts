/** What a visitor chose in the theater, kept on their device for the next visit. */
import type { EventChoice } from './replayEvents';

/** The one place the theater's choices are kept (localStorage), as JSON. */
export const THEATER_STORAGE_KEY = 'replayTheaterOptions';

/** Which court the theater shows: the map's own, none (the players stand where they are, lit as on the map's own), or the plain stand-in. */
export type TheaterMap = 'real' | 'none' | 'plain';

export interface TheaterPreferences {
  map: TheaterMap,
  /** Whether the Spartans have their team's outline. */
  outlines: boolean,
  /** What the previous and next event buttons stop at. */
  events: EventChoice,
  /** Whether the match sounds: not until the visitor asks for it. */
  sound: boolean,
}

export const defaultTheaterPreferences: TheaterPreferences = { map: 'real', outlines: true, events: 'goals', sound: false };

/** The choices kept on this device; what is missing or not usable (stored text is anyone's to edit) is the default. Never on the server: it has no storage. */
export function readTheaterPreferences(): TheaterPreferences {
  try {
    const kept = JSON.parse(localStorage.getItem(THEATER_STORAGE_KEY) ?? 'null') as Partial<Record<keyof TheaterPreferences, unknown>> | null;
    return {
      map: kept?.map === 'plain' || kept?.map === 'none' ? kept.map : defaultTheaterPreferences.map,
      outlines: typeof kept?.outlines === 'boolean' ? kept.outlines : defaultTheaterPreferences.outlines,
      events: kept?.events === 'all' ? 'all' : defaultTheaterPreferences.events,
      sound: kept?.sound === true,
    };
  } catch {
    // Nothing kept, not JSON, or no storage here (the server, a blocked browser)
    return defaultTheaterPreferences;
  }
}

/** Keeps the choices; with no storage they hold for this visit only. */
export function saveTheaterPreferences(preferences: TheaterPreferences): void {
  try {
    localStorage.setItem(THEATER_STORAGE_KEY, JSON.stringify(preferences));
  } catch {
    // Storage blocked or full: the choice still applies to this visit
  }
}
