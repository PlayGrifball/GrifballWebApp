import { ReplayFile } from './replayFile';

/**
 * A small replay file for the specs: a 20-second match from tick 600 to 1800 (60 ticks a second). Ana (team 0, player 0)
 * walks from (-10, 0) to (10, 0) feet over it, turning from facing +x to +y; Bo (team 1, player 1) stands at (5, 5)
 * until he dies at tick 1200 and lives again from 1500 at (40, 20); a spectator (player 2) is on no team. Ana carries the
 * ball from tick 900 to 1100 and scores at 1100.
 */
export function sampleReplayFile(overrides: Partial<ReplayFile> = {}): ReplayFile {
  return {
    format: 1,
    film: { tick_rate: 60, end: 1800, match_start: 600, variant: 'Grifball' },
    map: { level: 'fo11_blank', coordinates: 'LevelBox' },
    units: { position: 0.05, angle: 0.005 },
    bounds: [-150, -110, 475, 150, 110, 530],
    players: [
      { id: 1, xuid: '2', name: 'Bo', team: 1 },
      { id: 0, xuid: '1', name: 'Ana', team: 0 },
      { id: 2, xuid: '3', name: 'Watcher' },
    ],
    lives: [
      // -10 ft is -200 steps; +10 ft is 400 steps on
      { player: 0, t: [600, 1200], x: [-200, 400], y: [0, 0], z: [9500, 0], yaw: [0, 314] },
      { player: 1, death: 1200, t: [600, 600], x: [100, 0], y: [100, 0] },
      { player: 1, t: [1500, 300], x: [800, 0], y: [400, 0] },
      // One sample is no path
      { player: 0, t: [1790], x: [0], y: [0] },
      { player: 2, t: [600, 1200], x: [0, 0], y: [0, 0] },
    ],
    kills: [
      { tick: 1200, victim: 1, killer: 0, cause: 'world', weapon: 'Gravity Hammer', at: [5, 5] },
      { tick: 1700, victim: 0, suicide: true },
    ],
    actions: { jump: [], melee: [], thrust: [], sprint: [] },
    weapons: [],
    ball: { carries: [[0, 900, 1100]], loose: [{ from: 0, to: 900, at: [0, 0] }, { from: 1101, at: [100, 0] }] },
    score: { teams: [[1100, 0, 1]], rounds: [1160] },
    ...overrides,
  };
}
