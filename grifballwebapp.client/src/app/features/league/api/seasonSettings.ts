import { DateTime } from "luxon";
import { fromApiDate, fromRequiredApiDate } from "@shared/apiDates";
import type { SeasonDto, SeasonFormat } from "@api/models";

/** A season's settings as the editor holds them: the API's SeasonDto, its dates as Luxon DateTimes. */
export class SeasonSettings {
  seasonID: number = 0;
  seasonName: string = "";
  /** When the season is announced (Discord events channel); null: not yet, as a new season is. */
  publicAt: DateTime | null = null;
  signupsOpen!: DateTime;
  signupsClose!: DateTime;
  draftStart!: DateTime;
  seasonStart!: DateTime;
  seasonEnd!: DateTime;
  signupsCount: number = 0;
  /** The game it is played in: required for a new season. */
  gameVersionID: number | null = null;
  leagueID: number = 1;
  /** e.g. "Pro"; at most 50 characters. */
  division: string | null = null;
  /** League season (the default) or tournament (a bracket only). */
  format: SeasonFormat = 'LeagueSeason';
  /** The season whose ticked parts (below) replace this one's on save. */
  copyFromSeasonID: number | null = null;
  copyAvailability: boolean = false;
  copySignups: boolean = false;
  copyTeams: boolean = false;
  /** Also start the season's rules text from the season copied from: a draft copy, nothing shared. */
  copyRules: boolean = false;
  /** Allows the copy of the rules to replace rules the season has: set only once the editor was told they would be. */
  replaceRules: boolean = false;
}

/** A season as the API sends it (dates as ISO strings), with real DateTimes; null (no such season) stays null. */
export function parseSeason(raw: SeasonDto | null): SeasonSettings | null {
  if (raw == null)
    return null;
  return {
    ...raw,
    publicAt: fromApiDate(raw.publicAt),
    signupsOpen: fromRequiredApiDate(raw.signupsOpen),
    signupsClose: fromRequiredApiDate(raw.signupsClose),
    draftStart: fromRequiredApiDate(raw.draftStart),
    seasonStart: fromRequiredApiDate(raw.seasonStart),
    seasonEnd: fromRequiredApiDate(raw.seasonEnd),
  };
}
