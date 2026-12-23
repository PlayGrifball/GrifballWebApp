import { DateTime } from 'luxon';
import { fromApiDate } from '@shared/apiDates';
import type { MatchDetailsDto as ApiMatchDetailsDto, MatchMapDto, MatchModeDto, MatchReplayCourtDto } from '@api/models';

/** One Halo Infinite match with every stat pulled for it (GET /api/matches/{matchID}). */
export interface MatchDetailsDto {
  matchID: string,
  startTime: DateTime | null,
  endTime: DateTime | null,
  /** The match's length, in seconds. */
  duration: number,
  /** The season match this game was reported for; null for a game not reported. */
  seasonMatch: MatchDetailsSeasonMatchDto | null,
  /** Infinite's teams, in team ID order. */
  teams: MatchDetailsTeamDto[],
  /** Every medal earned in the match, most earned first. */
  medals: MatchDetailsMedalDto[],
  /** The replay decoded from the match's theater film: its format, and when it was decoded (which names the file). Null without one. */
  replay: MatchDetailsReplayDto | null,
  /** The game mode it was played in, as Halo names it (or marked not published, one its author took down); null until asked. */
  mode?: MatchModeDto | null,
}

export interface MatchDetailsReplayDto {
  format: number,
  decodedAt: string,
  /** The court the match was played on (its goals, where the ball starts, each team's spawns); null until its map has been read. */
  court: MatchReplayCourtDto | null,
  /** The map the match was played on (its asset and that asset's version), and whether its court has a 3D model for the theater. */
  mapAssetID: string | null,
  mapVersionID: string | null,
  hasCourtModel: boolean,
  /** The map as Halo's map service names it (name, author, whether this is its latest version, its Waypoint page); null until read. */
  map?: MatchMapDto | null,
}

export interface MatchDetailsSeasonMatchDto {
  seasonMatchID: number,
  seasonID: number,
  seasonName: string,
  gameNumber: number,
  bestOf: number,
}

export interface MatchDetailsTeamDto {
  /** Infinite's team ID: 0 or 1. */
  teamID: number,
  /** The season match's team most of these players are on, when the game was reported. */
  seasonTeamID: number | null,
  seasonTeamName: string | null,
  score: number,
  outcome: 'Tie' | 'Won' | 'Lost' | 'DidNotFinish', // Outcomes enum, sent as its name
  players: MatchDetailsPlayerDto[],
}

export interface MatchDetailsPlayerDto {
  userID: number | null,
  /** The player's Xbox account: its own page has their saved games, account or not. */
  xboxUserID: number,
  gamertag: string,
  /** Grifball goals (a custom mode's decoded, #217); null when they can't be read yet. */
  goals: number | null,
  /** Halo's points; null when the mode packs its own counts into it (#217). */
  personalScore: number | null,
  rank: number,
  kills: number,
  deaths: number,
  assists: number,
  kda: number,
  suicides: number,
  betrayals: number,
  meleeKills: number,
  powerWeaponKills: number,
  maxKillingSpree: number,
  calloutAssists: number,
  shotsFired: number,
  shotsHit: number,
  accuracy: number,
  damageDealt: number,
  damageTaken: number,
  /** In seconds. */
  averageLife: number,
  /** In seconds. */
  timePlayed: number,
  spawns: number,
  objectivesCompleted: number,
  joinedInProgress: boolean,
  leftInProgress: boolean,
  medals: MatchDetailsMedalDto[],
}

export interface MatchDetailsMedalDto {
  medalID: number,
  name: string,
  description: string,
  type: string,
  difficulty: string,
  count: number,
}

/**
 * A .NET TimeSpan as System.Text.Json writes it ("[-][d.]hh:mm:ss[.fffffff]"), in seconds; 0 for
 * anything else.
 */
export function fromApiTimeSpan(value: string | null | undefined): number {
  const match = /^(-)?(?:(\d+)\.)?(\d+):(\d+):(\d+(?:\.\d+)?)$/.exec(value ?? '');
  if (!match)
    return 0;
  const [, sign, days, hours, minutes, seconds] = match;
  const total = Number(days ?? 0) * 86400 + Number(hours) * 3600 + Number(minutes) * 60 + Number(seconds);
  return sign ? -total : total;
}

/** Seconds as m:ss (h:mm:ss from an hour up). */
export function formatSeconds(totalSeconds: number): string {
  const whole = Math.max(0, Math.round(totalSeconds));
  const hours = Math.floor(whole / 3600);
  const minutes = Math.floor((whole % 3600) / 60);
  const seconds = String(whole % 60).padStart(2, '0');
  return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${seconds}` : `${minutes}:${seconds}`;
}

/** The match as the API sends it (ISO dates, TimeSpan strings), with DateTimes and seconds; null stays null. */
export function parseMatchDetails(raw: ApiMatchDetailsDto | null): MatchDetailsDto | null {
  if (raw == null)
    return null;
  return {
    ...raw,
    startTime: fromApiDate(raw.startTime),
    endTime: fromApiDate(raw.endTime),
    duration: fromApiTimeSpan(raw.duration),
    teams: (raw.teams ?? []).map(team => ({
      ...team,
      players: (team.players ?? []).map(player => ({
        ...player,
        averageLife: fromApiTimeSpan(player.averageLife),
        timePlayed: fromApiTimeSpan(player.timePlayed),
      })),
    })),
    medals: raw.medals ?? [],
    replay: raw.replay ?? null,
  };
}
